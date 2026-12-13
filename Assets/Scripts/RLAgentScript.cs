using UnityEngine;
using UnityEngine.AI;
using Unity.MLAgents;
using Unity.MLAgents.Actuators;
using Unity.MLAgents.Sensors;

public class RLAgentScript : Agent, IPenguin
{
    private static string csvPath;   // static: survives scene reloads
    private static int episodeCount;
    private static double trainingStartRealtime = -1; // real (unscaled) time the first episode began
    private double episodeStartRealtime;               // real time this episode began (scene load)
    private bool episodeLogged;

    // Domain reload is disabled (Enter Play Mode Options), so statics survive between Play
    // sessions. Reset them on every Play start so each training session gets its own CSV.
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        csvPath = null;
        episodeCount = 0;
        trainingStartRealtime = -1;
    }

    public enum AgentState { Attacking = 0, Incubating = 1, Hunting = 2 }
    private AgentState currentState = AgentState.Hunting; // overwritten by the first decision

    [Header("Movement / needs")]
    public float moveSpeed = 8f;
    public float turnSpeed = 180f;
    public float hungerSpeed = 2f;
    private const float MAX_HUNGER_LEVEL = 100f;
    public float hungerLevel = MAX_HUNGER_LEVEL;
    [Tooltip("Once in the sea, the agent keeps hunting without new decisions until hunger reaches this fraction (0..1).")]
    [Range(0f, 1f)] public float huntCommitLevel = 0.8f;
    [Tooltip("Waiting at the egg for the partner to leave is one committed action; it is released (new decisions every decisionInterval) once hunger drops to this fraction (0..1).")]
    [Range(0f, 1f)] public float waitReconsiderLevel = 0.25f;
    [Tooltip("While sitting on the egg, the agent decides whether to keep incubating every this many seconds (instead of every decisionInterval). Below waitReconsiderLevel it decides every decisionInterval again.")]
    public float incubateDecisionInterval = 10f;
    private float incubateHoldTimer;

    [Header("Scene references")]
    public Transform huntingTarget;
    public Transform incubationTarget;
    public EggScript eggController;
    public GameObject partner;
    public SphereCollider attackArea;
    public Animator animator;
    [SerializeField] private GameplayAudio gameplayAudio;

    [Header("Animation")]
    [Tooltip("Minimum NavMeshAgent speed for the Walk animation to play.")]
    public float walkSpeedThreshold = 0.1f;

    [Header("Observation distance")]
    public float maxDistance = 50f;

    [Header("Decisions")]
    [Tooltip("Minimum delay before requesting the next policy decision. Replaces the Decision Requester component (remove it).")]
    public float decisionInterval = 1f;
    private float decisionTimer;
    private bool actionInProgress;

    [Header("Enemy detection")]
    public float enemyDetectionRange = 50f;

    // Main reward: every second alive earns healthRewardPerSecond × min(egg warmth, own hunger),
    // both normalized to 0..1, so it drops as soon as either bar starts falling and ending the
    // episode always costs future reward (no game-over penalty or win bonus needed).
    // Only exception: staying in the sea with a full hunger bar costs fullInSeaPenaltyPerSecond.
    // The agent can't know how hungry its partner is, so it must go back once it has eaten.
    // Keep the penalty above healthRewardPerSecond, otherwise staying in the sea still pays.
    [Header("Reward")]
    public float healthRewardPerSecond = 0.01f; // max ~3 over a 300 s episode
    public float fullInSeaPenaltyPerSecond = 0.02f;

    private NavMeshAgent agent;
    private GameObject body;
    private IPenguin partnerController; // the other penguin sharing the egg care

    private bool isHunting;
    private bool isIncubating;
    private bool isHuntingAvailable;
    private bool isIncubationAvailable;

    private const float ENEMY_SCAN_INTERVAL = 0.25f;
    private float enemyScanTimer;

    private bool isAttacking;
    private bool attackAnimStarted;

    private EnemyScript currentEnemy;   // non-scared enemy currently targeted

    // Time without incubating. X = time for hunger to drop from full to half.
    private float timeSinceIncubated;
    private float noIncubationTime => (MAX_HUNGER_LEVEL * 0.5f) / hungerSpeed;

    public override void Initialize()
    {
        // The scene is reloaded every episode, so Initialize marks the start of an episode.
        // realtimeSinceStartup ignores Time.timeScale, so this is wall-clock time.
        episodeStartRealtime = Time.realtimeSinceStartupAsDouble;
        if (trainingStartRealtime < 0) trainingStartRealtime = episodeStartRealtime;

        agent = GetComponent<NavMeshAgent>();
        if (agent != null)
        {
            agent.speed = moveSpeed;
            agent.angularSpeed = turnSpeed;
        }

        body = transform.GetChild(0).gameObject;
        if (partner != null) partnerController = partner.GetComponentInParent<IPenguin>();

        if (attackArea == null) attackArea = GetComponent<SphereCollider>();
        if (attackArea != null) attackArea.enabled = false;
    }

    protected override void OnDisable()
    {
        // Catches episodes ended by a scene reload without OnWin/OnGameOver
        if (!episodeLogged && Academy.IsInitialized && Academy.Instance.IsCommunicatorOn)
            LogEpisodeReward("OTHER");
        base.OnDisable();
    }

    // No manual reset needed: LogicScript reloads the scene when an episode ends,
    // so every episode starts from the exact state of a fresh scene load.
    // Keep "Max Step" = 0 in Behavior Parameters / Agent, otherwise the agent would
    // end an episode on its own without reloading the scene.

    public override void CollectObservations(VectorSensor sensor)
    {
        // In the sea the penguin can't see anything above the surface: those observations are -1.

        // Own hunger (0..1)
        sensor.AddObservation(hungerLevel / MAX_HUNGER_LEVEL);

        // Distance to the egg (0..1)
        float eggDist = eggController != null
            ? Vector3.Distance(transform.position, eggController.transform.position)
            : maxDistance;
        sensor.AddObservation(Mathf.Clamp01(eggDist / maxDistance));

        // Distance to the sea (0..1)
        float seaDist = huntingTarget != null
            ? Vector3.Distance(transform.position, huntingTarget.position)
            : maxDistance;
        sensor.AddObservation(Mathf.Clamp01(seaDist / maxDistance));

        // Partner incubating (0/1, -1 = unknown while hunting)
        // Partner hunting (0/1, -1 = unknown while hunting)
        if (isHunting || partnerController == null)
        {
            sensor.AddObservation(-1f);
            sensor.AddObservation(-1f);
        }
        else
        {
            sensor.AddObservation(partnerController.IsIncubating() ? 1f : 0f);
            sensor.AddObservation(partnerController.IsHunting() ? 1f : 0f);
        }

        // Distance to the closest enemy (0..1, -1 = no enemy detected / unknown while hunting)
        if (isHunting)
        {
            sensor.AddObservation(-1f);
        }
        else if (currentEnemy != null)
        {
            float enemyDist = Vector3.Distance(transform.position, currentEnemy.transform.position);
            sensor.AddObservation(Mathf.Clamp01(enemyDist / maxDistance));
        }
        else
        {
            sensor.AddObservation(-1f);
        }

        // Time since the egg was last known to be warmed (0..1 over the penalty ramp)
        sensor.AddObservation(Mathf.Clamp01(timeSinceIncubated / (2f * noIncubationTime)));

        // Partner's distance to the egg (0..1, -1 = unknown while hunting). Visible from land,
        // e.g. while incubating the agent can see the partner coming back to take over.
        if (isHunting || partner == null || eggController == null)
        {
            sensor.AddObservation(-1f);
        }
        else
        {
            float partnerEggDist = Vector3.Distance(partner.transform.position, eggController.transform.position);
            sensor.AddObservation(Mathf.Clamp01(partnerEggDist / maxDistance));
        }
    }

    public override void WriteDiscreteActionMask(IDiscreteActionMask actionMask)
    {
        // Can't attack what isn't there. Underwater it is always masked: the agent can't see
        // enemies there (so this leaks nothing), and otherwise it learns to use a blind attack
        // to pop out of the sea, check on the partner and dive back in.
        if (isHunting || currentEnemy == null)
            actionMask.SetActionEnabled(0, (int)AgentState.Attacking, false);
    }

    public override void OnActionReceived(ActionBuffers actions)
    {
        var requested = (AgentState)actions.DiscreteActions[0];

        // A high-level action remains active until it reaches its destination.
        // This gives the policy a meaningful outcome for each decision instead
        // of allowing a new action to replace it during navigation.
        if (actionInProgress && requested != AgentState.Attacking) return;

        changeState(requested);
        actionInProgress = true;
    }

    // All rewards. Applied every frame scaled by Time.deltaTime (weights are per second),
    // so it doesn't depend on how often decisions happen.
    private void applyHealthReward(float dt)
    {
        float hungerNorm = Mathf.Clamp01(hungerLevel / MAX_HUNGER_LEVEL);
        float eggNorm = eggController != null
            ? Mathf.Clamp01(eggController.GetColdLevel() / EggScript.MAX_COLD_LEVEL)
            : 1f;
        AddReward(healthRewardPerSecond * Mathf.Min(eggNorm, hungerNorm) * dt);

        // Nothing left to gain in the sea: go back and relieve the partner
        if (isHunting && hungerLevel >= MAX_HUNGER_LEVEL)
            AddReward(-fullInSeaPenaltyPerSecond * dt);
    }

    /// <summary>Called by LogicScript when the game is over (egg lost, partner or penguin starved).</summary>
    public void OnGameOver(string reason = "GAME OVER")
    {
        // Real terminal state: no explicit penalty, the agent simply loses all future reward.
        // reason: EGG_EATEN, EGG_FROZEN, RL_HUNGER (RL penguin starved) or BT_HUNGER (behavior-tree partner starved) (written to the episode CSV).
        LogEpisodeReward(reason);
        EndEpisode();
    }

    /// <summary>Called by LogicScript when the survival time is reached.</summary>
    public void OnWin()
    {
        // Time limit, not a terminal state: the trainer bootstraps the value instead of
        // treating it as zero, so reaching 300 s doesn't look like dying.
        LogEpisodeReward("WIN");
        EpisodeInterrupted();
    }

    // Must be called before EndEpisode(), which resets the cumulative reward.
    private void LogEpisodeReward(string reason)
    {
        episodeLogged = true;
        if (csvPath == null)
        {
            string dir = System.IO.Path.Combine(Application.dataPath, "../TrainingLogs");
            System.IO.Directory.CreateDirectory(dir);
            csvPath = System.IO.Path.Combine(dir, $"episodes_{System.DateTime.Now:yyyyMMdd_HHmmss}.csv");
            System.IO.File.WriteAllText(csvPath,
                "episode,academy_step,reason,reward,real_seconds,game_seconds,elapsed_seconds,timestamp\n");
            episodeCount = 0;
        }
        episodeCount++;
        double now = Time.realtimeSinceStartupAsDouble;
        double realSeconds = now - episodeStartRealtime;      // wall-clock length of this episode
        double elapsedSeconds = now - trainingStartRealtime;  // wall-clock time since training began
        float gameSeconds = Time.timeSinceLevelLoad;          // in-game (scaled) length of this episode
        System.IO.File.AppendAllText(csvPath, System.FormattableString.Invariant(
            $"{episodeCount},{Academy.Instance.TotalStepCount},{reason},{GetCumulativeReward():F4},{realSeconds:F2},{gameSeconds:F2},{elapsedSeconds:F1},{System.DateTime.Now:yyyy-MM-ddTHH:mm:ss}\n"));
        Debug.Log($"[RLAgent] EPISODE {episodeCount} END ({reason}) total reward = {GetCumulativeReward():F3}", this);
    }

    void Update()
    {
        applyHealthReward(Time.deltaTime);

        decisionTimer -= Time.deltaTime;
        if (!actionInProgress && decisionTimer <= 0f)
        {
            decisionTimer = decisionInterval;
            RequestDecision();
        }

        enemyScanTimer -= Time.deltaTime;
        if (enemyScanTimer <= 0f)
        {
            enemyScanTimer = ENEMY_SCAN_INTERVAL;
            detectEnemies();
        }
        if(!isHunting)handleHunger();
        handleAttack();
        handleWalkAnimation();

        // Reset when incubating, or when the penguin sees the partner incubating the egg
        // (not possible underwater). While incubating, IsAlone() is false too.
        bool eggTended = isIncubating || (!isHunting && eggController != null && !eggController.IsAlone());
        if (eggTended) timeSinceIncubated = 0f;
        else timeSinceIncubated += Time.deltaTime;

        switch (currentState)
        {
            case AgentState.Attacking:  performAttackAction();     break;
            case AgentState.Incubating: performIncubationAction(); break;
            case AgentState.Hunting:    performHuntingAction();    break;
        }
    }

    private void changeState(AgentState newState)
    {
        if (currentState == newState) return;

        if (isIncubating) stopIncubating();
        if (isHunting) stopHunting();

        if (isAttacking) stopAttack();

        if (agent != null && agent.isOnNavMesh)
        {
            agent.isStopped = false;
            agent.ResetPath();
        }
        if (body != null && !body.activeSelf) body.SetActive(true);

        currentState = newState;
    }

    void handleHunger()
    {
        hungerLevel = Mathf.Max(0f, hungerLevel - Time.deltaTime * hungerSpeed);
    }

    void startHunting()
    {
        isHunting = true;
        body.SetActive(false);
        if (gameplayAudio != null)
        {
            gameplayAudio.SetMoving(false);
            gameplayAudio.PlaySplash(true);
        }
        if (agent != null) agent.isStopped = true;
    }

    void stopHunting()
    {
        isHunting = false;
        body.SetActive(true);
        if (gameplayAudio != null) gameplayAudio.PlaySplash(false);
        if (agent != null) agent.isStopped = false;
    }

    void startIncubating()
    {
        isIncubating = true;
        incubateHoldTimer = 0f;
        body.SetActive(false);
        if (gameplayAudio != null) gameplayAudio.SetMoving(false);
        if (agent != null) agent.isStopped = true;
        if (eggController != null) eggController.StartIncubation();
    }

    void stopIncubating()
    {
        isIncubating = false;
        body.SetActive(true);
        if (agent != null) agent.isStopped = false;
        if (eggController != null) eggController.StopIncubation();
    }

    void handleHunting()
    {
        hungerLevel = Mathf.Clamp(hungerLevel + Time.deltaTime * hungerSpeed * 5, 0, MAX_HUNGER_LEVEL);
    }

    void SetWalking(bool walking)
    {
        if (animator != null && animator.isActiveAndEnabled)
            animator.SetBool("isWalking", walking);
        if (gameplayAudio != null) gameplayAudio.SetMoving(walking);
    }

    void handleWalkAnimation()
    {
        bool walking = !isHunting && !isIncubating
            && agent != null && agent.isOnNavMesh && !agent.isStopped
            && agent.velocity.sqrMagnitude > walkSpeedThreshold * walkSpeedThreshold;
        SetWalking(walking);
    }

    void stopAttack()
    {
        isAttacking = false;
        attackAnimStarted = false;
        if (attackArea != null) attackArea.enabled = false;
    }

    // Attack finished on its own: release the Attacking action so the next decision can be made
    void finishAttack()
    {
        stopAttack();
        completeAction();
    }

    void handleAttack()
    {
        if (!isAttacking) return;

        // No animator: nothing to wait for
        if (animator == null || !animator.isActiveAndEnabled)
        {
            finishAttack();
            return;
        }

        bool inAttackState = animator.GetCurrentAnimatorStateInfo(0).IsName("Scare");
        if (inAttackState)
        {
            attackAnimStarted = true;
        }
        else if (attackAnimStarted && !animator.IsInTransition(0))
        {
            // Attack animation has finished and we've left the state
            finishAttack();
        }
    }

    Vector3 getIncubationPosition(){
        // Direction from the target back toward this agent
        Vector3 dirToAgent = (transform.position - incubationTarget.position).normalized;
        
        // Fallback in case they are at the exact same position
        if (dirToAgent == Vector3.zero) dirToAgent = Vector3.forward;

        // Desired stop position on the ring around the target
        Vector3 waypoint = incubationTarget.position + dirToAgent * 2f;

        return waypoint;
    
    }

    void performIncubationAction()
    {
        if (isIncubating)
        {
            // Sitting on the egg is a committed action too, like eating and waiting: a new
            // decision every incubateDecisionInterval seconds, not every second. Otherwise the
            // agent has to pick Incubating ~30 times in a row to cover the partner's trip to the
            // sea, which random exploration never does, so it never learns that staying pays off.
            // It can still leave at any of those decisions, and skuas still interrupt (Attacking).
            if (!actionInProgress) return;
            incubateHoldTimer += Time.deltaTime;
            if (incubateHoldTimer >= incubateDecisionInterval
                || hungerLevel <= MAX_HUNGER_LEVEL * waitReconsiderLevel)
            {
                incubateHoldTimer = 0f;
                completeAction();
            }
            return;
        }

        if (isIncubationAvailable && eggController != null && eggController.IsAlone())
        {
            // Keep the action going: the branch above holds it for incubateDecisionInterval
            startIncubating();
        }
        else if (isIncubationAvailable && eggController != null && !eggController.IsAlone())
        {
            // At the egg but the partner is already incubating: wait here as part of the same
            // action and take over as soon as the egg is free (branch above). One decision covers
            // the whole wait, instead of the agent having to pick Incubating ~30 times in a row.
            // Skuas can still interrupt it (Attacking), and once hunger gets low the action is
            // released so the agent can decide every decisionInterval whether to keep waiting.
            if (agent != null && agent.isOnNavMesh && agent.hasPath) agent.ResetPath();
            if (hungerLevel <= MAX_HUNGER_LEVEL * waitReconsiderLevel) completeAction();
        }
        else if (incubationTarget != null && agent != null && agent.isOnNavMesh)
        {
            agent.SetDestination(getIncubationPosition());
        }
    }

    void performHuntingAction()
    {
        if (isHuntingAvailable)
        {
            if (!isHunting)
            {
                startHunting();
            }
            // Committed action: keep eating without new decisions until the bar reaches
            // huntCommitLevel. From there the policy is asked again every decisionInterval
            // and can keep hunting (top up to 100%) or leave.
            if (hungerLevel >= MAX_HUNGER_LEVEL * huntCommitLevel) completeAction();
        }
        else if (huntingTarget != null && agent != null && agent.isOnNavMesh)
        {
            agent.SetDestination(huntingTarget.position);
        }

        if (isHunting) handleHunting();
    }

    void attack()
    {
        if (isAttacking) return;

        isAttacking = true;
        attackAnimStarted = false;
        if (gameplayAudio != null) gameplayAudio.PlayCall();
        if (attackArea != null) attackArea.enabled = true;
        if (animator != null && animator.isActiveAndEnabled) animator.SetTrigger("Scare");
    }

    void performAttackAction()
    {
        // Wait for the Scare animation to finish; handleAttack() completes the action
        if (isAttacking) return;

        if (currentEnemy == null || attackArea == null)
        {
            completeAction();
            return;
        }
        float distanceToEnemy = Vector3.Distance(transform.position, currentEnemy.transform.position);

        if (distanceToEnemy < attackArea.radius - 1f)
        {
            if (agent != null && agent.hasPath) agent.ResetPath();
            attack();
        }
        else if (agent != null && agent.isOnNavMesh)
        {
            agent.SetDestination(currentEnemy.transform.position);
        }
    }

    private void completeAction()
    {
        if (!actionInProgress) return;

        actionInProgress = false;
        decisionTimer = decisionInterval;
        if (agent != null && agent.isOnNavMesh)
            agent.ResetPath();
    }

    void detectEnemies()
    {
        EnemyScript previousEnemy = currentEnemy;
        currentEnemy = null;
        // Closest non-scared enemy within detection range
        float closest = enemyDetectionRange;
        foreach (var enemyObj in GameObject.FindGameObjectsWithTag("Enemy"))
        {
            var enemy = enemyObj.GetComponent<EnemyScript>();
            if (enemy == null || enemy.IsScared()) continue;

            float dist = Vector3.Distance(transform.position, enemyObj.transform.position);
            if (dist < closest)
            {
                closest = dist;
                currentEnemy = enemy;
            }
        }

        // An enemy is an important observation change, so let the policy
        // respond immediately instead of waiting for the normal interval.
        // The policy still decides whether to interrupt the current action.
        // Not underwater: the agent can't see enemies from there.
        if (!isHunting && currentEnemy != null && currentEnemy != previousEnemy)
            RequestDecision();
    }

    void OnTriggerEnter(Collider other)
    {
        if (other.gameObject.name == "Sea") isHuntingAvailable = true;
        // Only track proximity; performIncubationAction checks IsAlone() when it acts
        if (other.gameObject.name == "Egg") isIncubationAvailable = true;
    }

    void OnTriggerExit(Collider other)
    {
        if (other.gameObject.name == "Sea") isHuntingAvailable = false;
        if (other.gameObject.name == "Egg") isIncubationAvailable = false;
    }

    public bool IsHunting() => isHunting;
    public bool IsIncubating() => isIncubating;
    public float GetHungerLevel() => hungerLevel;
    public AgentState CurrentState => currentState;

    /// <summary>Swaps the penguin this agent shares the egg with (e.g. the player replacing the training partner).</summary>
    public void SetPartner(GameObject newPartner)
    {
        partner = newPartner;
        // The player may still be inactive while the briefing is shown.
        partnerController = newPartner != null ? newPartner.GetComponentInParent<IPenguin>(true) : null;
    }
}

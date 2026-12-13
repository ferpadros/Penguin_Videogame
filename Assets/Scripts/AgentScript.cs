using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using UnityEngine.AI; 
using System.Collections;
using System.Collections.Generic;
using BehaviorTree;

public class AgentScript : MonoBehaviour, IPenguin
{
    public enum AgentState { Idle, Attacking, Incubating, Hunting }
    public AgentState currentState = AgentState.Idle;

    public float moveSpeed = 8f; 
    public float turnSpeed = 180f;
    public float hungerSpeed = 2f;
    private float MAX_HUNGER_LEVEL = 100f;
    public float hungerLevel = 100f;

    private LogicScript logic;
    private NavMeshAgent agent;

    private bool isHunting = false;
    private bool isIncubating = false;
    private bool isHuntingAvailable = false;
    private bool isIncubationAvailable = false;

    private GameObject body;

    public Transform huntingTarget;
    public Transform incubationTarget;
    public EggScript eggController;
    public GameObject partner;

    public SphereCollider attackArea;
    public Animator animator;
    [SerializeField] private GameplayAudio gameplayAudio;

    [Tooltip("Minimum NavMeshAgent speed for the Walk animation to play.")]
    public float walkSpeedThreshold = 0.1f;

    private bool isAttacking = false;
    private bool attackAnimStarted = false;

    private GameObject currentEnemy;
    private Node behaviorTree;
    


    void Start() 
    { 
        agent = GetComponent<NavMeshAgent>();
        if (agent != null)
        {
            agent.speed = moveSpeed;
            agent.angularSpeed = turnSpeed;
        }
        
        GameObject logicObj = GameObject.FindGameObjectWithTag("Logic");
        body = transform.GetChild(0).gameObject;

        if (logicObj != null)
        {
            logic = logicObj.GetComponent<LogicScript>();
        }

        hungerLevel = MAX_HUNGER_LEVEL;

        if (attackArea == null)
        {
            attackArea = GetComponent<SphereCollider>();
        }
        if (attackArea != null)
        {
            attackArea.enabled = false;
        }

        behaviorTree = BuildTree();
    }

    private void changeState(AgentState newState)
    {
        if (currentState == newState) return; // Already in target state

        if (isIncubating)
        {
            stopIncubating();
        }

        if (isHunting)
        {
            stopHunting();
        }

        if (isAttacking) stopAttack();

        // Reset movement path and ensure body is visible
        if (agent != null && agent.isOnNavMesh)
        {
            agent.isStopped = false;
            agent.ResetPath();
        }
        if (body != null && !body.activeSelf)
        {
            body.SetActive(true);
        }

        currentState = newState;
    }

    void handleHunger()
    {
        hungerLevel -= Time.deltaTime * hungerSpeed;
    }

    void startHunting(){
        isHunting = true;
        body.SetActive(false);
        if (gameplayAudio != null)
        {
            gameplayAudio.SetMoving(false);
            gameplayAudio.PlaySplash(true);
        }
        if (agent != null) agent.isStopped = true;
    }

    void stopHunting(){
        isHunting = false;
        body.SetActive(true);
        if (gameplayAudio != null) gameplayAudio.PlaySplash(false);
        if (agent != null) agent.isStopped = false;
    }

    void startIncubating(){
        isIncubating = true;
        body.SetActive(false);
        if (gameplayAudio != null) gameplayAudio.SetMoving(false);
        if (agent != null) agent.isStopped = true;
        if (eggController != null) eggController.StartIncubation();
    }

    void stopIncubating(){
        isIncubating = false;
        body.SetActive(true);
        if (agent != null) agent.isStopped = false;
        if (eggController != null) eggController.StopIncubation();
    }

    void handleHunting(){
        hungerLevel = Mathf.Clamp(hungerLevel + Time.deltaTime * hungerSpeed * 5, 0, MAX_HUNGER_LEVEL);
        // if(hungerLevel >= MAX_HUNGER_LEVEL){
        //     stopHunting();
        //     changeState(AgentState.Idle);
        // }
    }

    void SetWalking(bool walking){
        if (animator != null && animator.isActiveAndEnabled)
            animator.SetBool("isWalking", walking);
        if (gameplayAudio != null) gameplayAudio.SetMoving(walking);
    }

    void handleWalkAnimation(){
        bool walking = !isHunting && !isIncubating
            && agent != null && agent.isOnNavMesh && !agent.isStopped
            && agent.velocity.sqrMagnitude > walkSpeedThreshold * walkSpeedThreshold;
        SetWalking(walking);
    }

    void stopAttack(){
        isAttacking = false;
        attackAnimStarted = false;
        if (attackArea != null) attackArea.enabled = false;
    }

    void handleAttack(){
        if (!isAttacking) return;

        // No animator: nothing to wait for
        if (animator == null || !animator.isActiveAndEnabled){
            stopAttack();
            return;
        }

        bool inAttackState = animator.GetCurrentAnimatorStateInfo(0).IsName("Scare");
        if (inAttackState){
            attackAnimStarted = true;
        }
        else if (attackAnimStarted && !animator.IsInTransition(0)){
            // Attack animation has finished and we've left the state
            stopAttack();
        }
    }

    void attack(){
        if (isAttacking) return;

        isAttacking = true;
        attackAnimStarted = false;
        if (gameplayAudio != null) gameplayAudio.PlayCall();
        if (attackArea != null) attackArea.enabled = true;
        if (animator != null && animator.isActiveAndEnabled) animator.SetTrigger("Scare");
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

    // Behaviour tree
    private Node BuildTree()
    {
        // Hunt: go to the sea, start hunting once there, eat while hunting.
        Node Hunt() => new Sequence(new List<Node> {
            new ActionNode(() => changeState(AgentState.Hunting)),
            new Selector(new List<Node> {
                new Sequence(new List<Node> {
                    new ConditionNode(() => isHuntingAvailable),
                    new ActionNode(() => { if (!isHunting) startHunting(); })
                }),
                new ActionNode(() => {
                    if (huntingTarget != null && agent != null)
                        agent.SetDestination(huntingTarget.position);
                })
            }),
            new ActionNode(() => { if (isHunting) handleHunting(); })
        });

        // Attack: go close to the enemy and scare them
        Node Attack() => new Sequence(new List<Node> {
            new ActionNode(() => changeState(AgentState.Attacking)),
            new Selector(new List<Node> {
                new Sequence(new List<Node> {
                    new ConditionNode(() => Vector3.Distance(transform.position, currentEnemy.transform.position) < attackArea.radius - 1f),
                    new ActionNode(() => {
                        if (agent != null && agent.hasPath) agent.ResetPath();
                        attack();
                    })
                }),
                new ActionNode(() => {
                    if (agent != null) agent.SetDestination(currentEnemy.transform.position);
                })
            })
        });

        // Incubate: go to the egg and sit on it as soon as it is free.
        Node Incubate() => new Sequence(new List<Node> {
            new ActionNode(() => changeState(AgentState.Incubating)),
            new Selector(new List<Node> {
                new Sequence(new List<Node> {
                    new ConditionNode(() => isIncubationAvailable),
                    new ActionNode(() => {
                        if (!isIncubating && eggController != null && eggController.IsAlone())
                            startIncubating();
                    })
                }),
                new ActionNode(() => {
                    if (incubationTarget != null && agent != null)
                        agent.SetDestination(getIncubationPosition());
                })
            })
        });

        return new Selector(new List<Node> {
            // While the Scare animation plays, hold still and don't pick any other action
            new Sequence(new List<Node> {
                new ConditionNode(() => isAttacking),
                new ActionNode(() => { if (agent != null && agent.isOnNavMesh && agent.hasPath) agent.ResetPath(); })
            }),
            new Sequence(new List<Node> { new ConditionNode(() => isHunting && hungerLevel < MAX_HUNGER_LEVEL), Hunt() }),
            // Critical hunger beats scaring skuas, otherwise a steady stream of enemies can starve the agent
            new Sequence(new List<Node> { new ConditionNode(() => hungerLevel <= MAX_HUNGER_LEVEL * 0.25f), Hunt() }),
            // Only chase skuas when not sitting on the egg: a skua only goes for an egg left alone,
            // so getting up to chase it is what would put the egg in danger.
            new Sequence(new List<Node> { new ConditionNode(() => currentEnemy != null && !isIncubating), Attack() }),
            new Sequence(new List<Node> {
                new ConditionNode(() => hungerLevel <= MAX_HUNGER_LEVEL * 0.5f),
                new ConditionNode(canLeaveEgg),
                Hunt()
            }),
            // Otherwise go to the egg: sit on it if it's free, or wait next to it so the partner
            // incubating can hand it over without leaving it alone.
            Incubate()
        });
    }

    void detectEnemies(){
        // Pick the closest skua that is still a threat (not scared, not out of reach in the air)
        currentEnemy = null;
        float closestDistance = float.MaxValue;
        foreach (GameObject enemy in GameObject.FindGameObjectsWithTag("Enemy")){
            EnemyScript enemyManager = enemy.GetComponent<EnemyScript>();
            if(enemyManager == null || enemyManager.IsScared()) continue;

            float distance = Vector3.Distance(transform.position, enemy.transform.position);
            if(distance < closestDistance){
                closestDistance = distance;
                currentEnemy = enemy;
            }
        }
    }

    bool canLeaveEgg(){
        if(!isIncubating && !eggController.IsAlone()) return true;
        float maxPartnerDistance = 10f;
        float eggToPartnerDistance = Vector3.Distance(eggController.gameObject.transform.position, partner.transform.position);
        return eggToPartnerDistance < maxPartnerDistance;
    }

    void Update()
    {
        if (Time.deltaTime <= 0f) return;

        if(!isHunting){
            handleHunger();
            detectEnemies();
        } 
        handleAttack();

        behaviorTree.Evaluate();
        handleWalkAnimation();
    }

    void OnTriggerEnter(Collider collider){
        if(collider.gameObject.name == "Sea"){
            isHuntingAvailable = true;
        }
        if(collider.gameObject.name == "Egg"){
            isIncubationAvailable = true;
        }
    }

    void OnTriggerExit(Collider collider){
        if(collider.gameObject.name == "Sea"){
            isHuntingAvailable = false;
        }
        if(collider.gameObject.name == "Egg"){
            isIncubationAvailable = false;
        }
    }

    public bool IsHunting(){
        return isHunting;
    }

    public bool IsIncubating(){
        return isIncubating;
    }

    public float GetHungerLevel(){
        return hungerLevel;
    }
}
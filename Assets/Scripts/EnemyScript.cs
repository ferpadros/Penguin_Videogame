using UnityEngine;

// Skua (egg predator) controlled by a Finite State Machine (FSM).
//
// Realistic behaviour, like a real skua near a penguin nest:
//   Circling -> flies in circles around the nest for a few seconds, watching the egg
//   Landing  -> lands on the ice near the nest
//   Stalking -> walks slowly around the nest on the ground, waiting for a chance
//   Diving   -> egg alone while flying: dives down to the egg
//   Running  -> egg alone while on the ground: runs to the egg
//   Fleeing  -> a penguin scared it: flies away
//   Leaving  -> waited too long without a chance: gives up and flies away
//
// The skua lands after circling so the penguins can reach it and scare it.
//
// Original behaviour (realisticBehaviour = false):
//   Landing -> Waiting (stands still) -> Running to the egg when it is alone
//
// The public API used by other scripts is unchanged:
//   scared, IsScared(), ScaredBy, static event Scared
public class EnemyScript : MonoBehaviour
{
    public enum SkuaState { Circling, Landing, Stalking, Waiting, Diving, Running, Fleeing, Leaving }

    [Header("Original movement")]
    public float moveSpeed = 8f;        // running speed on the ground
    public float flySpeed = 10f;        // acceleration when flying away
    public float gravity = -9.81f;

    [Header("Realistic behaviour (FSM)")]
    [Tooltip("If false, the skua behaves like the original version (lands, waits still, runs to the egg).")]
    public bool realisticBehaviour = true;
    [Tooltip("Radius of the flying circle around the egg.")]
    public float circleRadius = 12f;
    [Tooltip("Height of the flying circle above the egg.")]
    public float circleHeight = 5f;
    [Tooltip("Flying speed while circling.")]
    public float circleSpeed = 8f;
    [Tooltip("Seconds flying in circles before landing.")]
    public float circleTime = 8f;
    [Tooltip("Speed when diving to the egg.")]
    public float diveSpeed = 14f;
    [Tooltip("How much the skua tilts its body when turning in the air (degrees).")]
    public float bankAngle = 25f;
    [Tooltip("Walking speed on the ground while stalking.")]
    public float stalkSpeed = 1.5f;
    [Tooltip("Total seconds the skua stays before giving up.")]
    public float patience = 30f;

    [SerializeField] private GameplayAudio gameplayAudio;

    [Header("Debug")]
    public SkuaState state;

    public bool scared;

    private Vector3 velocity;
    private CharacterController controller;
    private EggScript eggController;
    private Animator animator;
    private float circleDirection = 1f;  // 1 = anticlockwise, -1 = clockwise
    private float circleTimer;
    private float patienceTimer;

    void Start()
    {
        controller = GetComponent<CharacterController>();
        animator = GetComponentInChildren<Animator>();

        GameObject eggObject = GameObject.FindWithTag("Egg");
        if (eggObject != null)
        {
            eggController = eggObject.GetComponent<EggScript>();
        }
        else
        {
            Debug.LogError("EggScript component missing or no object tagged 'Egg' found!");
        }

        circleDirection = Random.value < 0.5f ? 1f : -1f;
        circleTimer = circleTime;
        patienceTimer = patience;
        state = realisticBehaviour ? SkuaState.Circling : SkuaState.Landing;
        if (gameplayAudio != null) gameplayAudio.PlayCall();
    }

    void Update()
    {
        // Patience: after a long time without a chance, the skua gives up
        if (realisticBehaviour && state != SkuaState.Fleeing && state != SkuaState.Leaving)
        {
            patienceTimer -= Time.deltaTime;
            if (patienceTimer <= 0f)
            {
                ChangeToFlyingAway(SkuaState.Leaving);
            }
        }

        switch (state)
        {
            case SkuaState.Circling: UpdateCircling(); break;
            case SkuaState.Landing:  UpdateLanding();  break;
            case SkuaState.Stalking: UpdateStalking(); break;
            case SkuaState.Waiting:  UpdateWaiting();  break;
            case SkuaState.Diving:   UpdateDiving();   break;
            case SkuaState.Running:  UpdateRunning();  break;
            case SkuaState.Fleeing:
            case SkuaState.Leaving:  UpdateFlyingAway(); break;
        }
    }

    // ================= States =================

    // In the air: fly in circles around the egg
    void UpdateCircling()
    {
        if (eggController == null) return;

        // Opportunity: the egg is alone -> dive
        if (eggController.IsAlone())
        {
            SetState(SkuaState.Diving);
            return;
        }

        // After some laps -> land near the nest
        circleTimer -= Time.deltaTime;
        if (circleTimer <= 0f)
        {
            velocity = Vector3.zero;
            SetState(SkuaState.Landing);
            return;
        }

        // 1. Where am I on the circle? (angle around the egg)
        Vector3 eggPos = eggController.transform.position;
        Vector3 fromEgg = transform.position - eggPos;
        float angle = Mathf.Atan2(fromEgg.z, fromEgg.x);

        // 2. Move the angle forward a little -> next point on the circle
        angle += circleDirection * (circleSpeed / circleRadius) * Time.deltaTime;
        Vector3 target = eggPos
                       + new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * circleRadius
                       + Vector3.up * circleHeight;

        // 3. Fly towards that point (it also comes down smoothly from the sky)
        Vector3 step = Vector3.ClampMagnitude(target - transform.position, circleSpeed * 1.5f * Time.deltaTime);
        controller.Move(step);

        // 4. Look where it flies and tilt the body into the turn
        Face(step, bankAngle * circleDirection);
    }

    // Falls to the ground (OnControllerColliderHit detects the landing)
    void UpdateLanding()
    {
        velocity.y += gravity * Time.deltaTime;
        controller.Move(velocity * Time.deltaTime);
    }

    // On the ground: walk slowly around the nest, always looking at the egg
    void UpdateStalking()
    {
        if (eggController == null) return;

        if (eggController.IsAlone())
        {
            SetState(SkuaState.Running);
            return;
        }

        Vector3 fromEgg = transform.position - eggController.transform.position;
        fromEgg.y = 0f;
        if (fromEgg.sqrMagnitude < 0.001f) fromEgg = Vector3.forward;

        // Sideways direction (tangent) -> walking around the nest
        Vector3 tangent = Vector3.Cross(Vector3.up, fromEgg.normalized) * circleDirection;
        controller.Move((tangent * stalkSpeed + Vector3.up * gravity) * Time.deltaTime);
        Face(-fromEgg, 0f);
        SetWalking(true);
    }

    // Original behaviour: stand still next to the nest
    void UpdateWaiting()
    {
        if (eggController != null && eggController.IsAlone())
        {
            SetState(SkuaState.Running);
            return;
        }
        SetWalking(false);
    }

    // In the air and the egg is alone: dive to the egg
    void UpdateDiving()
    {
        if (eggController == null) return;

        // A penguin came back -> pull up and circle again
        if (!eggController.IsAlone())
        {
            SetState(SkuaState.Circling);
            return;
        }

        Vector3 step = Vector3.ClampMagnitude(eggController.transform.position - transform.position, diveSpeed * Time.deltaTime);
        controller.Move(step);
        Face(step, 0f);
        // The egg detects the skua with its trigger and the game ends (EggScript)
    }

    // On the ground and the egg is alone: run to the egg
    void UpdateRunning()
    {
        if (eggController == null) return;

        // A penguin came back -> stop and wait
        if (!eggController.IsAlone())
        {
            SetState(realisticBehaviour ? SkuaState.Stalking : SkuaState.Waiting);
            return;
        }

        Vector3 direction = eggController.transform.position - transform.position;
        direction.y = 0f;
        if (direction.sqrMagnitude > 0.001f)
        {
            controller.Move((direction.normalized * moveSpeed + Vector3.up * gravity) * Time.deltaTime);
            Face(direction, 0f);
        }
        SetWalking(true);
    }

    void UpdateFlyingAway()
    {
        velocity.y += flySpeed * Time.deltaTime;
        controller.Move(velocity * Time.deltaTime);
        if (transform.position.y >= 80f)
        {
            Destroy(gameObject);
        }
    }

    // ================= Helpers =================

    // Changes the state and writes it in the Console, so the FSM can be followed
    void SetState(SkuaState newState)
    {
        if (state == newState) return;
        state = newState;
        if (gameplayAudio != null)
            gameplayAudio.SetMoving(state == SkuaState.Diving || state == SkuaState.Fleeing || state == SkuaState.Leaving);
        if (state == SkuaState.Diving || state == SkuaState.Running)
            ThreatenedNest?.Invoke(state);
    }

    void ChangeToFlyingAway(SkuaState newState)
    {
        SetState(newState);
        velocity = Vector3.zero;
        SetWalking(false);
        if (animator != null && animator.isActiveAndEnabled) animator.SetBool("isScared", true);
    }

    // Looks in a direction; "bank" tilts the body (used when turning in the air)
    void Face(Vector3 dir, float bank)
    {
        Vector3 flat = new Vector3(dir.x, 0f, dir.z);
        if (flat.sqrMagnitude < 0.0001f) return;
        Quaternion target = Quaternion.LookRotation(flat.normalized) * Quaternion.Euler(0f, 0f, bank);
        transform.rotation = Quaternion.Slerp(transform.rotation, target, Time.deltaTime * 5f);
    }

    void SetWalking(bool walking)
    {
        if (animator != null && animator.isActiveAndEnabled) animator.SetBool("isWalking", walking);
    }

    // ================= Unity events =================

    void OnControllerColliderHit(ControllerColliderHit hit)
    {
        // Landing: only surfaces facing mostly upward count as ground
        if (state == SkuaState.Landing && hit.normal.y > 0.7f)
        {
            velocity.y = 0f;
            if (animator != null && animator.isActiveAndEnabled) animator.SetTrigger("land");
            SetState(realisticBehaviour ? SkuaState.Stalking : SkuaState.Waiting);
        }
    }

    // Who scared this enemy (the collider's GameObject), null while not scared
    public GameObject ScaredBy { get; private set; }

    // Raised once, the moment an enemy becomes scared: (enemy, scarer)
    public static event System.Action<EnemyScript, GameObject> Scared;
    public static event System.Action<SkuaState> ThreatenedNest;

    void OnTriggerEnter(Collider other)
    {
        if (scared || state == SkuaState.Leaving) return;
        if (other.gameObject.tag == "Penguin")
        {
            scared = true;
            ScaredBy = other.gameObject;
            ChangeToFlyingAway(SkuaState.Fleeing);
            Scared?.Invoke(this, other.gameObject);
        }
    }

    // Used by the penguins to decide if this skua is a target they should go and scare.
    // Fleeing or leaving -> no longer a threat.
    // Circling or landing in the air -> the penguins cannot reach it, so they ignore it
    // and can keep doing other things (incubating, eating) until it lands or dives.
    public bool IsScared()
    {
        return scared
            || state == SkuaState.Leaving
            || state == SkuaState.Circling
            || state == SkuaState.Landing && realisticBehaviour;
    }
}

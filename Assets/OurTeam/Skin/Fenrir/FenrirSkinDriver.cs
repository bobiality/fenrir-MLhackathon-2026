// FenrirSkinDriver — VISUAL ONLY (allowed by the organizers on 2026-11-28: "skripty ktoré riadia vizuál sú v pohode",
// "je na vás kedy sa spustí alebo na základe čoho sa bude prepínať").
//
// Sits on the fancy model (TournamentView layer, no colliders) and does exactly one thing: it sets parameters of the
// skin's own Animator so the wolf matches what the robot is doing.
//
//   READS  : the robot root Rigidbody (isKinematic, linearVelocity, angularVelocity), the arm HingeJoint (velocity,
//            useMotor) and RobotAgent.weightedAverageHealth (the value the HP bar shows) — read only.
//   WRITES : Animator parameters of the skin (Unleashed, Howl, Moving, RunRate, Bite). Nothing else.
//
// It never changes physics, HP, rewards, observations, colliders, the agent or the match: no AddForce, no setters on
// Rigidbody / joints / transforms / agent of the robot.
//
//   HP bar 100 % .. 70 %   -> phase 1: grey "Bound" wolf in cold chains
//   HP bar drops to 70 %   -> howl + ignition -> phase 2: burning "Unleashed" wolf until the round ends
//   HP back to full (new round / new episode) -> "Bound" again
//   robot released ("FIGHT!!")  -> a short howl (still grey)
//   robot drives / turns        -> gallop, cadence follows the speed (backwards when reversing)
//   robot stands                -> idle stance
//   arm fired / swings          -> bite

using UnityEngine;

[DisallowMultipleComponent]
public sealed class FenrirSkinDriver : MonoBehaviour {
    [SerializeField] Animator animator;

    [Header("Phases (HP as shown on the bar: 0 = dead, 1 = full)")]
    [SerializeField, Range(0f, 1f)] float unleashAtHp = 0.70f;   // phase 2 starts at or below this
    [SerializeField, Range(0f, 1f)] float rebindAtHp = 0.90f;    // phase 1 again at or above this (new round)
    [SerializeField] float deathHealth = 0.2f;                   // weighted HP at which the robot dies = 0 % on the bar
    [SerializeField] bool howlAtStart = true;                    // grey howl when the robot is released

    [Header("Run / idle")]
    [SerializeField] float moveOn = 0.25f;        // m/s: start running above this planar speed ...
    [SerializeField] float moveOff = 0.12f;       // ... and stop below this one
    [SerializeField] float turnOn = 1.5f;         // rad/s: turning on the spot also counts as moving
    [SerializeField] float turnOff = 0.8f;
    [SerializeField] float runRefSpeed = 1.6f;    // m/s at which the gallop plays at its authored cadence
    [SerializeField] float minRunRate = 0.6f;
    [SerializeField] float maxRunRate = 1.5f;

    [Header("Bite")]
    [SerializeField] float biteArmSpeed = 150f;   // deg/s of the arm hinge
    [SerializeField] float biteCooldown = 0.8f;   // s
    [SerializeField] float howlLock = 1.7f;       // s after a howl starts in which no bite is played

    static readonly int UnleashedId = Animator.StringToHash("Unleashed");
    static readonly int HowlId = Animator.StringToHash("Howl");
    static readonly int MovingId = Animator.StringToHash("Moving");
    static readonly int RunRateId = Animator.StringToHash("RunRate");
    static readonly int BiteId = Animator.StringToHash("Bite");

    Rigidbody body;
    HingeJoint arm;
    RobotAgent agent;
    bool unleashed, moving, wasFrozen, motorWasOn;
    float biteTimer, howlTimer;

    void Start() {
        if (animator == null) animator = GetComponentInChildren<Animator>(true);
        body = transform.parent != null ? transform.parent.GetComponentInParent<Rigidbody>() : null;
        if (body != null) {
            arm = body.GetComponentInChildren<HingeJoint>(true);
            agent = body.GetComponent<RobotAgent>();
        }
        if (animator == null || animator.runtimeAnimatorController == null || body == null) { enabled = false; return; }
        wasFrozen = body.isKinematic;
    }

    /// <summary>HP as the audience sees it on the bar: 0 at the death threshold, 1 at full health.</summary>
    float BarHp() {
        if (agent == null) return 1f;
        return Mathf.Clamp01((agent.weightedAverageHealth - deathHealth) / Mathf.Max(0.01f, 1f - deathHealth));
    }

    void Update() {
        float dt = Time.deltaTime;
        if (dt <= 0f || body == null || animator == null || !animator.isActiveAndEnabled) return;   // paused

        bool frozen = body.isKinematic;
        float hp = BarHp();

        // ---- phase 1 (Bound) <-> phase 2 (Unleashed), by HP
        if (unleashed) {
            if (hp >= rebindAtHp) {                       // HP was reset: a new round / episode
                unleashed = false;
                animator.SetBool(UnleashedId, false);
                animator.ResetTrigger(HowlId);
                animator.ResetTrigger(BiteId);
            }
        } else if (!frozen && hp <= unleashAtHp) {        // not while frozen: a beaten robot does not ignite on the result screen
            unleashed = true;
            howlTimer = howlLock;
            animator.ResetTrigger(BiteId);
            animator.SetBool(UnleashedId, true);
            animator.SetTrigger(HowlId);
        } else if (howlAtStart && wasFrozen && !frozen) { // "FIGHT!!"
            howlTimer = howlLock;
            animator.ResetTrigger(BiteId);
            animator.SetTrigger(HowlId);
        }
        wasFrozen = frozen;

        // ---- run / idle
        Vector3 v = frozen ? Vector3.zero : body.linearVelocity;
        float planar = new Vector2(v.x, v.z).magnitude;
        float yaw = frozen ? 0f : Mathf.Abs(body.angularVelocity.y);
        moving = moving ? (planar > moveOff || yaw > turnOff) : (planar > moveOn || yaw > turnOn);
        animator.SetBool(MovingId, moving);
        float rate = Mathf.Clamp(planar / Mathf.Max(0.01f, runRefSpeed), minRunRate, maxRunRate);
        if (Vector3.Dot(v, body.transform.forward) < -moveOn) rate = -rate;      // reversing: the gallop plays backwards
        animator.SetFloat(RunRateId, rate, 0.12f, dt);

        // ---- bite when the arm is fired (motor switched on) or swings fast
        biteTimer -= dt;
        howlTimer -= dt;
        bool motorOn = !frozen && arm != null && arm.useMotor;
        bool fired = motorOn && !motorWasOn;
        motorWasOn = motorOn;
        if (!frozen && arm != null && biteTimer <= 0f && howlTimer <= 0f && (fired || Mathf.Abs(arm.velocity) > biteArmSpeed)) {
            biteTimer = biteCooldown;
            animator.SetTrigger(BiteId);
        }
    }
}

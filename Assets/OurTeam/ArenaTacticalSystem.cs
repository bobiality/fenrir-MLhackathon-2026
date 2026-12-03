using System;
using System.Collections.Generic;
using UnityEngine;

/// Home-arena traps and bonuses (one component on the arena root -> exactly 1 human-review warning).
/// Organizer ruling (2026-11-28): every trap and bonus is a 0.2 x 0.2 x 0.2 cube; traps may move, but never toward a robot.
///
/// Static chicane (2026-11-28 21:30): the traps never move, so a single camera frame (ObservationStacks 1) shows
/// everything. Arena-local, centrally symmetric ((x,z) <-> (-x,-z)), no team/side checks, every robot treated the same:
///   Trap_Gate_A (-1.12, +1.12)   Trap_Gate_B (+1.12, -1.12) (diagonal wall pockets, Stage 3H)   Bonus_Left (-1.10, 0)   Bonus_Right (+1.10, 0)
/// (The old centre chicane made our own opening rush clip a gate cube; the corner pockets leave the spawn-to-spawn line free.)
/// All geometry is arena-local (the NeutralArena root has a 90 deg yaw). Nothing is instantiated at runtime.
///
/// - Trap hit: fixed raw -0.28 on every zone (= -35 % of the tournament bar), then 3.5 s trap immunity for that robot.
/// - Bonus_Left / Bonus_Right: +0.18 on every zone of a damaged robot; 0.2 s later the cube drops to y -5 and
///   returns 5.5 s after the pick-up.
/// - Mandatory training reward (README 2.2 / 6.3, eb9bb13): trap hit -0.08, bonus pick-up +0.08 (once per hit / pick-up,
///   never per step), each robot's total per episode clamped to +-0.25. Agent rewards only count in training.
/// - TournamentManager.OnRoundBegin (4936420, Space bar, robots still frozen) puts every cube back home. The training and
///   validation scenes have no TournamentManager; there the respawn-based reset below does the same.
/// Hits are polled in FixedUpdate with Physics.OverlapBox of exactly the cube (half extents 0.10, triggers ignored)
/// and only while the cube's own trigger collider is enabled, so the validator's "Traps and buffs" control pass
/// (collider disabled) measures cleanly. The collider's enabled flag is never written by this script.
[DisallowMultipleComponent]
public class ArenaTacticalSystem : MonoBehaviour {
    [Header("Objects (0.2 m cubes, children of the arena root)")]
    [SerializeField] Transform trapGateA, trapGateB;
    [SerializeField] Transform bonusLeft, bonusRight;

    [Header("Traps")]
    [SerializeField] float trapDamage = 0.28f;
    [SerializeField] float immunitySeconds = 3.5f;

    [Header("Bonuses")]
    [SerializeField] float bonusHeal = 0.18f;
    [SerializeField] float bonusCooldown = 5.5f;
    [SerializeField] float bonusHideDelay = 0.2f;
    [SerializeField] float hiddenY = -5f;

    [Header("Training reward (mandatory, README 2.2 / 6.3)")]
    [SerializeField, Range(-0.1f, -0.02f)] float trapReward = -0.08f;
    [SerializeField, Range(0.02f, 0.1f)] float bonusReward = 0.08f;
    [SerializeField] float rewardCapPerEpisode = 0.25f;

    [Header("Robots")]
    [SerializeField] float robotSearchRadius = 5f;

    static readonly Vector3 CubeHalfExtents = new Vector3(0.10f, 0.10f, 0.10f);

    public struct RobotStats { public int trapHits; public float trapDamage; public int bonuses; public float healed; }
    /// (robot, trap name, raw damage applied to every zone)
    public event Action<RobotAgent, string, float> TrapFired;
    /// (robot, pad name, actually restored mean HP)
    public event Action<RobotAgent, string, float> BonusTaken;

    class Mine { public Transform t; public Collider col; public Vector3 home; }
    class Pad {
        public Transform t; public Collider col; public Vector3 home;
        public bool used; public float hideAt, showAt; public bool hidden;
    }

    readonly List<Mine> mines = new List<Mine>();
    readonly List<Pad> pads = new List<Pad>();
    readonly List<RobotAgent> robots = new List<RobotAgent>();
    readonly HashSet<RobotAgent> subscribed = new HashSet<RobotAgent>();
    readonly Dictionary<RobotAgent, float> immuneUntil = new Dictionary<RobotAgent, float>();
    readonly Dictionary<RobotAgent, RobotStats> stats = new Dictionary<RobotAgent, RobotStats>();
    readonly Dictionary<RobotAgent, Rigidbody> bodies = new Dictionary<RobotAgent, Rigidbody>();
    readonly Collider[] hits = new Collider[64];
    readonly HashSet<RobotAgent> hitThisStep = new HashSet<RobotAgent>();
    readonly Dictionary<RobotAgent, (int episode, float sum)> rewardSum = new Dictionary<RobotAgent, (int, float)>();
    Turnaj.TournamentManager manager;
    float nextRefresh;
    bool resetPending;

    public IReadOnlyList<RobotAgent> Robots => robots;
    public RobotStats GetStats(RobotAgent r) => r != null && stats.TryGetValue(r, out var s) ? s : default;
    public void ClearStats() => stats.Clear();
    /// Positions (arena-local) of all trap and bonus cubes and the cube's half diagonal; used by training-only spawn helpers.
    public void GetMineRestPositions(List<Vector3> pos, List<float> radius) {
        pos.Clear(); radius.Clear();
        foreach (var m in mines) { pos.Add(m.home); radius.Add(0.1414f); }
        foreach (var p in pads) { pos.Add(p.home); radius.Add(0.1414f); }
    }

    void Awake() {
        AddMine(trapGateA);
        AddMine(trapGateB);
        AddPad(bonusLeft);
        AddPad(bonusRight);
    }

    void AddMine(Transform t) {
        if (t == null) return;
        mines.Add(new Mine { t = t, col = t.GetComponent<Collider>(), home = t.localPosition });
    }

    void AddPad(Transform t) {
        if (t == null) return;
        pads.Add(new Pad { t = t, col = t.GetComponent<Collider>(), home = t.localPosition });
    }

    void OnEnable() {
        manager = FindAnyObjectByType<Turnaj.TournamentManager>();   // null outside the tournament scene
        if (manager != null) manager.OnRoundBegin.AddListener(ResetArena);
    }

    void OnDisable() { Unsubscribe(); }
    void OnDestroy() { Unsubscribe(); }

    void Unsubscribe() {
        foreach (var r in subscribed) if (r != null) r.OnRobotRespawn -= HandleRespawn;
        subscribed.Clear();
        if (manager != null) manager.OnRoundBegin.RemoveListener(ResetArena);
        manager = null;
    }

    // Mandatory reward, clamped per robot and episode to +-rewardCapPerEpisode.
    void Reward(RobotAgent r, float v) {
        int ep = r.CompletedEpisodes;
        if (!rewardSum.TryGetValue(r, out var b) || b.episode != ep) b = (ep, 0f);
        float next = Mathf.Clamp(b.sum + v, -rewardCapPerEpisode, rewardCapPerEpisode);
        rewardSum[r] = (ep, next);
        if (next != b.sum) r.AddReward(next - b.sum);
    }

    // Only sets a flag: it runs inside RobotAgent.OnEpisodeBegin before the HP reset and must never throw.
    void HandleRespawn(object sender, EventArgs e) { resetPending = true; }

    // ---------------------------------------------------------------- robots (hit detection only)

    void RefreshRobots() {
        robots.Clear();
        var parent = transform.parent;
        if (parent != null) {
            foreach (var r in parent.GetComponentsInChildren<RobotAgent>(false)) if (Near(r)) robots.Add(r);
        }
        if (robots.Count == 0) {
            foreach (var r in FindObjectsByType<RobotAgent>(FindObjectsSortMode.None)) if (r.isActiveAndEnabled && Near(r)) robots.Add(r);
        }
        foreach (var r in robots) {
            if (!bodies.ContainsKey(r)) bodies[r] = r.GetComponent<Rigidbody>();
            if (subscribed.Add(r)) r.OnRobotRespawn += HandleRespawn;
        }
    }

    // Which robots belong to this arena (several arenas can share a scene). Never used for trap motion.
    bool Near(RobotAgent r) {
        var p = transform.InverseTransformPoint(r.transform.position);
        return new Vector2(p.x, p.z).magnitude <= robotSearchRadius && Mathf.Abs(p.y) < 2f;
    }

    // Frozen robots (isKinematic: countdown / round over in the tournament and the eval runner) are ignored.
    bool Live(RobotAgent r) => bodies.TryGetValue(r, out var b) && b != null && !b.isKinematic;

    static float MinHp(RobotAgent r) {
        float m = 1f;
        if (r.zoneComponents == null) return m;
        foreach (var z in r.zoneComponents) if (z != null) m = Mathf.Min(m, z.CurrentHealth);
        return m;
    }

    static float MeanHp(RobotAgent r) {
        if (r.zoneComponents == null || r.zoneComponents.Length == 0) return 1f;
        float s = 0f; int n = 0;
        foreach (var z in r.zoneComponents) if (z != null) { s += z.CurrentHealth; n++; }
        return n > 0 ? s / n : 1f;
    }

    static void ChangeAll(RobotAgent r, float v) {
        if (r.zoneComponents == null) return;
        foreach (var z in r.zoneComponents) if (z != null) z.ChangeHealth(v);
    }

    // ---------------------------------------------------------------- loop

    void FixedUpdate() {
        float now = Time.fixedTime;
        if (now >= nextRefresh || robots.Exists(r => r == null)) { RefreshRobots(); nextRefresh = now + 1f; }

        // Deferred reset: OnRobotRespawn fires before ResetHealth(), so check full HP one step later.
        if (resetPending) {
            resetPending = false;
            if (robots.Count > 0 && robots.TrueForAll(r => r != null && MinHp(r) > 0.999f)) ResetArena();
        }

        foreach (var p in pads) {
            if (p.used && !p.hidden && now >= p.hideAt) { p.hidden = true; SetY(p.t, hiddenY); }
            if (p.used && now >= p.showAt) { p.used = false; p.hidden = false; p.t.localPosition = p.home; }
        }

        CheckMines(now);
        CheckPads(now);
    }

    void ResetArena() {
        foreach (var m in mines) m.t.localPosition = m.home;
        foreach (var p in pads) { p.used = false; p.hidden = false; p.t.localPosition = p.home; }
        immuneUntil.Clear();
    }

    static void SetY(Transform t, float y) { var p = t.localPosition; p.y = y; t.localPosition = p; }

    // Robots whose solid colliders reach into the cube itself (exact 0.2 m box, triggers ignored).
    void Overlapping(Transform t) {
        hitThisStep.Clear();
        if (t.localPosition.y < -1f) return;   // hidden pad
        int n = Physics.OverlapBoxNonAlloc(t.position, CubeHalfExtents, hits, t.rotation, ~0, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < n; i++) {
            var ra = hits[i].GetComponentInParent<RobotAgent>();
            if (ra != null && robots.Contains(ra) && Live(ra)) hitThisStep.Add(ra);
        }
    }

    void CheckMines(float now) {
        foreach (var m in mines) {
            if (m.col == null || !m.col.enabled) continue;
            Overlapping(m.t);
            foreach (var r in hitThisStep) {
                if (immuneUntil.TryGetValue(r, out var until) && now < until) continue;
                ChangeAll(r, -trapDamage);
                Reward(r, trapReward);
                immuneUntil[r] = now + immunitySeconds;
                var s = GetStats(r); s.trapHits++; s.trapDamage += trapDamage; stats[r] = s;
                TrapFired?.Invoke(r, m.t.name, trapDamage);
            }
        }
    }

    void CheckPads(float now) {
        foreach (var p in pads) {
            if (p.used || p.col == null || !p.col.enabled) continue;
            Overlapping(p.t);
            foreach (var r in hitThisStep) {
                float before = MeanHp(r);
                if (before >= 0.995f) continue;          // a full-HP robot does not waste the bonus
                ChangeAll(r, bonusHeal);
                Reward(r, bonusReward);
                float gained = MeanHp(r) - before;
                var s = GetStats(r); s.bonuses++; s.healed += gained; stats[r] = s;
                BonusTaken?.Invoke(r, p.t.name, gained);
                p.used = true; p.hideAt = now + bonusHideDelay; p.showAt = now + bonusCooldown;
                break;
            }
        }
    }
}

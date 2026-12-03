// TRAINING-ONLY reward shaper (scene object in generated training scenes; never on a robot or arena prefab).
// Active only while a Python trainer is connected (Academy.Instance.IsCommunicatorOn).
//   mine hit  -> -0.12 (plus the arena's own mandatory -0.08)   bonus pad -> +0.5 x actually restored mean HP
// Shaping per robot per episode is capped to [MinPerEpisode, MaxPerEpisode] so it can never outweigh a win/loss (+/-1).
//
// combatShaping (Stage 3C Berserker, off by default so older scenes behave as before) - only for trained robots
// (BehaviorType Default, both TeamIds: in self-play the learning team swaps, InferenceOnly bosses are excluded),
// each term with its own per-episode cap:
//   weapon zone hits the enemy robot (DamageDealt > 0.005)            +0.12 per hit (0.25 s cooldown), cap +0.36  Combat/WeaponHits
//   enemy > 1.05 m, hammer cocked (hinge < 25 deg), closing > 0.1 m/s +0.006/s, cap +0.10                         Combat/CockedSeconds
//   enemy < 0.78 m in the +-30 deg front cone, hammer falling > 35 deg/s  +0.025/s, cap +0.15                    Combat/StrikeSeconds
//   no robot-robot damage (> 0.005 dealt/taken) for 1 s and speed < 0.25 m/s  -0.04/s, cap -1.20                 Combat/StallSeconds
//   clinch break: no robot-robot damage for > 1.2 s with the enemy < 0.95 m for > 0.8 s, then distance > 0.98 m
//                 +0.04 (3 s cooldown), cap +0.20; a robot-robot hit ends the clinch without a bonus     Combat/ClinchBreaks
//   farther than 1.45 m from the environment centre (back to the wall)  -0.03/s, cap -0.35                      Combat/WallSeconds
// refereeSeparator (Stage 3F, off by default): per environment pair (bosses included) the tournament referee W x2 is
// simulated 1:1 like TournamentManager.Separate/Push (each robot: VelocityChange 2.5 m/s away from the other + 0.8 m/s up
// on every non-kinematic Rigidbody) once both robots stayed < 1.05 m apart and slower than 0.28 m/s for 3.8 s while their
// summed weightedAverageHealth fell by < 0.05 (a static wall pin drains ~0.005/s through contact pressure, which a human
// referee does not see as action; real hammer hits are 0.05-0.25); cooldown 4 s per environment.                                            Combat/RefereeSeparates
// Per-episode averages are written when the episode ends (Combat/*).
using System.Collections.Generic;
using System.Linq;
using Unity.MLAgents;
using Unity.MLAgents.Policies;
using UnityEngine;

[DefaultExecutionOrder(100)]   // after AIJamManager.Start / GauntletSpawner.Start instantiated the team arenas and robots
public class ArenaTrainingShaper : MonoBehaviour {
    public float trapPenalty = -0.12f;
    public float healRewardPerHp = 0.5f;
    public float minPerEpisode = -0.6f;
    public float maxPerEpisode = 0.4f;

    [Header("Combat shaping (Stage 3C)")]
    public bool combatShaping = false;
    public float weaponHitReward = 0.12f, weaponHitCap = 0.36f, weaponHitMinDamage = 0.005f, weaponHitCooldown = 0.25f;
    public float cockedMinDist = 1.05f, cockedMaxAngle = 25f, cockedMinClosing = 0.10f, cockedPerSec = 0.006f, cockedCap = 0.10f;
    public float strikeMaxDist = 0.78f, strikeCone = 30f, strikeMinVel = 35f, strikePerSec = 0.025f, strikeCap = 0.15f;
    public float stallAfter = 1.0f, stallMaxSpeed = 0.25f, stallPerSec = -0.04f, stallCap = -1.20f, robotHitMinDamage = 0.005f;
    public float clinchAfter = 1.2f, clinchMaxDist = 0.95f, clinchMinSec = 0.8f, clinchBreakDist = 0.98f;
    public float clinchBreakReward = 0.04f, clinchBreakCooldown = 3.0f, clinchBreakCap = 0.20f;
    public float wallDist = 1.45f, wallPerSec = -0.03f, wallCap = -1.00f;
    public float spinCone = 45f, spinMaxYaw = 1.8f, spinPerRadSec = -0.015f, spinCap = -0.25f;   // yaw damper while facing the enemy

    [Header("Referee W x2 simulation (Stage 3F)")]
    public bool refereeSeparator = false;
    public float refMaxDist = 1.05f, refMaxSpeed = 0.28f, refAfter = 3.8f, refCooldown = 4.0f, refMaxHpLoss = 0.05f;
    public float refSpeed = 2.5f, refLift = 0.8f;   // = TournamentManager.SeparatorSpeed / SeparatorLift

    readonly Dictionary<RobotAgent, (int episode, float sum)> budget = new Dictionary<RobotAgent, (int, float)>();
    readonly List<ArenaTacticalSystem> hooked = new List<ArenaTacticalSystem>();

    class Fighter {
        public RobotAgent r; public Rigidbody rb; public HingeJoint joint; public Transform env;
        public int episode = -1;
        public float lastRobotHit, lastWeaponHit = -10f, lastClinchBreak = -10f;
        public float hitSum, cockSum, strikeSum, stallSum, clinchSum, clinchSec, wallSum, spinSum;
        public int weaponHits, downStrokes, clinchBreaks, refSeparates;
        public float stallSec, cockSec, strikeSec, armAngleSum, armAngleNearSum, nearSec, epSec, wallSec, spinSec;
        public bool falling;
    }
    readonly List<Fighter> fighters = new List<Fighter>();

    class Pair {
        public RobotAgent a, b; public Rigidbody ra, rb; public Fighter fa, fb;
        public int episode = -1;
        public float hpRef, lastSeparate = -10f, clinchSec;
        public int separates;
    }
    readonly List<Pair> pairs = new List<Pair>();
    int totalSeparates;

    void Start() {
        if (!Academy.IsInitialized || !Academy.Instance.IsCommunicatorOn) { enabled = false; return; }
        foreach (var t in FindObjectsByType<ArenaTacticalSystem>(FindObjectsSortMode.None)) {
            t.TrapFired += OnTrap;
            t.BonusTaken += OnBonus;
            hooked.Add(t);
        }
        if (combatShaping) HookFighters();
        if (refereeSeparator) HookPairs();
        Debug.Log($"[ArenaTrainingShaper] hooked {hooked.Count} arenas, combatShaping={combatShaping} fighters={fighters.Count} " +
                  $"(team0 {fighters.Count(f => f.r.GetComponent<BehaviorParameters>().TeamId == 0)}), refereeSeparator={refereeSeparator} pairs={pairs.Count}");
    }

    static bool Trained(RobotAgent r) {
        var bp = r != null ? r.GetComponent<BehaviorParameters>() : null;
        return bp != null && bp.BehaviorType == BehaviorType.Default;
    }

    static Transform EnvOf(Transform t) {
        for (var p = t; p != null; p = p.parent) if (p.CompareTag("Environment")) return p;
        return t.parent;
    }

    void HookFighters() {
        foreach (var r in FindObjectsByType<RobotAgent>(FindObjectsSortMode.None)) {
            if (!Trained(r)) continue;
            var arm = r.GetComponentInChildren<ArmComponent>();
            var f = new Fighter { r = r, rb = r.GetComponent<Rigidbody>(), joint = arm != null ? arm.GetComponent<HingeJoint>() : null, env = EnvOf(r.transform) };
            foreach (var z in r.GetComponentsInChildren<CollisionZoneBehaviour>(true)) {
                bool weapon = z.gameObject.name.ToLowerInvariant().Contains("weapon");
                z.OnCollision += (s, e) => OnZoneHit(f, weapon, e);
            }
            fighters.Add(f);
        }
    }

    // Every environment with exactly two robots (trained or InferenceOnly boss) gets a simulated referee.
    void HookPairs() {
        foreach (var envGo in GameObject.FindGameObjectsWithTag("Environment")) {
            var robots = envGo.GetComponentsInChildren<RobotAgent>();
            if (robots.Length != 2) continue;
            var p = new Pair { a = robots[0], b = robots[1], ra = robots[0].GetComponent<Rigidbody>(), rb = robots[1].GetComponent<Rigidbody>() };
            p.fa = fighters.FirstOrDefault(f => f.r == p.a);
            p.fb = fighters.FirstOrDefault(f => f.r == p.b);
            pairs.Add(p);
        }
    }

    void OnDestroy() {
        foreach (var t in hooked) if (t != null) { t.TrapFired -= OnTrap; t.BonusTaken -= OnBonus; }
        hooked.Clear();
    }

    void OnTrap(RobotAgent r, string mine, float raw) {
        Give(r, trapPenalty);
        if (!Trained(r)) return;
        Academy.Instance.StatsRecorder.Add("Arena/Trap Hits", 1f, StatAggregationMethod.Sum);
        Academy.Instance.StatsRecorder.Add("Arena/Trap Damage", raw, StatAggregationMethod.Sum);
    }

    void OnBonus(RobotAgent r, string pad, float gained) {
        if (gained <= 0f) return;
        Give(r, healRewardPerHp * gained);
        if (!Trained(r)) return;
        Academy.Instance.StatsRecorder.Add("Arena/Bonus Taken", 1f, StatAggregationMethod.Sum);
        Academy.Instance.StatsRecorder.Add("Arena/Bonus HP", gained, StatAggregationMethod.Sum);
    }

    void Give(RobotAgent r, float v) {
        if (r == null) return;
        int ep = r.CompletedEpisodes;
        if (!budget.TryGetValue(r, out var b) || b.episode != ep) b = (ep, 0f);
        float next = Mathf.Clamp(b.sum + v, minPerEpisode, maxPerEpisode);
        float applied = next - b.sum;
        budget[r] = (ep, next);
        if (applied != 0f) r.AddReward(applied);
    }

    // ---------------------------------------------------------------- combat shaping

    void OnZoneHit(Fighter f, bool weapon, CollisionZoneBehaviour.CollisionEventArgs e) {
        if (f.r == null) return;
        bool robot = e.colliderHitName == "Robot" || e.colliderHitName == "RobotArm";
        if (robot && (e.DamageDealt > robotHitMinDamage || e.Damage > robotHitMinDamage)) f.lastRobotHit = Time.fixedTime;
        if (!weapon || e.colliderHitName != "Robot" || e.DamageDealt <= weaponHitMinDamage) return;
        if (Time.fixedTime - f.lastWeaponHit < weaponHitCooldown) return;
        f.lastWeaponHit = Time.fixedTime;
        f.weaponHits++;
        Capped(f, ref f.hitSum, weaponHitReward, weaponHitCap);
    }

    static void Capped(Fighter f, ref float sum, float v, float cap) {
        float next = cap >= 0f ? Mathf.Min(sum + v, cap) : Mathf.Max(sum + v, cap);
        float applied = next - sum;
        sum = next;
        if (applied != 0f) f.r.AddReward(applied);
    }

    void FixedUpdate() {
        float dt = Time.fixedDeltaTime;
        if (combatShaping) CombatStep(dt);
        if (refereeSeparator) RefereeStep(dt);
    }

    // TournamentManager.Separate/Push 1:1 (dir = horizontal B - A; A pushed along -dir, B along +dir).
    void RefereeStep(float dt) {
        float now = Time.fixedTime;
        foreach (var p in pairs) {
            if (p.a == null || p.b == null || p.ra == null || p.rb == null) continue;
            int ep = p.a.CompletedEpisodes + p.b.CompletedEpisodes;
            if (ep != p.episode) { p.episode = ep; p.clinchSec = 0f; }
            if (p.ra.isKinematic || p.rb.isKinematic) { p.clinchSec = 0f; continue; }   // dead / respawning
            Vector3 d = p.b.transform.position - p.a.transform.position; d.y = 0f;
            if (d.magnitude >= refMaxDist) { p.clinchSec = 0f; continue; }
            float hp = p.a.weightedAverageHealth + p.b.weightedAverageHealth;
            if (p.clinchSec <= 0f || hp > p.hpRef) p.hpRef = hp;                       // window start / heal
            if (p.hpRef - hp > refMaxHpLoss) { p.clinchSec = 0f; p.hpRef = hp; continue; }   // real exchange
            Vector3 va = p.ra.linearVelocity, vb = p.rb.linearVelocity; va.y = vb.y = 0f;
            if (va.magnitude < refMaxSpeed && vb.magnitude < refMaxSpeed) p.clinchSec += dt;
            if (p.clinchSec < refAfter || now - p.lastSeparate < refCooldown) continue;
            Vector3 dir = d.sqrMagnitude < 1e-4f ? Vector3.forward : d.normalized;
            Push(p.a, -dir);
            Push(p.b, dir);
            p.lastSeparate = now;
            p.clinchSec = 0f;
            p.separates++;
            totalSeparates++;
            if (p.fa != null) p.fa.refSeparates++;
            if (p.fb != null) p.fb.refSeparates++;
        }
    }

    void Push(RobotAgent robot, Vector3 dir) {
        var dv = dir * refSpeed + Vector3.up * refLift;
        foreach (var rb in robot.GetComponentsInChildren<Rigidbody>())
            if (!rb.isKinematic) rb.AddForce(dv, ForceMode.VelocityChange);
    }

    void CombatStep(float dt) {
        foreach (var f in fighters) {
            if (f.r == null || f.rb == null) continue;
            if (f.r.CompletedEpisodes != f.episode) { Flush(f); f.episode = f.r.CompletedEpisodes; }
            var enemy = f.r.enemyRobot;
            if (enemy == null) continue;
            f.epSec += dt;

            Vector3 c = f.env != null ? f.env.position : Vector3.zero;
            Vector3 rel = f.r.transform.position - c; rel.y = 0f;
            if (rel.magnitude > wallDist) {
                f.wallSec += dt;
                Capped(f, ref f.wallSum, wallPerSec * dt, wallCap);
            }

            Vector3 to = enemy.transform.position - f.r.transform.position; to.y = 0f;
            float dist = to.magnitude;
            Vector3 dir = dist > 1e-4f ? to / dist : Vector3.zero;
            Vector3 v = f.rb.linearVelocity; v.y = 0f;
            Vector3 fwd = f.r.transform.forward; fwd.y = 0f;
            float angle = f.joint != null ? f.joint.angle : 0f;
            float armVel = f.joint != null ? f.joint.velocity : 0f;
            f.armAngleSum += angle * dt;

            float yawRate = Mathf.Abs(f.rb.angularVelocity.y);
            if (dist > 1e-4f && Vector3.Angle(fwd, dir) < spinCone && yawRate > spinMaxYaw) {
                f.spinSec += dt;
                Capped(f, ref f.spinSum, spinPerRadSec * (yawRate - spinMaxYaw) * dt, spinCap);
            }

            bool fallingNow = armVel > strikeMinVel;
            if (fallingNow && !f.falling) f.downStrokes++;
            f.falling = fallingNow;

            if (dist > cockedMinDist && f.joint != null && angle < cockedMaxAngle && Vector3.Dot(v, dir) > cockedMinClosing) {
                f.cockSec += dt;
                Capped(f, ref f.cockSum, cockedPerSec * dt, cockedCap);
            }
            if (dist < strikeMaxDist) {
                f.nearSec += dt;
                f.armAngleNearSum += angle * dt;
                if (fallingNow && Vector3.Angle(fwd, dir) <= strikeCone) {
                    f.strikeSec += dt;
                    Capped(f, ref f.strikeSum, strikePerSec * dt, strikeCap);
                }
            }
            if (Time.fixedTime - f.lastRobotHit > stallAfter && v.magnitude < stallMaxSpeed) {
                f.stallSec += dt;
                Capped(f, ref f.stallSum, stallPerSec * dt, stallCap);
            }
            float sinceHit = Time.fixedTime - f.lastRobotHit;
            if (sinceHit <= clinchAfter) f.clinchSec = 0f;          // a robot-robot hit ends the clinch (no break bonus)
            else if (dist < clinchMaxDist) f.clinchSec += dt;
            else if (dist > clinchBreakDist) {
                if (f.clinchSec > clinchMinSec && Time.fixedTime - f.lastClinchBreak >= clinchBreakCooldown) {
                    f.lastClinchBreak = Time.fixedTime;
                    f.clinchBreaks++;
                    Capped(f, ref f.clinchSum, clinchBreakReward, clinchBreakCap);
                }
                f.clinchSec = 0f;
            }
        }
    }

    void Flush(Fighter f) {
        if (f.episode >= 0 && f.epSec > 1f) {
            var s = Academy.Instance.StatsRecorder;
            s.Add("Combat/WeaponHits", f.weaponHits);
            s.Add("Combat/StallSeconds", f.stallSec);
            s.Add("Combat/CockedSeconds", f.cockSec);
            s.Add("Combat/StrikeSeconds", f.strikeSec);
            s.Add("Combat/HammerDownStrokes", f.downStrokes);
            s.Add("Combat/ArmAngleMean", f.armAngleSum / f.epSec);
            if (f.nearSec > 0.5f) s.Add("Combat/ArmAngleNear", f.armAngleNearSum / f.nearSec);
            s.Add("Combat/ClinchBreaks", f.clinchBreaks);
            s.Add("Combat/WallSeconds", f.wallSec);
            s.Add("Combat/SpinSeconds", f.spinSec);
            if (refereeSeparator) s.Add("Combat/RefereeSeparates", f.refSeparates);
            s.Add("Combat/ShapingSum", f.hitSum + f.cockSum + f.strikeSum + f.stallSum + f.clinchSum + f.wallSum + f.spinSum);
        }
        f.lastRobotHit = Time.fixedTime;
        f.lastWeaponHit = f.lastClinchBreak = -10f;
        f.hitSum = f.cockSum = f.strikeSum = f.stallSum = f.clinchSum = f.clinchSec = f.wallSum = f.spinSum = 0f;
        f.weaponHits = f.downStrokes = f.clinchBreaks = f.refSeparates = 0;
        f.stallSec = f.cockSec = f.strikeSec = f.armAngleSum = f.armAngleNearSum = f.nearSec = f.epSec = f.wallSec = f.spinSec = 0f;
        f.falling = false;
    }
}

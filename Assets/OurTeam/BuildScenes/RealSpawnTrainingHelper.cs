// TRAINING-ONLY scene helper (never on a robot or arena prefab). Placed on its own scene object in generated training scenes.
// Per new episode and per environment: 75 % real tournament spawns (Home/Guest SpawnPoints of the team arena, side swap 50/50),
// 25 % random ring spawn (0.8-1.7 m, opposite sectors) at >= 0.45 m from every trap / bonus cube (static chicane)
// and >= 0.9 m between robots.
// Falls/flips inside a marker-mode episode respawn on the robot's own marker (mirrored if the opponent is < 0.5 m away), like TournamentManager.
// Environments without SpawnPoints (neutral arena) are left to AIJamManager.MoveRobot, unless neutralVirtualSpawns adds markers at (0,0,-/+1.2).
using System;
using System.Collections.Generic;
using Turnaj;
using UnityEngine;
using Random = UnityEngine.Random;

[DefaultExecutionOrder(100)]   // Start after AIJamManager.Start -> our OnRobotRespawn handler runs after MoveRobot
public class RealSpawnTrainingHelper : MonoBehaviour {
    [Range(0f, 1f)] public float realSpawnShare = 0.75f;
    public float mineClearance = 0.45f;   // from the cube (half diagonal 0.1414 added per cube)
    public float minSeparation = 0.9f;
    public float ringMin = 0.8f, ringMax = 1.7f;
    public float respawnClearance = 0.5f;
    public float spawnLift = 0.022f;
    [Tooltip("Environments with the built-in neutral arena (no SpawnPoints) get virtual Home/Guest markers at env-local (0,0,-/+1.2) like Turnaj NeutralArena.")]
    public bool neutralVirtualSpawns = false;
    public float neutralSpawnZ = 1.2f;

    class Env {
        public Transform arena;
        public RobotAgent[] robots;            // [0] = A, [1] = B (AIJamManager instantiation order)
        public Transform home, guest;
        public bool markerMode;
        public bool aIsHome;
        public readonly int[] lastCompleted = { -1, -1 };
        public readonly Pose?[] pending = new Pose?[2];
        public int pendingFrame = -10;
        public readonly List<Vector3> mines = new List<Vector3>();
        public readonly List<float> mineR = new List<float>();
        public ArenaTacticalSystem tactics;
    }

    readonly List<Env> envs = new List<Env>();
    public int RealEpisodes { get; private set; }
    public int RandomEpisodes { get; private set; }

    void Start() {
        foreach (var envGo in GameObject.FindGameObjectsWithTag("Environment")) {
            var robots = envGo.GetComponentsInChildren<RobotAgent>();
            if (robots.Length != 2) continue;
            Transform home = null, guest = null;
            foreach (var sp in envGo.GetComponentsInChildren<SpawnPoint>()) {
                if (sp.Side == SpawnSide.Home && home == null) home = sp.transform;
                if (sp.Side == SpawnSide.Guest && guest == null) guest = sp.transform;
            }
            if ((home == null || guest == null) && neutralVirtualSpawns) VirtualMarkers(envGo.transform, ref home, ref guest);
            if (home == null || guest == null) continue;
            var e = new Env { robots = robots, home = home, guest = guest, arena = FindArenaRoot(home, envGo.transform) };
            var tactics = envGo.GetComponentInChildren<ArenaTacticalSystem>();
            if (tactics != null) tactics.GetMineRestPositions(e.mines, e.mineR);
            e.tactics = tactics;
            envs.Add(e);
            for (int i = 0; i < 2; i++) {
                int idx = i; var env = e;
                robots[i].OnRobotRespawn += (s, a) => OnRespawn(env, idx);
            }
        }
        Debug.Log($"[RealSpawnTrainingHelper] {envs.Count} environments with SpawnPoints");
    }

    // Turnaj NeutralArena: Spawn Home (0,0,-1.2) yaw 0, Spawn Guest (0,0,+1.2) yaw 180. Markers are children of the active
    // built-in arena (direct child of the environment) so FindArenaRoot / ring spawns / mirroring work unchanged.
    void VirtualMarkers(Transform env, ref Transform home, ref Transform guest) {
        var arena = env.Find(AIJamManager.NeutralArenaName);
        if (arena == null || !arena.gameObject.activeInHierarchy) return;
        home = Marker(env, arena, "VirtualSpawn Home", -neutralSpawnZ, 0f);
        guest = Marker(env, arena, "VirtualSpawn Guest", neutralSpawnZ, 180f);
    }

    static Transform Marker(Transform env, Transform arena, string name, float z, float yaw) {
        var t = new GameObject(name).transform;
        t.SetParent(arena, false);
        t.SetPositionAndRotation(env.TransformPoint(new Vector3(0f, 0f, z)), env.rotation * Quaternion.Euler(0f, yaw, 0f));
        return t;
    }

    // The arena root is the direct child of the environment that contains the SpawnPoint.
    static Transform FindArenaRoot(Transform t, Transform env) {
        while (t.parent != null && t.parent != env) t = t.parent;
        return t;
    }

    void OnRespawn(Env e, int i) {
        var r = e.robots[i];
        if (r == null) return;
        int completed = r.CompletedEpisodes;
        if (completed != e.lastCompleted[i]) {
            e.lastCompleted[i] = completed;
            if (e.pending[i].HasValue && Time.frameCount - e.pendingFrame <= 1) {
                Place(r, e.pending[i].Value);
                e.pending[i] = null;
                return;
            }
            RollPlan(e, out var pa, out var pb);
            Place(r, i == 0 ? pa : pb);
            e.pending[1 - i] = i == 0 ? pb : pa;
            e.pending[i] = null;
            e.pendingFrame = Time.frameCount;
            return;
        }
        // Fall / flip inside the episode.
        if (!e.markerMode) return;
        bool home = (i == 0) == e.aIsHome;
        var pose = MarkerPose(home ? e.home : e.guest);
        var other = e.robots[1 - i];
        if (other != null) {
            var flat = other.transform.position - pose.position; flat.y = 0f;
            if (flat.magnitude < respawnClearance) {
                var c = e.arena.position;
                pose.position = new Vector3(2f * c.x - pose.position.x, pose.position.y, 2f * c.z - pose.position.z);
                pose.rotation *= Quaternion.Euler(0f, 180f, 0f);
            }
        }
        Place(r, pose);
    }

    void RollPlan(Env e, out Pose a, out Pose b) {
        e.markerMode = Random.value < realSpawnShare;
        if (!e.markerMode && TryRandom(e, out a, out b)) { RandomEpisodes++; return; }
        e.markerMode = true;
        e.aIsHome = Random.value < 0.5f;
        a = MarkerPose(e.aIsHome ? e.home : e.guest);
        b = MarkerPose(e.aIsHome ? e.guest : e.home);
        RealEpisodes++;
    }

    Pose MarkerPose(Transform m) =>
        new Pose(m.position + Vector3.up * spawnLift, Quaternion.Euler(0f, m.eulerAngles.y, 0f));

    bool TryRandom(Env e, out Pose a, out Pose b) {
        a = b = default;
        for (int k = 0; k < 40; k++) {
            float sA = Random.value < 0.5f ? 1f : -1f;
            Vector3 la = Ring(sA), lb = Ring(-sA);
            if (!Clear(e, la) || !Clear(e, lb)) continue;
            if (Vector2.Distance(new Vector2(la.x, la.z), new Vector2(lb.x, lb.z)) < minSeparation) continue;
            float y = e.home.localPosition.y;
            la.y = lb.y = y;
            a = new Pose(e.arena.TransformPoint(la) + Vector3.up * spawnLift, Quaternion.Euler(0f, Random.Range(0f, 360f), 0f));
            b = new Pose(e.arena.TransformPoint(lb) + Vector3.up * spawnLift, Quaternion.Euler(0f, Random.Range(0f, 360f), 0f));
            return true;
        }
        return false;
    }

    // Opposite angular sectors like AIJamManager.MoveRobot ([25,155] deg on one side, mirrored on the other).
    Vector3 Ring(float side) {
        float ang = Random.Range(25f, 155f) * Mathf.Deg2Rad * side;
        float rad = Random.Range(ringMin, ringMax);
        return new Vector3(Mathf.Cos(ang) * rad, 0f, Mathf.Sin(ang) * rad);
    }

    bool Clear(Env e, Vector3 local) {
        for (int m = 0; m < e.mines.Count; m++) {
            var p = e.mines[m];
            if (Vector2.Distance(new Vector2(local.x, local.z), new Vector2(p.x, p.z)) < e.mineR[m] + mineClearance) return false;
        }
        return true;
    }

    static void Place(RobotAgent robot, Pose p) {
        foreach (var rb in robot.GetComponentsInChildren<Rigidbody>()) {
            if (!rb.isKinematic) { rb.linearVelocity = Vector3.zero; rb.angularVelocity = Vector3.zero; }
        }
        robot.transform.SetPositionAndRotation(p.position, p.rotation);
        Physics.SyncTransforms();
    }
}

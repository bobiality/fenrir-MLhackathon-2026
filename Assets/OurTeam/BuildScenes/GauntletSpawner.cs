// TRAINING-ONLY scene helper (never on a robot or arena prefab). Stage 3C "Gauntlet": a different opponent and arena per
// training environment. It replaces AIJamManager.Start (the scene builder saves AIJamManager disabled) and does the same work:
// arena first, then robot A (trainee) and robot B (boss), ForceAgentCamera, respawn handler, GUI.
using System;
using UnityEngine;
using Random = UnityEngine.Random;

[DefaultExecutionOrder(-90)]   // before RealSpawnTrainingHelper / ArenaTrainingShaper (order 100)
public class GauntletSpawner : MonoBehaviour {
    [Serializable]
    public class Slot {
        public string environment;
        public GameObject arena;      // null = keep the built-in neutral arena
        public GameObject opponent;   // InferenceOnly boss
    }

    public GameObject trainee;
    public Slot[] slots = new Slot[0];

    void Awake() {
        var mgr = FindAnyObjectByType<AIJamManager>();
        if (mgr != null && mgr.enabled) mgr.enabled = false;   // its Start must not spawn a second set of robots
    }

    void Start() {
        var envs = GameObject.FindGameObjectsWithTag("Environment");
        int n = 0;
        foreach (var s in slots) {
            var env = Array.Find(envs, e => e.name == s.environment);
            if (env == null || trainee == null || s.opponent == null) { Debug.LogError($"[GauntletSpawner] bad slot {s.environment}"); continue; }
            AIJamManager.UseTeamArena(env, s.arena);
            var a = Instantiate(trainee.GetComponent<RobotAgent>(), env.transform);
            var b = Instantiate(s.opponent.GetComponent<RobotAgent>(), env.transform);
            AIJam.Validation.VisionLayers.ForceAgentCamera(a.gameObject);
            AIJam.Validation.VisionLayers.ForceAgentCamera(b.gameObject);
            a.gameObject.name = trainee.name;
            b.gameObject.name = s.opponent.name;
            a.OnRobotRespawn += (o, e) => MoveRobot(o as RobotAgent, 0);
            b.OnRobotRespawn += (o, e) => MoveRobot(o as RobotAgent, 1);
            var stats = env.GetComponentInChildren<StatisticsGUI>();
            if (stats != null) stats.SetRobots(a, b);
            var score = env.GetComponentInChildren<ScoreGUI>();
            if (score != null) score.SetRobots(a, b);
            n++;
            Debug.Log($"[GauntletSpawner] {env.name}: {(s.arena != null ? s.arena.name : "NeutralArena")} | {trainee.name} vs {s.opponent.name}");
        }
        Debug.Log($"[GauntletSpawner] {n}/{slots.Length} environments populated");
    }

    // Same as AIJamManager.MoveRobot (fallback; RealSpawnTrainingHelper overrides it on every respawn it handles).
    static void MoveRobot(RobotAgent robot, int idx) {
        if (robot == null) return;
        float angle = idx == 0 ? Random.Range(-25f, -155f) : Random.Range(25f, 155f);
        robot.transform.localRotation = Quaternion.identity;
        robot.transform.localPosition = new Vector3(0, 0.022f, 0) + Quaternion.Euler(0, angle, 0) * Vector3.forward * Random.Range(0.8f, 1.7f);
        robot.transform.localRotation = Quaternion.Euler(0, Random.Range(0f, 360f), 0);
        foreach (var body in robot.GetComponentsInChildren<Rigidbody>()) {
            if (body.isKinematic) continue;
            body.linearVelocity = Vector3.zero;
            body.angularVelocity = Vector3.zero;
        }
    }
}

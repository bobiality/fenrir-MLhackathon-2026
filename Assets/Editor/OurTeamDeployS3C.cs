// Stage 3C "Berserker Gauntlet" training build (training-only helpers on scene objects; robot / arena prefabs untouched).
//   Unity -batchmode -quit -projectPath <p> -executeMethod OurTeamBuilder.BatchDeployS3C -logFile <f>
// Boss copies (InferenceOnly, never submitted) go to Assets/_EvalTemp/Finalists. AIJamManager is saved disabled in the scene;
// GauntletSpawner populates the 5 environments with a different arena + opponent each.
using System;
using System.Linq;
using Unity.InferenceEngine;
using Unity.MLAgents.Policies;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

public static partial class OurTeamBuilder {
    const string BossPpoPath = FinDir + "/Boss_ppo2070_InferenceOnly.prefab";
    const string BossPanzPath = FinDir + "/Boss_Panzeres_InferenceOnly.prefab";
    const string PanzeresPath = "Assets/DatabaseOfRobots/XXX/Panzeres.prefab";
    static readonly Rf Berserker = new Rf { hit = 1.0f, dmg = 0.12f, timeout = 0.60f, facing = 0.80f, move = 0.45f, arm = 0.0f, combo = 0.85f, enemyDist = 0.55f, arenaPos = 0.20f };

    public static void BatchDeployS3C() {
        R.Clear();
        bool ok = true;
        try {
            var rules = LoadRules();
            ok &= ValidateOne(TriPath, rules);
            var tri = AssetDatabase.LoadAssetAtPath<GameObject>(TriPath);
            var home = AssetDatabase.LoadAssetAtPath<GameObject>(HomeArenaPath);
            ok &= CopyWithModel(BossPpoPath, AssetDatabase.LoadAssetAtPath<ModelAsset>($"{EvalModels}/ppo2070_26.5M.onnx"), true);
            ok &= MakePanzeresBoss();
            var bGm2 = AssetDatabase.LoadAssetAtPath<GameObject>(BossPath);
            var bPpo = AssetDatabase.LoadAssetAtPath<GameObject>(BossPpoPath);
            var bPz = AssetDatabase.LoadAssetAtPath<GameObject>(BossPanzPath);
            foreach (var b in new[] { bGm2, bPpo, bPz }) {
                if (b == null) { Log("!! boss missing"); ok = false; continue; }
                var bp = b.GetComponent<BehaviorParameters>();
                Log($"boss {b.name}: BehaviorType {bp.BehaviorType}, model {(bp.Model ? bp.Model.name : "NONE")}, TeamId {bp.TeamId}, name {bp.BehaviorName}, det {bp.DeterministicInference}");
                ok &= bp.BehaviorType == BehaviorType.InferenceOnly && bp.Model != null;
            }
            ok &= SameGeometry(tri, bGm2) && SameGeometry(tri, bPpo);
            if (!ok || home == null) { Log("!! precheck failed -> no build"); ok = false; return; }

            var oldFs = PlayerSettings.fullScreenMode;
            PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
            try {
                var path = MakeScene("Win_S3C_Berserker", tri, bGm2, Berserker);
                var sc = EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
                var mgr = sc.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<AIJamManager>(true)).Single();
                mgr.enabled = false;
                EditorUtility.SetDirty(mgr);
                var sp = new GameObject("GauntletSpawner (training only)").AddComponent<GauntletSpawner>();
                sp.trainee = tri;
                sp.slots = new[] {
                    new GauntletSpawner.Slot { environment = "Environment 1", arena = null, opponent = bGm2 },
                    new GauntletSpawner.Slot { environment = "Environment 2A", arena = home, opponent = bGm2 },
                    new GauntletSpawner.Slot { environment = "Environment 2B", arena = home, opponent = bPpo },
                    new GauntletSpawner.Slot { environment = "Environment 3A", arena = null, opponent = bPz },
                    new GauntletSpawner.Slot { environment = "Environment 3B", arena = home, opponent = bPz },
                };
                var rs = new GameObject("RealSpawnTrainingHelper (training only)").AddComponent<RealSpawnTrainingHelper>();
                rs.neutralVirtualSpawns = true;
                var sh = new GameObject("ArenaTrainingShaper (training only)").AddComponent<ArenaTrainingShaper>();
                sh.combatShaping = true;
                var envs = sc.GetRootGameObjects().Where(g => g.CompareTag("Environment")).Select(g => g.name).OrderBy(n => n).ToArray();
                if (!EditorSceneManager.SaveScene(sc, path)) throw new Exception("SaveScene failed " + path);
                Log($"[S3C] {path}: envs [{string.Join(",", envs)}]; AIJamManager disabled; " +
                    string.Join(" | ", sp.slots.Select(s => $"{s.environment}: {(s.arena ? s.arena.name : "Neutral")} vs {s.opponent.name}")) +
                    "; RealSpawnTrainingHelper(neutralVirtualSpawns) + ArenaTrainingShaper(combatShaping)");
                ok &= Build("Win_S3C_Berserker", BuildTarget.StandaloneWindows64, path);
            } finally { PlayerSettings.fullScreenMode = oldFs; AssetDatabase.SaveAssets(); }
        } catch (Exception e) { ok = false; Log("!! crashed: " + e); Debug.LogException(e); }
        finally {
            Log(ok ? "DEPLOY S3C OK" : "DEPLOY S3C FAILED");
            WriteReport("OurTeamDeployS3C_report.txt", R.ToString());
            if (Application.isBatchMode) EditorApplication.Exit(ok ? 0 : 1);
        }
    }

    // Copy of the other team's prefab with BehaviorType forced to InferenceOnly (original in DatabaseOfRobots untouched).
    static bool MakePanzeresBoss() {
        if (AssetDatabase.LoadAssetAtPath<GameObject>(PanzeresPath) == null) { Log("!! missing " + PanzeresPath); return false; }
        AssetDatabase.DeleteAsset(BossPanzPath);
        if (!AssetDatabase.CopyAsset(PanzeresPath, BossPanzPath)) { Log("!! copy failed " + BossPanzPath); return false; }
        var root = PrefabUtility.LoadPrefabContents(BossPanzPath);
        try {
            var bp = root.GetComponent<BehaviorParameters>();
            bp.BehaviorType = BehaviorType.InferenceOnly;
            bp.DeterministicInference = false;
            PrefabUtility.SaveAsPrefabAsset(root, BossPanzPath);
        } finally { PrefabUtility.UnloadPrefabContents(root); }
        return true;
    }

    // Boss copies must carry the current (930) TriShield geometry: compare every collider's local pose/size.
    static bool SameGeometry(GameObject a, GameObject b) {
        if (a == null || b == null) return false;
        var ca = a.GetComponentsInChildren<Collider>(true);
        var cb = b.GetComponentsInChildren<Collider>(true);
        bool same = ca.Length == cb.Length;
        for (int i = 0; same && i < ca.Length; i++) {
            Transform ta = ca[i].transform, tb = cb[i].transform;
            same &= ta.name == tb.name && (a.transform.InverseTransformPoint(ta.position) - b.transform.InverseTransformPoint(tb.position)).sqrMagnitude < 1e-10f
                && Quaternion.Angle(ta.rotation, tb.rotation) < 0.01f && (ta.lossyScale - tb.lossyScale).sqrMagnitude < 1e-10f;
        }
        Log($"geometry {b.name} vs {a.name}: {(same ? "identical (930)" : "!! DIFFERENT")} ({cb.Length} colliders)");
        return same;
    }
}

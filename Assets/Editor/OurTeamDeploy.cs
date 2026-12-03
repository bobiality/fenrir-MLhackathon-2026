// OurTeamDeploy — validation + Team1 copy + Standalone training builds. Does NOT touch robot geometry/camera/ButtMarker.
// Batch: Unity -batchmode -quit -projectPath <p> -executeMethod OurTeamBuilder.BatchDeploy -logFile <f>
// Original Assets/Scenes/TrainingScene.unity is never saved; per-variant copies go to Assets/OurTeam/BuildScenes/.

using System;
using System.IO;
using System.Linq;
using AIJam.Validation;
using Unity.MLAgents.Policies;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;

public static partial class OurTeamBuilder {
    const string TriPath = "Assets/OurTeam/Bot_v1_TriShield.prefab";
    const string Tri1Path = "Assets/OurTeam/Bot_v1_TriShield_Team1.prefab";
    const string TrainScene = "Assets/Scenes/TrainingScene.unity";
    const string SceneDir = "Assets/OurTeam/BuildScenes";
    const string Dist = @"D:\GameMindCore\Dist";

    struct Rf { public float hit, dmg, timeout, facing, move, arm, combo; public float? enemyDist, arenaPos; }
    static readonly Rf Attack = new Rf { hit = 0.9f, dmg = 0.15f, timeout = 0.6f, facing = 0.8f, move = 0.7f, arm = 0.6f, combo = 0.7f };
    static readonly Rf AntiClinch = new Rf { hit = 1.0f, dmg = 0.25f, timeout = 0.60f, facing = 0.30f, move = 0.0f, arm = 0.0f, combo = 1.0f, enemyDist = 0.15f, arenaPos = 0.25f };

    /// Stage 2: Linux_S2_AntiClinch (TriShield vs TriShield_Team1, self-play) + Linux_S2_NemesisPPO (TriShield vs InferenceOnly gm2_20M boss).
    public static void BatchDeployS2() {
        R.Clear();
        bool ok = true;
        try {
            var rules = LoadRules();
            ok &= ValidateOne(TriPath, rules);
            ok &= ValidateOne(Tri1Path, rules);
            var tri = AssetDatabase.LoadAssetAtPath<GameObject>(TriPath);
            var tri1 = AssetDatabase.LoadAssetAtPath<GameObject>(Tri1Path);
            var boss = AssetDatabase.LoadAssetAtPath<GameObject>(BossPath);
            if (!ok || boss == null) { Log("!! validation failed or boss missing -> no builds"); ok = false; return; }
            var bbp = boss.GetComponent<BehaviorParameters>();
            Log($"boss {BossPath}: BehaviorType {bbp.BehaviorType}, model {(bbp.Model ? bbp.Model.name : "NONE")}, TeamId {bbp.TeamId}");
            var oldFs = PlayerSettings.fullScreenMode;
            PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
            try {
                ok &= Build("Linux_S2_AntiClinch", BuildTarget.StandaloneLinux64, MakeScene("Linux_S2_AntiClinch", tri, tri1, AntiClinch));
                ok &= Build("Linux_S2_NemesisPPO", BuildTarget.StandaloneLinux64, MakeScene("Linux_S2_NemesisPPO", tri, boss, AntiClinch));
            } finally { PlayerSettings.fullScreenMode = oldFs; AssetDatabase.SaveAssets(); }
        } catch (Exception e) { ok = false; Log("!! crashed: " + e); Debug.LogException(e); }
        finally {
            Log(ok ? "DEPLOY S2 OK" : "DEPLOY S2 FAILED");
            WriteReport("OurTeamDeployS2_report.txt", R.ToString());
            if (Application.isBatchMode) EditorApplication.Exit(ok ? 0 : 1);
        }
    }

    static readonly Rf Tactical = new Rf { hit = 0.65f, dmg = 0.35f, timeout = 1.0f, facing = 0.85f, move = 0.6f, arm = 0.6f, combo = 0.7f };

    public static void BatchDeploy() {
        R.Clear();
        bool ok = true;
        try {
            var rules = LoadRules();
            ok &= ValidateOne(TriPath, rules);
            MakeTeam1();
            ok &= ValidateOne(Tri1Path, rules);
            if (!ok) { Log("!! validation failed -> no builds"); return; }

            var tri = AssetDatabase.LoadAssetAtPath<GameObject>(TriPath);
            var tri1 = AssetDatabase.LoadAssetAtPath<GameObject>(Tri1Path);
            var only = Environment.GetEnvironmentVariable("GM_ONLY"); // optional filter
            var jobs = new (string name, BuildTarget t, Rf rf, GameObject b)[] {
                ("Win_Attack", BuildTarget.StandaloneWindows64, Attack, tri1),
                ("Linux_Attack", BuildTarget.StandaloneLinux64, Attack, tri1),
                ("Linux_Tactical", BuildTarget.StandaloneLinux64, Tactical, tri1),
                ("Win_Attack_PPO", BuildTarget.StandaloneWindows64, Attack, tri), // both Team 0: pure PPO (no self_play)
            };
            var oldFs = PlayerSettings.fullScreenMode;
            PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
            try {
                foreach (var j in jobs) {
                    if (!string.IsNullOrEmpty(only) && !only.Split(',').Contains(j.name)) continue;
                    var scene = MakeScene(j.name, tri, j.b, j.rf);
                    ok &= Build(j.name, j.t, scene);
                }
            } finally { PlayerSettings.fullScreenMode = oldFs; AssetDatabase.SaveAssets(); }
        } catch (Exception e) { ok = false; Log("!! crashed: " + e); Debug.LogException(e); }
        finally {
            Log(ok ? "DEPLOY OK" : "DEPLOY FAILED");
            WriteReport("OurTeamDeploy_report.txt", R.ToString());
            if (Application.isBatchMode) EditorApplication.Exit(ok ? 0 : 1);
        }
    }

    static bool ValidateOne(string path, ValidationRules rules) {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        if (prefab == null) { Log("!! missing " + path); return false; }
        var f = Turnaj.TeamValidation.RobotCheck(prefab, rules);
        int e = f.Count(x => x.Severity == Severity.Error), w = f.Count(x => x.Severity == Severity.Warning);
        int unexpected = f.Count(x => x.Severity != Severity.Info && !IsMissingModel(x));
        Log(Findings.Report($"{prefab.name} RobotCheck", f));
        var bp = prefab.GetComponent<BehaviorParameters>();
        Log($"  => {prefab.name}: {e} errors, {w} warnings, unexpected {unexpected}; TeamId={bp?.TeamId} name={bp?.BehaviorName}");
        return unexpected == 0;
    }

    static void MakeTeam1() {
        if (AssetDatabase.LoadAssetAtPath<GameObject>(Tri1Path) != null) AssetDatabase.DeleteAsset(Tri1Path);
        if (!AssetDatabase.CopyAsset(TriPath, Tri1Path)) throw new Exception("CopyAsset failed");
        var root = PrefabUtility.LoadPrefabContents(Tri1Path);
        try {
            root.GetComponent<BehaviorParameters>().TeamId = 1;
            PrefabUtility.SaveAsPrefabAsset(root, Tri1Path);
        } finally { PrefabUtility.UnloadPrefabContents(root); }
        AssetDatabase.SaveAssets();
        Log("created " + Tri1Path + " (copy of TriShield, TeamId=1)");
    }

    static string MakeScene(string name, GameObject a, GameObject b, Rf rf) {
        Directory.CreateDirectory(SceneDir);
        var sc = EditorSceneManager.OpenScene(TrainScene, OpenSceneMode.Single);
        var roots = sc.GetRootGameObjects();
        var mgr = roots.SelectMany(g => g.GetComponentsInChildren<AIJamManager>(true)).Single();
        var so = new SerializedObject(mgr);
        so.FindProperty("robotPrefabA").objectReferenceValue = a.GetComponent<RobotAgent>();
        so.FindProperty("robotPrefabB").objectReferenceValue = b.GetComponent<RobotAgent>();
        so.FindProperty("numOfArenas").intValue = 5;
        so.ApplyModifiedPropertiesWithoutUndo();
        var re = roots.SelectMany(g => g.GetComponentsInChildren<RewardEditor>(true)).Single();
        re.hitRF = rf.hit; re.damageTakenRF = rf.dmg; re.timeoutRF = rf.timeout; re.facingRF = rf.facing;
        re.movementRF = rf.move; re.armAngleRF = rf.arm; re.collisionCombinationRF = rf.combo;
        if (rf.enemyDist.HasValue) re.enemyDistanceRF = rf.enemyDist.Value;
        if (rf.arenaPos.HasValue) re.arenaPositionRF = rf.arenaPos.Value;
        EditorUtility.SetDirty(re);
        var cam = roots.FirstOrDefault(g => g.name == "Main Camera");
        if (cam != null) cam.SetActive(false);
        var path = $"{SceneDir}/Training_{name}.unity";
        if (!EditorSceneManager.SaveScene(sc, path, true)) throw new Exception("SaveScene failed " + path);
        Log($"[{name}] scene {path}: A={a.name} B={b.name}(team {b.GetComponent<BehaviorParameters>().TeamId}) arenas=5 " +
            $"hit={re.hitRF} dmg={re.damageTakenRF} timeout={re.timeoutRF} facing={re.facingRF} move={re.movementRF} arm={re.armAngleRF} combo={re.collisionCombinationRF} " +
            $"enemyDist={re.enemyDistanceRF} arenaPos={re.arenaPositionRF} mainCamDisabled={cam != null}");
        return path;
    }

    static bool Build(string name, BuildTarget t, string scene) {
        var exe = t == BuildTarget.StandaloneWindows64 ? "GameMind.exe" : "GameMind.x86_64";
        var dir = Path.Combine(Dist, name);
        if (Directory.Exists(dir)) Directory.Delete(dir, true);
        var opt = new BuildPlayerOptions {
            scenes = new[] { scene }, target = t, targetGroup = BuildTargetGroup.Standalone,
            subtarget = (int)StandaloneBuildSubtarget.Player, locationPathName = Path.Combine(dir, exe), options = BuildOptions.None,
        };
        var rep = BuildPipeline.BuildPlayer(opt);
        var s = rep.summary;
        Log($"[{name}] build {s.result} {s.totalSize / 1048576} MB in {s.totalTime.TotalSeconds:F0}s errors={s.totalErrors} -> {opt.locationPathName}");
        return s.result == BuildResult.Succeeded;
    }
}

// Stage 3b training builds on our home arena (training-only helpers on scene objects; robot prefabs untouched).
//   Unity -batchmode -quit -projectPath <p> -executeMethod OurTeamBuilder.BatchDeployS3H -logFile <f>   (env GM_S3H_WIN=1 -> also a Windows smoke build)
using System;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

public static partial class OurTeamBuilder {
    const string HomeArenaPath = "Assets/OurTeam/OurHomeArena.prefab";

    public static void BatchDeployS3H() {
        R.Clear();
        bool ok = true;
        try {
            var rules = LoadRules();
            ok &= ValidateOne(TriPath, rules);
            ok &= ValidateOne(Tri1Path, rules);
            var tri = AssetDatabase.LoadAssetAtPath<GameObject>(TriPath);
            var tri1 = AssetDatabase.LoadAssetAtPath<GameObject>(Tri1Path);
            var home = AssetDatabase.LoadAssetAtPath<GameObject>(HomeArenaPath);
            if (!ok || home == null) { Log("!! validation failed or home arena missing -> no builds"); ok = false; return; }
            var oldFs = PlayerSettings.fullScreenMode;
            PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
            try {
                var linux = HomeScene(MakeScene("Linux_S3H_AntiClinch", tri, tri1, AntiClinch), home);
                ok &= Build("Linux_S3H_AntiClinch", BuildTarget.StandaloneLinux64, linux);
                if (Environment.GetEnvironmentVariable("GM_S3H_WIN") == "1")
                    ok &= Build("Win_S3H_AntiClinch", BuildTarget.StandaloneWindows64, linux);
            } finally { PlayerSettings.fullScreenMode = oldFs; AssetDatabase.SaveAssets(); }
        } catch (Exception e) { ok = false; Log("!! crashed: " + e); Debug.LogException(e); }
        finally {
            Log(ok ? "DEPLOY S3H OK" : "DEPLOY S3H FAILED");
            WriteReport("OurTeamDeployS3H_report.txt", R.ToString());
            if (Application.isBatchMode) EditorApplication.Exit(ok ? 0 : 1);
        }
    }

    static string HomeScene(string path, GameObject home) {
        var sc = EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
        var mixer = new GameObject("HomeArenaMixer (training only)").AddComponent<HomeArenaMixer>();
        mixer.arenaPrefab = home;
        mixer.environmentNames = new[] { "Environment 2A", "Environment 2B" };
        new GameObject("RealSpawnTrainingHelper (training only)").AddComponent<RealSpawnTrainingHelper>();
        new GameObject("ArenaTrainingShaper (training only)").AddComponent<ArenaTrainingShaper>();
        var envs = sc.GetRootGameObjects().Where(g => g.CompareTag("Environment")).Select(g => g.name).OrderBy(n => n).ToArray();
        if (!EditorSceneManager.SaveScene(sc, path)) throw new Exception("SaveScene failed " + path);
        Log($"[S3H] {path}: home arena in {string.Join(",", mixer.environmentNames)} of [{string.Join(",", envs)}] + RealSpawnTrainingHelper + ArenaTrainingShaper");
        return path;
    }
}

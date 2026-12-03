// OurTeamFenrirSplit — separates the tournament robot (Fenrir skin) from the light training prefabs.
//   Unity -batchmode -quit -projectPath <p> -executeMethod OurTeamFenrirSplit.BatchSplit -logFile <f>
// 1. Assets/OurTeam/Fenrir_Robot.prefab = copy of the current (skinned, basic look hidden) Bot_v1_TriShield + model
//    (only if it does not exist yet) and Assets/OurTeam/Fenrir_Team.asset (Fenrir_Robot + OurHomeArena).
// 2. Bot_v1_TriShield(_Team1).prefab restored byte-for-byte from the FenrirSkin attach backup taken just before the
//    first attach (Logs/FenrirSkinBackup/*_20261128_205707.prefab) -> no skin, basic look visible, 930 geometry as is.
// 3. RobotCheck of all three: Fenrir 0 errors + only the expected FenrirSkinDriver review warning; training prefabs
//    0 warnings and no error except the missing model.
using System;
using System.IO;
using System.Linq;
using System.Text;
using AIJam.Validation;
using Unity.InferenceEngine;
using Unity.MLAgents.Policies;
using UnityEditor;
using UnityEngine;

public static class OurTeamFenrirSplit {
    public const string FenrirRobotPath = "Assets/OurTeam/Fenrir_Robot.prefab";
    public const string FenrirTeamPath = "Assets/OurTeam/Fenrir_Team.asset";
    const string ModelPath = "Assets/_EvalTemp/Models/s3c_1.0M.onnx";   // TEMPORARY model, replace before submission
    const string TriPath = "Assets/OurTeam/Bot_v1_TriShield.prefab";
    const string Tri1Path = "Assets/OurTeam/Bot_v1_TriShield_Team1.prefab";
    const string HomePath = "Assets/OurTeam/OurHomeArena.prefab";
    const string RulesPath = "Assets/Validation/ValidationRules.asset";
    const string BackupDir = "Logs/FenrirSkinBackup";
    const string PreSkinStamp = "_20261128_205707";

    static readonly StringBuilder R = new StringBuilder();
    static void Log(string s) { R.AppendLine(s); Debug.Log("[FenrirSplit] " + s); }

    public static void BatchSplit() {
        R.Clear();
        bool ok = true;
        try {
            var rules = AssetDatabase.LoadAssetAtPath<ValidationRules>(RulesPath);
            var model = AssetDatabase.LoadAssetAtPath<ModelAsset>(ModelPath);
            if (rules == null || model == null) throw new Exception("rules or model missing");

            // 1. tournament prefab
            if (AssetDatabase.LoadAssetAtPath<GameObject>(FenrirRobotPath) == null) {
                var src = AssetDatabase.LoadAssetAtPath<GameObject>(TriPath);
                if (src.transform.Find("FenrirSkin") == null) throw new Exception(TriPath + " has no FenrirSkin to copy");
                if (!AssetDatabase.CopyAsset(TriPath, FenrirRobotPath)) throw new Exception("CopyAsset failed");
                Log("created " + FenrirRobotPath + " from skinned " + TriPath);
            }
            var root = PrefabUtility.LoadPrefabContents(FenrirRobotPath);
            try {
                var bp = root.GetComponent<BehaviorParameters>();
                bp.Model = model;
                bp.DeterministicInference = false;
                bp.TeamId = 0;
                int cv = LayerMask.NameToLayer("ConstructionView");
                int shown = root.GetComponentsInChildren<MeshRenderer>(true).Count(r => r.gameObject.layer == cv && r.enabled);
                Log($"Fenrir_Robot: model {model.name}, det false, BehaviorName {bp.BehaviorName}, type {bp.BehaviorType}, " +
                    $"skin {(root.transform.Find("FenrirSkin") != null)}, visible ConstructionView renderers {shown}");
                PrefabUtility.SaveAsPrefabAsset(root, FenrirRobotPath);
            } finally { PrefabUtility.UnloadPrefabContents(root); }

            var team = AssetDatabase.LoadAssetAtPath<Turnaj.soTeam>(FenrirTeamPath);
            if (team == null) { team = ScriptableObject.CreateInstance<Turnaj.soTeam>(); AssetDatabase.CreateAsset(team, FenrirTeamPath); }
            team.TeamName = "Fenrir";
            team.RobotPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(FenrirRobotPath);
            team.ArenaPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(HomePath);
            EditorUtility.SetDirty(team);
            Log($"team {FenrirTeamPath}: {team.TeamName} robot {team.RobotPrefab?.name} arena {team.ArenaPrefab?.name}");

            // 2. training prefabs back to the pre-skin state
            foreach (var p in new[] { TriPath, Tri1Path }) {
                var pre = Path.Combine(BackupDir, Path.GetFileNameWithoutExtension(p) + PreSkinStamp + ".prefab");
                var cur = AssetDatabase.LoadAssetAtPath<GameObject>(p);
                if (cur != null && cur.transform.Find("FenrirSkin") == null) { Log($"{p}: no skin, left as is"); continue; }
                if (!File.Exists(pre)) throw new Exception("pre-skin backup missing " + pre);
                File.Copy(p, Path.Combine(BackupDir, Path.GetFileNameWithoutExtension(p) + $"_skinned_{DateTime.Now:yyyyMMdd_HHmmss}.prefab"), true);
                File.Copy(pre, p, true);
                AssetDatabase.ImportAsset(p, ImportAssetOptions.ForceUpdate);
                Log($"{p}: restored from {pre}");
            }
            AssetDatabase.SaveAssets();

            // 3. validation
            ok &= Check(FenrirRobotPath, rules, true);
            ok &= Check(TriPath, rules, false);
            ok &= Check(Tri1Path, rules, false);
        } catch (Exception e) { ok = false; Log("!! crashed: " + e); Debug.LogException(e); }
        finally {
            Log(ok ? "FENRIR SPLIT OK" : "FENRIR SPLIT FAILED");
            Directory.CreateDirectory("Logs");
            File.WriteAllText("Logs/OurTeamFenrirSplit_report.txt", R.ToString());
            if (Application.isBatchMode) EditorApplication.Exit(ok ? 0 : 1);
        }
    }

    static bool Check(string path, ValidationRules rules, bool tournament) {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        var f = Turnaj.TeamValidation.RobotCheck(prefab, rules);
        Log(Findings.Report($"{prefab.name} RobotCheck", f));
        int e = f.Count(x => x.Severity == Severity.Error);
        int w = f.Count(x => x.Severity == Severity.Warning);
        int review = f.Count(x => x.Severity == Severity.Warning && x.ToString().Contains("FenrirSkinDriver"));
        int missingModel = f.Count(x => x.Severity == Severity.Error && x.ToString().ToLowerInvariant().Contains("model"));
        bool skin = prefab.transform.Find("FenrirSkin") != null;
        bool good = tournament ? e == 0 && w == 1 && review == 1 && skin : w == 0 && e == missingModel && !skin;
        Log($"  => {prefab.name}: {e} errors ({missingModel} model), {w} warnings ({review} FenrirSkinDriver), skin {skin} -> {(good ? "OK" : "!! UNEXPECTED")}");
        return good;
    }
}

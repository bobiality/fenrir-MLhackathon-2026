// Submission model lock (2026-11-29): copy a candidate .onnx out of _EvalTemp into Assets/OurTeam, assign it to Fenrir_Robot,
// check the brain/decision/camera settings match the training prefab (Bot_v1_TriShield), then RobotCheck + FullCheck(Fenrir_Team).
//   Unity -batchmode -quit -projectPath <p> -executeMethod OurTeamBuilder.BatchLockModel -logFile <f>
//         -lockSrc <file name without .onnx in Assets/_EvalTemp/Models or an absolute .onnx path> -lockName Fenrir_Model_v0
// Never touches organizer code. Report: Logs/OurTeamLockModel_<lockName>_report.txt
using System;
using System.IO;
using System.Linq;
using Unity.InferenceEngine;
using Unity.MLAgents;
using Unity.MLAgents.Policies;
using Unity.MLAgents.Sensors;
using UnityEditor;
using UnityEngine;
using AIJam.Validation;

public static partial class OurTeamBuilder {
    static string LockArg(string key, string def) {
        var a = Environment.GetCommandLineArgs();
        int i = Array.IndexOf(a, key);
        return i >= 0 && i + 1 < a.Length ? a[i + 1] : def;
    }

    static string Md5(string path) {
        using var md5 = System.Security.Cryptography.MD5.Create();
        using var s = File.OpenRead(path);
        return BitConverter.ToString(md5.ComputeHash(s)).Replace("-", "").ToLowerInvariant();
    }

    public static void BatchLockModel() => LockModel(LockArg("-lockSrc", null), LockArg("-lockName", "Fenrir_Model_v0"));

    [MenuItem("Fenrir/Lock submission model: s3h3_38M -> Fenrir_Model_v0")]
    static void LockV0Menu() {
        LockModel("s3h3_38M", "Fenrir_Model_v0");
        EditorUtility.DisplayDialog("Fenrir lock model", R.ToString().Length > 3000 ? R.ToString().Substring(R.Length - 3000) : R.ToString(), "OK");
    }

    static void LockModel(string src, string name) {
        R.Clear();
        bool ok = true;
        try {
            if (string.IsNullOrEmpty(src)) { Log("!! -lockSrc required"); ok = false; return; }
            string srcFile = Path.IsPathRooted(src) ? src : Path.Combine(Directory.GetCurrentDirectory(), $"{EvalModels}/{src}.onnx");
            if (!File.Exists(srcFile)) { Log("!! missing " + srcFile); ok = false; return; }
            string dstAsset = $"Assets/OurTeam/{name}.onnx";
            File.Copy(srcFile, Path.Combine(Directory.GetCurrentDirectory(), dstAsset), true);
            AssetDatabase.ImportAsset(dstAsset, ImportAssetOptions.ForceSynchronousImport);
            var model = AssetDatabase.LoadAssetAtPath<ModelAsset>(dstAsset);
            Log($"model {dstAsset} <- {srcFile}: md5 src {Md5(srcFile)} dst {Md5(dstAsset)}, loaded {model != null}");
            if (model == null) { ok = false; return; }

            string path = OurTeamFenrirSplit.FenrirRobotPath;
            var root = PrefabUtility.LoadPrefabContents(path);
            try {
                var bp = root.GetComponent<BehaviorParameters>();
                string old = bp.Model ? bp.Model.name : "NONE";
                bp.Model = model;
                bp.BehaviorType = BehaviorType.Default;
                bp.DeterministicInference = false;          // Stochastic unless the organizers explicitly allow det
                Log($"Fenrir: model {old} -> {model.name}, BehaviorType {bp.BehaviorType}, det {bp.DeterministicInference}");
                PrefabUtility.SaveAsPrefabAsset(root, path, out bool saved);
                if (!saved) { Log("!! save failed"); ok = false; return; }
            } finally { PrefabUtility.UnloadPrefabContents(root); }

            var fen = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            var tri = AssetDatabase.LoadAssetAtPath<GameObject>(TriPath);
            var fb = fen.GetComponent<BehaviorParameters>(); var tb = tri.GetComponent<BehaviorParameters>();
            var fd = fen.GetComponent<DecisionRequester>(); var td = tri.GetComponent<DecisionRequester>();
            string Brain(BehaviorParameters b, DecisionRequester d, GameObject g) =>
                $"name {b.BehaviorName}, obs {b.BrainParameters.VectorObservationSize}, stack {b.BrainParameters.NumStackedVectorObservations}, " +
                $"actions {b.BrainParameters.ActionSpec.NumContinuousActions}c/{string.Join(",", b.BrainParameters.ActionSpec.BranchSizes ?? new int[0])}d, " +
                $"device {b.InferenceDevice}, decisionPeriod {(d ? d.DecisionPeriod : -1)}, takeActionsBetween {(d ? d.TakeActionsBetweenDecisions : false)}, " +
                $"cams [{string.Join(";", g.GetComponentsInChildren<CameraSensorComponent>(true).Select(c => $"{c.SensorName} {c.Width}x{c.Height} gray {c.Grayscale} stacks {c.ObservationStacks}"))}], " +
                $"rays [{string.Join(";", g.GetComponentsInChildren<RayPerceptionSensorComponent3D>(true).Select(r => $"{r.SensorName} stacks {r.ObservationStacks}"))}]";
            string bf = Brain(fb, fd, fen), bt = Brain(tb, td, tri);
            Log("Fenrir     : " + bf);
            Log("TriShield  : " + bt);
            bool brainSame = bf == bt;
            Log(brainSame ? "brain/sensors identical to training prefab" : "!! brain/sensors DIFFER from training prefab");
            ok &= brainSame && fb.BehaviorName == "RobotAgent" && fb.BrainParameters.VectorObservationSize == 10;
            ok &= SameGeometry(tri, fen);

            var bad = fen.GetComponentsInChildren<Component>(true).Where(c => c != null && (c.GetType().Name == "DemoDriver" || c.GetType().Name.Contains("DemonstrationRecorder"))).ToArray();
            Log($"DemoDriver/DemonstrationRecorder on Fenrir: {bad.Length}");
            ok &= bad.Length == 0;

            var rules = LoadRules();
            var f = Turnaj.TeamValidation.RobotCheck(fen, rules);
            int e = f.Count(x => x.Severity == Severity.Error), w = f.Count(x => x.Severity == Severity.Warning);
            Log(Findings.Report("Fenrir_Robot RobotCheck", f));
            Log($"  => Fenrir_Robot: {e} errors, {w} warnings");
            ok &= e == 0 && w <= 1;                     // the only allowed warning: FenrirSkinDriver human review

            var team = AssetDatabase.LoadAssetAtPath<Turnaj.soTeam>(OurTeamFenrirSplit.FenrirTeamPath);
            Log($"team {OurTeamFenrirSplit.FenrirTeamPath}: robot {(team && team.RobotPrefab ? AssetDatabase.GetAssetPath(team.RobotPrefab) : "NONE")}, arena {(team && team.ArenaPrefab ? AssetDatabase.GetAssetPath(team.ArenaPrefab) : "NONE")}");
            var ff = Turnaj.TeamValidation.FullCheck(team, rules);
            int fe = ff.Count(x => x.Severity == Severity.Error), fw = ff.Count(x => x.Severity == Severity.Warning);
            Log(Findings.Report("Fenrir_Team FullCheck", ff));
            Log($"  => Fenrir_Team: {fe} errors, {fw} warnings");
            ok &= fe == 0 && team.RobotPrefab == fen;
            AssetDatabase.SaveAssets();
        } catch (Exception ex) { ok = false; Log("!! crashed: " + ex); Debug.LogException(ex); }
        finally {
            Log(ok ? "LOCK MODEL OK" : "LOCK MODEL FAILED");
            WriteReport($"OurTeamLockModel_{name}_report.txt", R.ToString());
            if (Application.isBatchMode) EditorApplication.Exit(ok ? 0 : 1);
        }
    }
}

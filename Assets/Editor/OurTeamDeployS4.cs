// Stage 4 (2026-11-29): short low-LR fine-tune of the morning champion against a frozen pool, pure PPO gauntlet (as S3F gauntlet).
// Training-only build; trainee = skinless Bot_v1_TriShield (never Fenrir_Robot). Same sliders / shaper / referee as S3F/S3H.
//   Unity -batchmode -quit -projectPath <p> -executeMethod OurTeamBuilder.BatchDeployS4 -logFile <f>
//         -s4name Linux_S4_A -s4top1 <model> -s4top2 <model> [-s4slots "1=N:<m>;2A=H:<m>;2B=H:<m>;3A=N:<m>;3B=N:panz"]
// <model> = file name (without .onnx) in Assets/_EvalTemp/Models, or "panz" (Panzeres boss). In -s4slots, "top1"/"top2" are aliases.
// Default slots: 1=N:top1; 2A=H:top2; 2B=H:gm2_20M; 3A=N:top2; 3B=N:panz   (N = built-in neutral arena, H = OurHomeArena)
using System;
using System.Collections.Generic;
using System.Linq;
using Unity.InferenceEngine;
using Unity.MLAgents.Policies;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

public static partial class OurTeamBuilder {
    const string S4BossDir = FinDir + "/S4";

    static string S4Arg(string key, string def) {
        var a = Environment.GetCommandLineArgs();
        int i = Array.IndexOf(a, key);
        return i >= 0 && i + 1 < a.Length ? a[i + 1] : def;
    }

    // Training copy of OurHomeArena without the decorative FenrirArenaSkin (TournamentView layer, no colliders, but 126 renderers +
    // 10 particle systems + FenrirArenaDriver cost CPU under Mesa/xvfb). Physics/trigger set must stay identical to the original.
    const string S4HomePath = S4BossDir + "/OurHomeArena_Train_NoSkin.prefab";
    static GameObject MakeSkinlessHome(ref bool ok) {
        var src = AssetDatabase.LoadAssetAtPath<GameObject>(HomeArenaPath);
        if (src == null || src.GetComponent<ArenaTacticalSystem>() == null) { Log("!! home arena / ArenaTacticalSystem missing"); ok = false; return null; }
        AssetDatabase.DeleteAsset(S4HomePath);
        if (!AssetDatabase.CopyAsset(HomeArenaPath, S4HomePath)) { Log("!! copy failed " + S4HomePath); ok = false; return null; }
        var root = PrefabUtility.LoadPrefabContents(S4HomePath);
        int removed = 0;
        try {
            foreach (var t in root.GetComponentsInChildren<Transform>(true).Where(t => t != root.transform && t.name.StartsWith("Fenrir")).ToArray()) {
                if (t == null) continue;
                if (t.GetComponentsInChildren<Collider>(true).Length > 0) { Log($"!! {t.name} has colliders, not removed"); ok = false; continue; }
                UnityEngine.Object.DestroyImmediate(t.gameObject);
                removed++;
            }
            PrefabUtility.SaveAsPrefabAsset(root, S4HomePath);
        } finally { PrefabUtility.UnloadPrefabContents(root); }
        var home = AssetDatabase.LoadAssetAtPath<GameObject>(S4HomePath);
        var ca = src.GetComponentsInChildren<Collider>(true);
        var cb = home.GetComponentsInChildren<Collider>(true);
        bool same = ca.Length == cb.Length;
        for (int i = 0; same && i < ca.Length; i++)
            same &= ca[i].name == cb[i].name && ca[i].GetType() == cb[i].GetType() && ca[i].isTrigger == cb[i].isTrigger && ca[i].enabled == cb[i].enabled
                && ca[i].gameObject.tag == cb[i].gameObject.tag && ca[i].gameObject.layer == cb[i].gameObject.layer
                && (src.transform.InverseTransformPoint(ca[i].transform.position) - home.transform.InverseTransformPoint(cb[i].transform.position)).sqrMagnitude < 1e-10f
                && Quaternion.Angle(ca[i].transform.rotation, cb[i].transform.rotation) < 0.01f && (ca[i].transform.lossyScale - cb[i].transform.lossyScale).sqrMagnitude < 1e-10f;
        int rend = home.GetComponentsInChildren<Renderer>(true).Length, rendSrc = src.GetComponentsInChildren<Renderer>(true).Length;
        bool clean = !home.GetComponentsInChildren<Transform>(true).Any(t => t.name.StartsWith("Fenrir"));
        Log($"home (training) {S4HomePath}: removed {removed} Fenrir* object(s), renderers {rendSrc} -> {rend}, colliders {cb.Length} {(same ? "identical" : "!! DIFFERENT")}, skin-free {clean}, ATS {home.GetComponent<ArenaTacticalSystem>() != null}");
        ok &= same && clean && home.GetComponent<ArenaTacticalSystem>() != null;
        return home;
    }

    public static void BatchDeployS4() {
        R.Clear();
        bool ok = true;
        string name = S4Arg("-s4name", "Linux_S4_Gauntlet");
        try {
            string top1 = S4Arg("-s4top1", null), top2 = S4Arg("-s4top2", null);
            if (string.IsNullOrEmpty(top1) || string.IsNullOrEmpty(top2)) { Log("!! -s4top1 and -s4top2 are required"); ok = false; return; }
            string slotSpec = S4Arg("-s4slots", "1=N:top1;2A=H:top2;2B=H:gm2_20M;3A=N:top2;3B=N:panz");
            Log($"S4 build {name}: top1={top1} top2={top2} slots={slotSpec}");

            var rules = LoadRules();
            ok &= ValidateOne(TriPath, rules);
            var tri = AssetDatabase.LoadAssetAtPath<GameObject>(TriPath);
            if (tri != null && tri.GetComponentsInChildren<Transform>(true).Any(t => t.name.StartsWith("Fenrir"))) { Log("!! trainee carries a Fenrir skin"); ok = false; }
            if (!AssetDatabase.IsValidFolder(S4BossDir)) AssetDatabase.CreateFolder(FinDir, "S4");
            var home = MakeSkinlessHome(ref ok);

            var bosses = new Dictionary<string, GameObject>();
            GameObject Boss(string key) {
                key = key == "top1" ? top1 : key == "top2" ? top2 : key;
                if (bosses.TryGetValue(key, out var g)) return g;
                if (key == "panz") {
                    ok &= MakePanzeresBoss();
                    g = AssetDatabase.LoadAssetAtPath<GameObject>(BossPanzPath);
                } else {
                    var model = AssetDatabase.LoadAssetAtPath<ModelAsset>($"{EvalModels}/{key}.onnx");
                    if (model == null) { Log($"!! model {EvalModels}/{key}.onnx not found"); ok = false; return null; }
                    var path = $"{S4BossDir}/Boss_S4_{key}_InferenceOnly.prefab";
                    ok &= CopyWithModel(path, model, true);
                    g = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                    ok &= SameGeometry(tri, g);
                }
                if (g == null) { Log($"!! boss {key} missing"); ok = false; return null; }
                if (g.GetComponentsInChildren<Transform>(true).Any(t => t.name.StartsWith("Fenrir"))) { Log($"!! boss {g.name} carries a Fenrir skin"); ok = false; }
                var bp = g.GetComponent<BehaviorParameters>();
                Log($"boss {g.name}: BehaviorType {bp.BehaviorType}, model {(bp.Model ? bp.Model.name : "NONE")}, TeamId {bp.TeamId}, det {bp.DeterministicInference}");
                ok &= bp.BehaviorType == BehaviorType.InferenceOnly && bp.Model != null;
                bosses[key] = g;
                return g;
            }

            var slots = new List<GauntletSpawner.Slot>();
            foreach (var part in slotSpec.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries)) {
                var kv = part.Split('=');
                var av = kv.Length == 2 ? kv[1].Split(':') : null;
                if (av == null || av.Length != 2 || (av[0] != "N" && av[0] != "H")) { Log("!! bad slot " + part); ok = false; continue; }
                var b = Boss(av[1].Trim());
                if (b == null) continue;
                slots.Add(new GauntletSpawner.Slot { environment = "Environment " + kv[0].Trim(), arena = av[0] == "H" ? home : null, opponent = b });
            }
            if (slots.Count != 5) { Log($"!! expected 5 slots, got {slots.Count}"); ok = false; }
            if (!ok) { Log("!! precheck failed -> no build"); return; }

            var oldFs = PlayerSettings.fullScreenMode;
            PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
            try {
                var path = MakeScene(name, tri, slots[0].opponent, BerserkerF);
                var sc = EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
                var mgr = sc.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<AIJamManager>(true)).Single();
                mgr.enabled = false;
                EditorUtility.SetDirty(mgr);
                var envs = sc.GetRootGameObjects().Where(g => g.CompareTag("Environment")).Select(g => g.name).ToArray();
                foreach (var s in slots)
                    if (!envs.Contains(s.environment)) { Log($"!! scene has no {s.environment} (have {string.Join(",", envs)})"); ok = false; }
                if (!ok) return;
                var sp = new GameObject("GauntletSpawner (training only)").AddComponent<GauntletSpawner>();
                sp.trainee = tri;
                sp.slots = slots.ToArray();
                var rs = new GameObject("RealSpawnTrainingHelper (training only)").AddComponent<RealSpawnTrainingHelper>();
                rs.neutralVirtualSpawns = true;
                var sh = new GameObject("ArenaTrainingShaper (training only)").AddComponent<ArenaTrainingShaper>();
                sh.combatShaping = true;
                sh.refereeSeparator = true;
                if (!EditorSceneManager.SaveScene(sc, path)) throw new Exception("SaveScene failed " + path);
                Log($"[S4 {name}] {path}: AIJamManager disabled; " +
                    string.Join(" | ", sp.slots.Select(s => $"{s.environment}: {(s.arena ? s.arena.name : "Neutral")} vs {s.opponent.name}")) +
                    $"; RSTH(neutralVirtualSpawns) + ATS(combatShaping, wall {sh.wallPerSec}/{sh.wallCap}, spin {sh.spinPerRadSec}, referee {sh.refereeSeparator}); arenaPos {BerserkerF.arenaPos}");
                ok &= Build(name, BuildTarget.StandaloneLinux64, path);
            } finally { PlayerSettings.fullScreenMode = oldFs; AssetDatabase.SaveAssets(); }
        } catch (Exception e) { ok = false; Log("!! crashed: " + e); Debug.LogException(e); }
        finally {
            Log(ok ? "DEPLOY S4 OK" : "DEPLOY S4 FAILED");
            WriteReport($"OurTeamDeployS4_{name}_report.txt", R.ToString());
            if (Application.isBatchMode) EditorApplication.Exit(ok ? 0 : 1);
        }
    }
}

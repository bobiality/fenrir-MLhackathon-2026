// Stage 3F night builds on the static 2-cube chicane OurHomeArena (training-only helpers on scene objects; the light
// skinless Bot_v1_TriShield(_Team1) prefabs are used, never Fenrir_Robot).
//   Unity -batchmode -quit -projectPath <p> -executeMethod OurTeamBuilder.BatchDeployS3F -logFile <f>
// Linux_S3F_BerserkerSP       : self-play TriShield vs TriShield_Team1, HomeArenaMixer (Environment 2A/2B = 2 of 5 home)
// Linux_S3F_BerserkerGauntlet : pure PPO vs InferenceOnly bosses gm2_20M / ppo2070 / Panzeres on home + neutral (as S3C)
// both: Berserker sliders (arenaPos 0.70: stay off the wall) + RealSpawnTrainingHelper(neutralVirtualSpawns)
//       + ArenaTrainingShaper(combatShaping incl. wall term, refereeSeparator = referee W x2 simulation)
using System;
using System.Linq;
using Unity.InferenceEngine;
using Unity.MLAgents.Policies;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

public static partial class OurTeamBuilder {
    static readonly Rf BerserkerF = new Rf { hit = 1.0f, dmg = 0.12f, timeout = 0.60f, facing = 0.80f, move = 0.45f, arm = 0.0f, combo = 0.85f, enemyDist = 0.55f, arenaPos = 0.70f };

    public static void BatchDeployS3F() {
        R.Clear();
        bool ok = true;
        try {
            var rules = LoadRules();
            ok &= ValidateOne(TriPath, rules);
            ok &= ValidateOne(Tri1Path, rules);
            var tri = AssetDatabase.LoadAssetAtPath<GameObject>(TriPath);
            var tri1 = AssetDatabase.LoadAssetAtPath<GameObject>(Tri1Path);
            var home = AssetDatabase.LoadAssetAtPath<GameObject>(HomeArenaPath);
            foreach (var p in new[] { tri, tri1 })
                if (p != null && p.GetComponentsInChildren<Transform>(true).Any(t => t.name == "FenrirSkin")) { Log($"!! {p.name} carries FenrirSkin"); ok = false; }
            ok &= CopyWithModel(BossPpoPath, AssetDatabase.LoadAssetAtPath<ModelAsset>($"{EvalModels}/ppo2070_26.5M.onnx"), true);
            ok &= MakePanzeresBoss();
            var bGm2 = AssetDatabase.LoadAssetAtPath<GameObject>(BossPath);
            var bPpo = AssetDatabase.LoadAssetAtPath<GameObject>(BossPpoPath);
            var bPz = AssetDatabase.LoadAssetAtPath<GameObject>(BossPanzPath);
            foreach (var b in new[] { bGm2, bPpo, bPz }) {
                if (b == null) { Log("!! boss missing"); ok = false; continue; }
                var bp = b.GetComponent<BehaviorParameters>();
                Log($"boss {b.name}: BehaviorType {bp.BehaviorType}, model {(bp.Model ? bp.Model.name : "NONE")}, TeamId {bp.TeamId}, det {bp.DeterministicInference}");
                ok &= bp.BehaviorType == BehaviorType.InferenceOnly && bp.Model != null;
            }
            ok &= SameGeometry(tri, tri1) && SameGeometry(tri, bGm2) && SameGeometry(tri, bPpo);
            var sys = home != null ? home.GetComponent<ArenaTacticalSystem>() : null;
            Log($"home arena: {(home ? home.name : "MISSING")}, cubes {(home ? string.Join(" ", home.transform.Cast<Transform>().Where(t => t.CompareTag("Trap") || t.CompareTag("Bonus")).Select(t => $"{t.name}({t.localPosition.x:F2},{t.localPosition.z:F2})")) : "")}");
            if (!ok || home == null || sys == null) { Log("!! precheck failed -> no build"); ok = false; return; }

            var oldFs = PlayerSettings.fullScreenMode;
            PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
            try {
                // ---- self-play
                {
                    var path = MakeScene("Linux_S3F_BerserkerSP", tri, tri1, BerserkerF);
                    var sc = EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
                    var mixer = new GameObject("HomeArenaMixer (training only)").AddComponent<HomeArenaMixer>();
                    mixer.arenaPrefab = home;
                    mixer.environmentNames = new[] { "Environment 2A", "Environment 2B" };
                    var rs = new GameObject("RealSpawnTrainingHelper (training only)").AddComponent<RealSpawnTrainingHelper>();
                    rs.neutralVirtualSpawns = true;
                    var sh = new GameObject("ArenaTrainingShaper (training only)").AddComponent<ArenaTrainingShaper>();
                    sh.combatShaping = true;
                    sh.refereeSeparator = true;
                    var envs = sc.GetRootGameObjects().Where(g => g.CompareTag("Environment")).Select(g => g.name).OrderBy(n => n).ToArray();
                    if (!EditorSceneManager.SaveScene(sc, path)) throw new Exception("SaveScene failed " + path);
                    Log($"[S3F SP] {path}: home in {string.Join(",", mixer.environmentNames)} of [{string.Join(",", envs)}]; " +
                        $"RSTH(neutralVirtualSpawns, clearance {rs.mineClearance}) + ATS(combat, trap {sh.trapPenalty}, stall {sh.stallPerSec}/{sh.stallCap}, clinch +{sh.clinchBreakReward}/{sh.clinchBreakCap}, wall {sh.wallPerSec}/{sh.wallCap} > {sh.wallDist} m, spin {sh.spinPerRadSec}/{sh.spinCap} > {sh.spinMaxYaw} rad/s, referee {sh.refereeSeparator} {sh.refMaxDist} m/{sh.refMaxSpeed} m/s/{sh.refAfter} s cd {sh.refCooldown}); arenaPos {BerserkerF.arenaPos}");
                    ok &= Build("Linux_S3F_BerserkerSP", BuildTarget.StandaloneLinux64, path);
                }
                // ---- gauntlet
                {
                    var path = MakeScene("Linux_S3F_BerserkerGauntlet", tri, bGm2, BerserkerF);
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
                    sh.refereeSeparator = true;
                    if (!EditorSceneManager.SaveScene(sc, path)) throw new Exception("SaveScene failed " + path);
                    Log($"[S3F Gauntlet] {path}: AIJamManager disabled; " +
                        string.Join(" | ", sp.slots.Select(s => $"{s.environment}: {(s.arena ? s.arena.name : "Neutral")} vs {s.opponent.name}")) +
                        $"; RSTH(neutralVirtualSpawns) + ATS(combatShaping, wall {sh.wallPerSec}, referee {sh.refereeSeparator}); arenaPos {BerserkerF.arenaPos}");
                    ok &= Build("Linux_S3F_BerserkerGauntlet", BuildTarget.StandaloneLinux64, path);
                }
            } finally { PlayerSettings.fullScreenMode = oldFs; AssetDatabase.SaveAssets(); }
        } catch (Exception e) { ok = false; Log("!! crashed: " + e); Debug.LogException(e); }
        finally {
            Log(ok ? "DEPLOY S3F OK" : "DEPLOY S3F FAILED");
            WriteReport("OurTeamDeployS3F_report.txt", R.ToString());
            if (Application.isBatchMode) EditorApplication.Exit(ok ? 0 : 1);
        }
    }
}

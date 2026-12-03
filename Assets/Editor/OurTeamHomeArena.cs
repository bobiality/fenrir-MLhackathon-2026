// Builds Assets/OurTeam/OurHomeArena.prefab = copy of NeutralArena + ArenaTacticalSystem (root) + 2 static trap cubes (diagonal wall pockets, Stage 3H) +
// 2 static bonus cubes (organizer ruling: every trap/bonus is a 0.2 x 0.2 x 0.2 cube; traps may move, never toward a robot), then runs
// ArenaCheck / CheckArena and reports the proximity-ray height of our robot.
//   Unity -batchmode -quit -projectPath <p> -executeMethod OurTeamHomeArena.Batch -logFile <f>   -> Logs/OurTeamHomeArena_report.txt
using System;
using System.IO;
using System.Linq;
using System.Text;
using AIJam.Validation;
using UnityEditor;
using UnityEngine;

public static class OurTeamHomeArena {
    const string Neutral = "Assets/Turnaj/Prefabs/NeutralArena.prefab";
    public const string HomePath = "Assets/OurTeam/OurHomeArena.prefab";
    const string RulesPath = "Assets/Validation/ValidationRules.asset";
    const string TriPath = "Assets/OurTeam/Bot_v1_TriShield.prefab";
    static readonly StringBuilder R = new StringBuilder();
    static void Log(string s) { R.AppendLine(s); Debug.Log("[OurTeamHomeArena] " + s); }

    const float Cube = 0.2f;   // official trap/bonus size 0.2 x 0.2 x 0.2
    struct Spec { public string name; public Vector3 pos; public bool buff; public string tag; }
    // Start positions (arena-local xz), centrally symmetric (x,z) <-> (-x,-z); y = floor + Cube/2.
    static readonly Spec[] Specs = {
        // Stage 3H: traps moved from the centre chicane (-0.18,-0.48)/(0.18,0.48) into the diagonal wall pockets (no self-trap on the opening charge)
        new Spec { name = "Trap_Gate_A", pos = new Vector3(-1.12f, 0f, 1.12f), tag = "Trap" },
        new Spec { name = "Trap_Gate_B", pos = new Vector3(1.12f, 0f, -1.12f), tag = "Trap" },
        new Spec { name = "Bonus_Left", pos = new Vector3(-1.10f, 0f, 0f), buff = true, tag = "Bonus" },
        new Spec { name = "Bonus_Right", pos = new Vector3(1.10f, 0f, 0f), buff = true, tag = "Bonus" },
    };

    [MenuItem("OurTeam/Arena/Build OurHomeArena")]
    public static void Batch() {
        R.Clear();
        bool ok = false;
        try { ok = Build() && Check(); }
        catch (Exception e) { Log("!! crashed: " + e); Debug.LogException(e); }
        finally {
            Log(ok ? "HOME ARENA OK" : "HOME ARENA FAILED");
            Directory.CreateDirectory("Logs");
            File.WriteAllText("Logs/OurTeamHomeArena_report.txt", R.ToString());
            if (Application.isBatchMode) EditorApplication.Exit(ok ? 0 : 1);
        }
    }

    // RobotCheck on the submission prefab + all finalists (read-only).
    public static void BatchRobots() {
        R.Clear();
        bool ok = true;
        try {
            var rules = AssetDatabase.LoadAssetAtPath<ValidationRules>(RulesPath);
            var paths = new[] { "Assets/OurTeam/Bot_v1_TriShield_Team1.prefab" }
                .Concat(AssetDatabase.FindAssets("t:Prefab", new[] { "Assets/_EvalTemp/Finalists" }).Select(AssetDatabase.GUIDToAssetPath));
            foreach (var p in paths) {
                var go = AssetDatabase.LoadAssetAtPath<GameObject>(p);
                if (go == null) continue;
                var f = Turnaj.TeamValidation.RobotCheck(go, rules);
                int e = f.Count(x => x.Severity == Severity.Error), w = f.Count(x => x.Severity == Severity.Warning);
                Log($"RobotCheck {p}: {e} errors, {w} warnings");
                foreach (var x in f.Where(x => x.Severity != Severity.Info)) Log($"  {x.Severity} {x.Rule}: {x.Message} [{x.Path}]");
                if (p.Contains("Finalists") && (e > 0 || w > 0)) ok = false;
            }
        } catch (Exception e) { ok = false; Log("!! crashed: " + e); }
        finally {
            Log(ok ? "ROBOTS OK" : "ROBOTS FAILED");
            File.WriteAllText("Logs/OurTeamRobots_report.txt", R.ToString());
            if (Application.isBatchMode) EditorApplication.Exit(ok ? 0 : 1);
        }
    }

    static bool Build() {
        var rules = AssetDatabase.LoadAssetAtPath<ValidationRules>(RulesPath);
        var pal = rules != null ? rules.Palette : null;
        if (pal == null || pal.TrapMaterial == null || pal.BuffMaterial == null) { Log("!! palette not found"); return false; }
        // overwrite the file in place so the .meta GUID (referenced by Fenrir_Team.asset) survives a rebuild
        if (AssetDatabase.LoadAssetAtPath<GameObject>(HomePath) != null) File.Copy(Neutral, HomePath, true);
        else if (!AssetDatabase.CopyAsset(Neutral, HomePath)) { Log("!! CopyAsset failed"); return false; }
        AssetDatabase.ImportAsset(HomePath, ImportAssetOptions.ForceSynchronousImport);

        var specTrap = SpectatorMat("SpectatorTrap", new Color(1f, 0.12f, 0.08f, 0.42f)) ?? pal.TrapMaterial;
        var specBuff = SpectatorMat("SpectatorBuff", new Color(0.15f, 1f, 0.25f, 0.42f)) ?? pal.BuffMaterial;
        var floorY = MeasureFloor(Specs.Select(s => s.pos).ToArray(), out bool clear);
        if (!clear) { Log("!! a trap/bonus cube overlaps a solid arena collider"); return false; }
        var root = PrefabUtility.LoadPrefabContents(HomePath);
        try {
            root.name = "OurHomeArena";
            var cubeMesh = Resources.GetBuiltinResource<Mesh>("Cube.fbx");
            int robotView = LayerMask.NameToLayer("RobotView");
            var made = new Transform[Specs.Length];
            for (int i = 0; i < Specs.Length; i++) {
                var s = Specs[i];
                var go = new GameObject(s.name);
                go.transform.SetParent(root.transform, false);
                go.transform.localPosition = new Vector3(s.pos.x, floorY[i] + 0.5f * Cube, s.pos.z);
                go.transform.localRotation = Quaternion.identity;
                go.transform.localScale = new Vector3(Cube, Cube, Cube);   // unit cube mesh -> exactly 0.2 m
                go.layer = robotView;
                go.tag = s.tag;
                go.AddComponent<MeshFilter>().sharedMesh = cubeMesh;
                var mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterial = s.buff ? pal.BuffMaterial : pal.TrapMaterial;
                mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                var bc = go.AddComponent<BoxCollider>();
                bc.center = Vector3.zero; bc.size = Vector3.one; bc.isTrigger = true;
                // Spectator copy (Default layer, not seen by robot cameras, not vision-checked).
                var vis = new GameObject("SpectatorView");
                vis.transform.SetParent(go.transform, false);
                vis.layer = 0;
                vis.transform.localScale = Vector3.one;
                vis.AddComponent<MeshFilter>().sharedMesh = cubeMesh;
                var vr = vis.AddComponent<MeshRenderer>();
                vr.sharedMaterial = s.buff ? specBuff : specTrap;
                vr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                vr.receiveShadows = false;
                made[i] = go.transform;
            }
            var sys = root.AddComponent<ArenaTacticalSystem>();
            var so = new SerializedObject(sys);
            so.FindProperty("trapGateA").objectReferenceValue = made[0];
            so.FindProperty("trapGateB").objectReferenceValue = made[1];
            so.FindProperty("bonusLeft").objectReferenceValue = made[2];
            so.FindProperty("bonusRight").objectReferenceValue = made[3];
            so.ApplyModifiedPropertiesWithoutUndo();
            PrefabUtility.SaveAsPrefabAsset(root, HomePath, out bool saved);
            Log($"saved {HomePath}: {saved}; root pos {root.transform.localPosition} rot {root.transform.localEulerAngles} scale {root.transform.localScale}");
            foreach (var t in made) {
                var bc = t.GetComponent<BoxCollider>();
                Log($"  {t.name} local ({t.localPosition.x:F3}, {t.localPosition.y:F4}, {t.localPosition.z:F3}) scale {t.localScale.x:F3}x{t.localScale.y:F3}x{t.localScale.z:F3} " +
                    $"box {bc.size} trigger {bc.isTrigger} -> world size {Vector3.Scale(bc.size, t.lossyScale)} layer {t.gameObject.layer} tag {t.tag} mat {t.GetComponent<MeshRenderer>().sharedMaterial.name}");
            }
            return saved;
        } finally { PrefabUtility.UnloadPrefabContents(root); }
    }

    // Arena-local floor height under each xz (solid colliders of a temporary NeutralArena instance).
    static float[] MeasureFloor(Vector3[] local, out bool clear) {
        var res = new float[local.Length];
        clear = true;
        var inst = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(Neutral));
        try {
            inst.transform.position = new Vector3(0f, 50f, 0f);
            Physics.SyncTransforms();
            for (int i = 0; i < local.Length; i++) {
                var from = inst.transform.TransformPoint(new Vector3(local[i].x, 1.0f, local[i].z));
                if (Physics.Raycast(from, Vector3.down, out var hit, 3f, ~0, QueryTriggerInteraction.Ignore)) {
                    res[i] = inst.transform.InverseTransformPoint(hit.point).y;
                    Log($"  floor under ({local[i].x:F2}, {local[i].z:F2}): local y {res[i]:F4} ({hit.collider.name})");
                } else { Log($"  !! no floor hit under ({local[i].x:F2}, {local[i].z:F2}) -> y 0"); clear = false; }
                // every corner of the cube footprint must have floor; the cube must not touch a solid collider; wall / spawn distances
                var c = inst.transform.TransformPoint(new Vector3(local[i].x, res[i] + 0.5f * Cube, local[i].z));
                for (int k = 0; k < 4; k++) {
                    var corner = inst.transform.TransformPoint(new Vector3(local[i].x + ((k & 1) == 0 ? -0.5f : 0.5f) * Cube, 1.0f, local[i].z + ((k & 2) == 0 ? -0.5f : 0.5f) * Cube));
                    if (!Physics.Raycast(corner, Vector3.down, out var ch, 3f, ~0, QueryTriggerInteraction.Ignore) || Mathf.Abs(inst.transform.InverseTransformPoint(ch.point).y - res[i]) > 0.005f) {
                        Log($"  !! cube corner {k} of ({local[i].x:F2}, {local[i].z:F2}) is not on the floor"); clear = false;
                    }
                }
                var over = Physics.OverlapBox(c, Vector3.one * (0.5f * Cube - 0.003f), inst.transform.rotation, ~0, QueryTriggerInteraction.Ignore)
                    .Where(h => h.transform.IsChildOf(inst.transform)).Select(h => h.name).ToList();
                if (over.Count > 0) { Log($"  !! cube ({local[i].x:F2}, {local[i].z:F2}) overlaps {string.Join(", ", over)}"); clear = false; }
                float wall = 9f; string wallName = "";
                for (int k = 0; k < 16; k++) {
                    var d = Quaternion.Euler(0f, k * 22.5f, 0f) * Vector3.forward;
                    if (Physics.Raycast(c, d, out var wh, 2f, ~0, QueryTriggerInteraction.Ignore) && wh.distance < wall) { wall = wh.distance; wallName = wh.collider.name; }
                }
                string sp = string.Join(", ", new[] { Turnaj.SpawnSide.Home, Turnaj.SpawnSide.Guest }.Select(side => {
                    var m = Turnaj.TeamValidation.Find(inst, side);
                    if (m == null) return side + " -";
                    var dp = m.transform.position - c; dp.y = 0f;
                    return $"{side} {dp.magnitude:F2} m";
                }));
                Log($"  cube ({local[i].x:F2}, {local[i].z:F2}): r {new Vector2(local[i].x, local[i].z).magnitude:F2} m from centre, nearest solid {wall:F3} m from the cube centre ({wallName}), spawn distance {sp}");
            }
        } finally { UnityEngine.Object.DestroyImmediate(inst); }
        return res;
    }

    // Semi-transparent URP Unlit material for the Default-layer spectator copy (robot cameras never see the Default layer).
    static Material SpectatorMat(string name, Color c) {
        var sh = Shader.Find("Universal Render Pipeline/Unlit");
        if (sh == null) { Log("!! URP Unlit shader not found -> opaque palette material for spectators"); return null; }
        Directory.CreateDirectory("Assets/OurTeam/ArenaFX");
        var path = $"Assets/OurTeam/ArenaFX/{name}.mat";
        var m = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (m == null) { m = new Material(sh); AssetDatabase.CreateAsset(m, path); }
        m.shader = sh;
        m.SetColor("_BaseColor", c);
        m.SetFloat("_Surface", 1f); m.SetFloat("_Blend", 0f);
        m.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
        m.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
        m.SetFloat("_SrcBlendAlpha", (float)UnityEngine.Rendering.BlendMode.One);
        m.SetFloat("_DstBlendAlpha", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
        m.SetFloat("_ZWrite", 0f); m.SetFloat("_Cull", 0f);
        m.SetOverrideTag("RenderType", "Transparent");
        m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        m.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
        EditorUtility.SetDirty(m);
        AssetDatabase.SaveAssets();
        return m;
    }

    static bool Check() {
        var rules = AssetDatabase.LoadAssetAtPath<ValidationRules>(RulesPath);
        var arena = AssetDatabase.LoadAssetAtPath<GameObject>(HomePath);
        var f = Turnaj.TeamValidation.ArenaCheck(arena, rules);
        int err = f.Count(x => x.Severity == Severity.Error), warn = f.Count(x => x.Severity == Severity.Warning);
        Log($"ArenaCheck {HomePath}: {err} errors, {warn} warnings");
        foreach (var x in f) Log($"  {x.Severity} {x.Rule}: {x.Message} [{x.Path}]");
        var light = Turnaj.TeamValidation.CheckArena(arena, "OurTeam");
        Log($"CheckArena (tournament spawn check): {light.Count} problems {string.Join("; ", light)}");

        // Proximity-ray origin height of our robot (triggers are hit by the rays: queriesHitTriggers = 1).
        var tri = AssetDatabase.LoadAssetAtPath<GameObject>(TriPath);
        if (tri != null) {
            var inst = (GameObject)PrefabUtility.InstantiatePrefab(tri);
            try {
                inst.transform.position = Vector3.zero;
                foreach (var t in inst.GetComponentsInChildren<Transform>(true).Where(t => t.name.StartsWith("ProximityRays")))
                    Log($"  ray origin {t.name}: y {t.position.y:F3} (robot origin frame)");
                var wc = inst.GetComponentsInChildren<WheelCollider>(true).FirstOrDefault();
                if (wc != null) {
                    float floorOff = wc.transform.position.y - wc.radius - wc.suspensionDistance;
                    Log($"  wheel collider y {wc.transform.position.y:F3} r {wc.radius:F3} (robot origin -> floor offset {floorOff:F3})");
                    foreach (var t in inst.GetComponentsInChildren<Transform>(true).Where(t => t.name.StartsWith("ProximityRays")))
                        Log($"  ray {t.name}: {t.position.y - floorOff:F3} m above floor");
                }
                foreach (Transform c in arena.transform) {
                    if (c.TryGetComponent<BoxCollider>(out var bc) && bc.isTrigger)
                        Log($"  trigger {c.name}: local y {c.localPosition.y:F3}, height {c.localScale.y:F3} -> bottom {c.localPosition.y - 0.5f * c.localScale.y:F4}, top {c.localPosition.y + 0.5f * c.localScale.y:F3} (arena local)");
                }
            } finally { UnityEngine.Object.DestroyImmediate(inst); }
        }
        return err == 0 && light.Count == 0;
    }
}

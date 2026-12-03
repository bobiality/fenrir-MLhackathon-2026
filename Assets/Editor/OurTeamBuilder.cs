// OurTeamBuilder — Editor-only robot builder for AI Jam: GameMind 2026.
//
// Lives in Assets/Editor (Assembly-CSharp-Editor). It adds NO component to any prefab: every robot it saves
// is built from the organisers' template + Base Shapes parts and only changes transforms and serialized
// settings. Placement is search-based: each part pose is checked with the same maths the validator uses
// (ComputePenetration attachment / overlap, move limits along the collider axes, 7-ray FindExposedSide),
// and both saved prefabs are finally re-checked with Turnaj.TeamValidation.RobotCheck.
//
// Menu:  AI Jam/OurTeam/1. Log Base Shapes Mesh Bounds
//        AI Jam/OurTeam/2. Build & Validate v1 Robots
// Batch: Unity -batchmode -quit -projectPath <p> -executeMethod OurTeamBuilder.BatchBuildAndValidate

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using AIJam.Validation;
using Unity.InferenceEngine;
using Unity.MLAgents;
using Unity.MLAgents.Policies;
using Unity.MLAgents.Sensors;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Debug = UnityEngine.Debug;
using Object = UnityEngine.Object;

public static partial class OurTeamBuilder {
    // ------------------------------------------------------------------ paths
    const string TemplatePath = "Assets/Prefabs/Robot Agent Template.prefab";
    const string ShapeDir = "Assets/Prefabs/Base Shapes/";
    const string RulesPath = "Assets/Validation/ValidationRules.asset";
    const string OutDir = "Assets/OurTeam";
    const string ModelsDir = "Assets/Training Results";

    // ------------------------------------------------------------------ design constants
    const float BodyScale = 0.75f;          // body_shape child only; parent Body_Shape and battery stay 1.0
    const float PartUpScale = 1.25f;        // bumpers, armbase, weapon
    const float MinPen = 0.002f;            // our attachment target (validator: 0.0001, task: 0.001)
    const float Margin = 0.001f;            // kept below every validator limit
    const float FloorClearY = 0.0f;         // lowest robot-space y a bumper may reach (floor is at about -0.01)
    const float SensorRadius = 0.0168f;     // ProximityRays sphere radius in robot space
    const int VectorObs = 10, StackedVectors = 3, CamSize = 32, CamStacks = 2, DecisionPeriod = 2;

    static readonly float[] RestStates = { 60f, 75f, 90f };   // arm lying forward (may prop on the floor before 90°)
    static readonly float[] AllStates = { 0f, 45f, 60f, 75f, 90f };

    class Spec {
        public string Name;
        public float[] FlankYaws;
        public float[] FallbackYaws;   // only used when no pose at FlankYaws is valid
    }

    static readonly Spec[] Specs = {
        new Spec { Name = "Bot_v1_TriShield", FlankYaws = new[] { 105f, 107.5f, 110f, 112.5f, 115f, 117.5f, 120f } },
        new Spec { Name = "Bot_v1_SideSkirt", FlankYaws = new[] { 90f } },
    };

    // ------------------------------------------------------------------ report
    static StringBuilder R = new StringBuilder();
    static void Log(string s) { R.AppendLine(s); }
    static string V(Vector3 v) => $"({v.x:0.####}, {v.y:0.####}, {v.z:0.####})";
    static string Cm(Vector3 v) => $"({v.x * 100f:0.##}, {v.y * 100f:0.##}, {v.z * 100f:0.##}) cm";
    static string Mm(float m) => $"{m * 1000f:0.#} mm";
    static bool Solid(Collider c) => c != null && c.enabled && !c.isTrigger;
    static int ViewLayer => LayerMask.NameToLayer(VisionLayers.RobotViewName);
    static void Sync() => Physics.SyncTransforms();

    // ================================================================== MENU 1
    [MenuItem("AI Jam/OurTeam/1. Log Base Shapes Mesh Bounds")]
    public static void LogBaseShapesMeshBounds() {
        var rules = LoadRules();
        var sb = new StringBuilder();
        var prefabs = new List<GameObject> { rules.RobotTemplate != null ? rules.RobotTemplate : AssetDatabase.LoadAssetAtPath<GameObject>(TemplatePath) };
        foreach (var g in rules.Groups) foreach (var e in g.Parts) if (e.Prefab != null) prefabs.Add(e.Prefab);
        foreach (var s in rules.SensorPrefabs) if (s != null) prefabs.Add(s);

        foreach (var p in prefabs.Distinct()) {
            string path = AssetDatabase.GetAssetPath(p);
            var g = rules.Groups.FirstOrDefault(x => x.Parts.Any(e => e.Prefab == p));
            string groupInfo = g == null ? "  (sensor / template: fixed pose inside the part)" :
                $"  group '{g.Name}': count {g.Min}-{g.Max}, maxUses {g.Parts.First(e => e.Prefab == p).MaxUses}, resize ±{g.ScaleTolerancePercent}%, move {g.Move}" +
                (g.Move == ValidationRules.MoveLimit.PercentOfSize ? $" ±{g.MovePercentOfSize}% of own size" : "");
            sb.AppendLine($"===== {p.name}  ({path}){groupInfo}");
            var root = PrefabUtility.LoadPrefabContents(path);
            try {
                Sync();
                foreach (var c in root.GetComponentsInChildren<Collider>(true)) {
                    var t = c.transform;
                    string line = $"  {Findings.PathOf(t, root.transform)} [{c.GetType().Name}{(c.enabled ? "" : ", disabled")}{(c.isTrigger ? ", trigger" : "")}] " +
                                  $"lp{V(t.localPosition)} le{V(t.localEulerAngles)} ls{V(t.localScale)}";
                    if (c is MeshCollider mc && mc.sharedMesh != null) {
                        var bb = RBounds(root.transform, c);
                        line += $" mesh '{mc.sharedMesh.name}' meshBounds c{V(mc.sharedMesh.bounds.center)} s{V(mc.sharedMesh.bounds.size)} convex={mc.convex}" +
                                $"\n      part-space AABB min{V(bb.min)} max{V(bb.max)} size{V(bb.size)}";
                        if (g != null && g.Move == ValidationRules.MoveLimit.PercentOfSize)
                            line += $"\n      move limit ±{V(Vector3.Scale(mc.sharedMesh.bounds.size, PartCatalog.ScaleIn(t, root.transform)) * g.MovePercentOfSize / 100f)} m along collider axes";
                    } else if (c is WheelCollider wc) {
                        line += $" wheel centre{V(wc.center)} r {wc.radius} suspension {wc.suspensionDistance}";
                    } else if (c.enabled) {
                        var bb = RBounds(root.transform, c);
                        line += $" part-space AABB min{V(bb.min)} max{V(bb.max)}";
                    }
                    sb.AppendLine(line);
                }
                foreach (var r in root.GetComponentsInChildren<Renderer>(true).Where(r => r.gameObject.layer == ViewLayer)) {
                    var mf = r.GetComponent<MeshFilter>();
                    sb.AppendLine($"  view '{Findings.PathOf(r.transform, root.transform)}' mesh '{(mf && mf.sharedMesh ? mf.sharedMesh.name : "-")}' mat '{(r.sharedMaterial ? r.sharedMaterial.name : "-")}' lp{V(r.transform.localPosition)} ls{V(r.transform.localScale)}");
                }
            } finally { PrefabUtility.UnloadPrefabContents(root); }
        }

        sb.AppendLine("===== DefaultOverlap (solid colliders, both prefabs at the same origin) and the validator limits it sets");
        var parts = rules.Groups.SelectMany(x => x.Parts).Select(e => e.Prefab).Where(x => x != null).ToList();
        var bodies = parts.Where(x => x.GetComponent<BodyComponent>()).ToList();
        var wheels = parts.Where(x => x.GetComponent<WheelComponent>()).ToList();
        var bumpers = parts.Where(x => x.GetComponent<BumperComponent>()).ToList();
        var others = parts.Where(x => !x.GetComponent<BodyComponent>()).ToList();
        foreach (var w in wheels) foreach (var b in bodies) {
            float d = PartCatalog.DefaultOverlap(w, b, Solid);
            sb.AppendLine($"  {w.name} vs {b.name}: {d:0.#####} m -> wheel-body limit {d + rules.MaxWheelBodyPenetration:0.#####}");
        }
        foreach (var w in wheels) foreach (var b in bumpers) {
            float d = PartCatalog.DefaultOverlap(w, b, Solid);
            sb.AppendLine($"  {w.name} vs {b.name}: {d:0.#####} m (wheel-bumper overlap unlimited since dd104c5)");
        }
        foreach (var b in bodies) foreach (var o in others)
            sb.AppendLine($"  {b.name} vs {o.name}: {PartCatalog.DefaultOverlap(b, o, Solid):0.#####} m");
        sb.AppendLine($"  MinAttachmentPenetration {rules.MinAttachmentPenetration}, BatteryMove ±{rules.BatteryMoveMetres} m per axis");

        WriteReport("OurTeamBuilder_bounds.txt", sb.ToString());
    }

    // ================================================================== MENU 2
    [MenuItem("AI Jam/OurTeam/2. Build & Validate v1 Robots")]
    public static void BuildAndValidateMenu() => BuildAndValidate();

    /// <summary>Batch entry point (-executeMethod OurTeamBuilder.BatchBuildAndValidate).</summary>
    public static void BatchBuildAndValidate() => BuildAndValidate();

    static void BuildAndValidate() {
        R = new StringBuilder();
        var watch = Stopwatch.StartNew();
        var rules = LoadRules();
        Log($"OurTeamBuilder report — {DateTime.Now:yyyy-MM-dd HH:mm:ss}, Unity {Application.unityVersion}");
        Log("No component is added to any prefab; only transforms and serialized settings of template/Base Shapes objects change.");
        if (!AssetDatabase.IsValidFolder(OutDir)) AssetDatabase.CreateFolder("Assets", "OurTeam");

        var model = FindMatchingModel(out string modelNote);
        Log("Model: " + modelNote);

        var saved = new List<string>();
        try {
            for (int i = 0; i < Specs.Length; i++) {
                Progress($"Building {Specs[i].Name}", (float)i / Specs.Length);
                try {
                    var path = Build(Specs[i], rules, model);
                    if (path != null) saved.Add(path);
                } catch (Exception e) {
                    Log($"!! {Specs[i].Name}: build crashed: {e}");
                    Debug.LogException(e);
                }
            }
        } finally { if (!Application.isBatchMode) EditorUtility.ClearProgressBar(); }

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();

        Log("");
        Log("==================== SUMMARY (official TeamValidation.RobotCheck on the saved prefabs + our audit)");
        foreach (var path in saved) {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            var findings = Turnaj.TeamValidation.RobotCheck(prefab, rules);
            int e = findings.Count(f => f.Severity == Severity.Error), w = findings.Count(f => f.Severity == Severity.Warning);
            int unexpected = findings.Count(f => f.Severity != Severity.Info && !IsMissingModel(f));
            Log(Findings.Report($"{prefab.name} RobotCheck", findings));
            Log(unexpected == 0
                ? $"  => {prefab.name}: OK ({e} errors, {w} warnings{(e == 1 && findings.Any(IsMissingModel) ? "; the only error is the expected 'No trained model assigned'" : "")})"
                : $"  => {prefab.name}: {unexpected} UNEXPECTED finding(s)");
            var root = PrefabUtility.LoadPrefabContents(path);
            try {
                Sync();
                var b = Bind(root);
                Audit(b, "  [saved] ");
            } finally { PrefabUtility.UnloadPrefabContents(root); }
        }
        Log($"Done in {watch.Elapsed.TotalSeconds:0.0} s. (max Rigidbody actor drift corrected in preview scenes: {MaxActorDrift:0.###} m)");
        WriteReport("OurTeamBuilder_report.txt", R.ToString());
    }

    static bool IsMissingModel(Finding f) => f.Severity == Severity.Error && f.Message.StartsWith("No trained model");

    static void Progress(string what, float t) {
        if (!Application.isBatchMode) EditorUtility.DisplayProgressBar("OurTeam builder", what, t);
    }

    // ================================================================== BUILD ONE ROBOT
    class Bot {
        public GameObject Go;
        public Transform Root, Body, Arm, Butt, Cam, Wide, Long;
        public MeshCollider BodyCol, BatteryCol, ArmBase, Weapon;
        public readonly List<Transform> Wheels = new List<Transform>();
        public readonly List<MeshCollider> WheelCols = new List<MeshCollider>();
        public readonly List<Transform> Bumpers = new List<Transform>();
        public readonly List<MeshCollider> BumperCols = new List<MeshCollider>();
        public Collider[] BodySolids => new Collider[] { BodyCol, BatteryCol };
        public bool IsArm(Collider c) => Arm != null && c.transform.IsChildOf(Arm);
        public bool IsSensor(Collider c) {
            var p = PartCatalog.PartRootOf(c.transform);
            return p != null && (p.GetComponent<ProximitySensorRay>() != null || p.GetComponent<ButtSensorComponent>() != null);
        }
    }

    static Bot Bind(GameObject go) {
        var b = new Bot { Go = go, Root = go.transform };
        var body = go.GetComponentsInChildren<BodyComponent>(true).FirstOrDefault();
        if (body != null) {
            b.Body = body.transform;
            b.BodyCol = ZoneCol(b.Body, "body");
            b.BatteryCol = ZoneCol(b.Body, "battery");
        }
        var arm = go.GetComponentsInChildren<ArmComponent>(true).FirstOrDefault();
        if (arm != null) {
            b.Arm = arm.transform;
            b.ArmBase = ZoneCol(b.Arm, "armbase");
            b.Weapon = ZoneCol(b.Arm, "weapon");
        }
        foreach (var side in new[] { "Wheels Left", "Wheels Right" }) {
            var box = go.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == side);
            var w = box != null ? box.GetComponentsInChildren<WheelComponent>(true).FirstOrDefault() : null;
            if (w != null) { b.Wheels.Add(w.transform); b.WheelCols.Add(ZoneCol(w.transform, "wheels")); }
        }
        foreach (var bu in go.GetComponentsInChildren<BumperComponent>(true).OrderBy(x => x.name)) {
            b.Bumpers.Add(bu.transform);
            b.BumperCols.Add(ZoneCol(bu.transform, "bumper"));
        }
        foreach (var ps in go.GetComponentsInChildren<ProximitySensorRay>(true)) {
            int type = new SerializedObject(ps).FindProperty("raySensorType").enumValueIndex;
            if (type == 1 && b.Wide == null) b.Wide = ps.transform;
            else if (type == 0 && b.Long == null) b.Long = ps.transform;
        }
        var butt = go.GetComponentsInChildren<ButtSensorComponent>(true).FirstOrDefault();
        if (butt != null) b.Butt = butt.transform;
        var cam = go.GetComponentsInChildren<Camera>(true).FirstOrDefault(c => c.CompareTag("RobotCamera"));
        if (cam != null) b.Cam = cam.transform;
        return b;
    }

    static string Build(Spec spec, ValidationRules rules, ModelAsset model) {
        Log("");
        Log($"==================== {spec.Name}");
        var template = AssetDatabase.LoadAssetAtPath<GameObject>(TemplatePath);
        GameObject P(string n) => AssetDatabase.LoadAssetAtPath<GameObject>(ShapeDir + n + ".prefab");
        GameObject bodyP = P("Body_Shape1"), armP = P("Arm_Shape1"), wheelP = P("Wheels_Shape2"), bumperP = P("Bumper_Shape1"),
            raysP = P("ProximityRays"), buttP = P("ButtSensorReciever");

        var scene = EditorSceneManager.NewPreviewScene();
        var temps = new List<Object>();
        try {
            // ---------------------------------------------------------- assemble
            var go = (GameObject)PrefabUtility.InstantiatePrefab(template, scene);
            go.name = spec.Name;
            var root = go.transform;
            var bbox = root.Find("Bounding Box");
            if (bbox != null) bbox.gameObject.SetActive(false); // as ReferenceBot: renderers only, no colliders

            var body = Inst(bodyP, root, "Body_Shape1");
            foreach (var side in new[] { "Wheels Left", "Wheels Right" })
                Inst(wheelP, root.Find(side), "Wheels_Shape2");
            Inst(armP, body, "Arm_Hammer");
            Inst(bumperP, body, "Bumper_1_FrontPlow");
            Inst(bumperP, body, "Bumper_2_FlankLeft");
            Inst(bumperP, body, "Bumper_3_FlankRight");
            var wide = Inst(raysP, body, "ProximityRays_FrontWide");
            var lng = Inst(raysP, body, "ProximityRays_FrontLong");
            var butt = Inst(buttP, body, "ButtSensorReciever_Front");
            butt.localRotation = Quaternion.Euler(0f, 270f, 0f); // as the prefab / ReferenceBot
            SetEnum(wide.GetComponent<ProximitySensorRay>(), "raySensorType", 1); // Wide
            SetEnum(lng.GetComponent<ProximitySensorRay>(), "raySensorType", 0);  // Long
            // park sensors far below until they are placed (keeps them out of every query)
            wide.localPosition = lng.localPosition = butt.localPosition = new Vector3(0f, -5f, 0f);
            Sync();
            var b = Bind(go);
            if (b.Wide == null || b.Long == null) throw new Exception("could not bind the proximity sensors");

            float wheelBodyLimit = PartCatalog.DefaultOverlap(wheelP, bodyP, Solid) + rules.MaxWheelBodyPenetration;
            Log($"Parts: Body_Shape1 (most compact body), Wheels_Shape2 (narrowest wheels), Arm_Shape1 (longest straight post), 3x Bumper_Shape1.");
            Log($"Wheel-body limit {wheelBodyLimit:0.####} m (DefaultOverlap + {rules.MaxWheelBodyPenetration}).");

            // ---------------------------------------------------------- body
            ScaleCollider(b.Body, b.BodyCol, ColLs(bodyP, "body_shape") * BodyScale);
            Sync();
            var bodyBox = RBounds(root, b.BodyCol);
            Log($"Body: body_shape (+view) scale {BodyScale}; parent Body_Shape1 and battery stay 1.0. Body AABB min{V(bodyBox.min)} max{V(bodyBox.max)}.");

            // ---------------------------------------------------------- wheels
            float wheelScale = -1f;
            for (int k = 0; k <= 10 && wheelScale < 0f; k++) {
                float s = 0.75f + 0.01f * k;
                foreach (var (t, c) in b.Wheels.Zip(b.WheelCols, (t, c) => (t, c))) ScaleCollider(t, c, ColLs(wheelP, "wheels_shape") * s);
                Sync();
                var pens = b.WheelCols.Select(c => PenToBody(b, c)).ToList();
                if (pens.All(p => p >= MinPen && p <= wheelBodyLimit - Margin)) {
                    wheelScale = s;
                    Log($"Wheels: scale {s:0.00} (+view) at the fixed pose; body penetration L {Mm(pens[0])} / R {Mm(pens[1])} (need >= {Mm(MinPen)}, limit {Mm(wheelBodyLimit)}).");
                }
            }
            if (wheelScale < 0f) {
                foreach (var (t, c) in b.Wheels.Zip(b.WheelCols, (t, c) => (t, c))) ScaleCollider(t, c, ColLs(wheelP, "wheels_shape") * 0.80f);
                Sync();
                Log($"!! Wheels: no scale in 0.75-0.85 met the attachment window; left at 0.80 (pen {Mm(PenToBody(b, b.WheelCols[0]))}).");
            }

            // ---------------------------------------------------------- arm
            ConfigureArm(b);
            if (!PlaceArm(b)) Log("!! Arm: no pivot found with 2-8 mm vertical penetration into the body top.");

            // ---------------------------------------------------------- bumpers
            float frontLimit = float.PositiveInfinity; // dd104c5: bumpers may overlap the wheels
            var bumperGroup = rules.Groups.First(g => g.Parts.Any(e => e.Prefab == bumperP));
            PlaceFrontPlow(b, bumperP, bumperGroup, frontLimit);
            PlaceFlanks(b, spec, rules, wheelP, bumperGroup);

            // ---------------------------------------------------------- battery
            PlaceBattery(b, rules);

            // ---------------------------------------------------------- sensors
            PlaceSensors(b);

            // ---------------------------------------------------------- camera
            PlaceCamera(b, temps);

            // ---------------------------------------------------------- serialized settings
            ConfigureAgent(b, model);

            // ---------------------------------------------------------- in-memory audit + oracle
            SetArm(b, 0f);
            Audit(b, "  [built] ");
            foreach (var t in temps) if (t != null) Object.DestroyImmediate(t);
            temps.Clear();
            SetArm(b, 0f);
            var preFindings = RobotValidator.Validate(go, rules);
            Log(Findings.Report($"{spec.Name} in-memory RobotValidator", preFindings));

            // ---------------------------------------------------------- save
            RecordAll(go);
            string path = $"{OutDir}/{spec.Name}.prefab";
            PrefabUtility.SaveAsPrefabAsset(go, path, out bool ok);
            Log(ok ? $"Saved {path}" : $"!! SaveAsPrefabAsset failed for {path}");
            return ok ? path : null;
        } finally {
            foreach (var t in temps) if (t != null) Object.DestroyImmediate(t);
            EditorSceneManager.ClosePreviewScene(scene);
        }
    }

    // ================================================================== ARM
    static void ConfigureArm(Bot b) {
        // Uniform 1.25 scale of the whole arm geometry about the hinge pivot (arm root origin): every collider
        // (and its view copy) gets localScale x1.25 and localPosition x1.25, so the post keeps its shape, its
        // bottom stays just below the pivot and the weapon keeps gripping the top of the post.
        foreach (var col in new Collider[] { b.ArmBase, b.Weapon }) {
            var t = col.transform;
            SetLocal(b.Arm, col, t.localPosition * PartUpScale, t.localRotation, t.localScale * PartUpScale);
        }
        Sync();
        float grip = Pen(b.Weapon, b.ArmBase);
        int k = 0;
        while (grip < MinPen && k++ < 30) { // slide the weapon back into the post until it grips
            var t = b.Weapon.transform;
            SetLocal(b.Arm, b.Weapon, t.localPosition + new Vector3(0f, 0f, -0.001f), t.localRotation, t.localScale);
            Sync();
            grip = Pen(b.Weapon, b.ArmBase);
        }
        var post = RBoundsIn(b.Arm, b.ArmBase);
        var head = RBoundsIn(b.Arm, b.Weapon);
        Log($"Arm: armbase + weapon (+visualA/B) x{PartUpScale} about the pivot. Post (arm space) y {post.min.y:0.###}..{post.max.y:0.###}, z {post.min.z:0.###}..{post.max.z:0.###}; " +
            $"hammer head y {head.min.y:0.###}..{head.max.y:0.###}, z {head.min.z:0.###}..{head.max.z:0.###} (points forward when raised, down at rest). Weapon->armbase penetration {Mm(grip)}{(k > 0 ? $" after sliding it back {k} mm" : "")}.");
    }

    static bool PlaceArm(Bot b) {
        SetArm(b, 0f);
        const float target = 0.004f;
        for (float z = 0.14f; z >= -0.10f; z -= 0.005f) {
            float lo = -0.06f, hi = 0.40f;
            b.Arm.localPosition = new Vector3(0f, lo, z); Sync();
            if (PenToBody(b, b.ArmBase) < target) continue;
            for (int it = 0; it < 26; it++) {
                float mid = 0.5f * (lo + hi);
                b.Arm.localPosition = new Vector3(0f, mid, z); Sync();
                if (PenToBody(b, b.ArmBase) >= target) lo = mid; else hi = mid;
            }
            b.Arm.localPosition = new Vector3(0f, lo, z); Sync();
            float p1 = Pen(b.ArmBase, b.BodyCol, out var d1), p2 = Pen(b.ArmBase, b.BatteryCol, out var d2);
            float pen = Mathf.Max(p1, p2);
            var dir = p1 >= p2 ? d1 : d2;
            if (pen >= MinPen && pen <= 0.008f && dir.y > 0.7f) {
                var post = RBounds(b.Root, b.ArmBase);
                Log($"Arm pivot (body space) {V(b.Arm.localPosition)}: most forward spot where the post stands on the body top; " +
                    $"armbase->body penetration {Mm(pen)} (push-out dir {V(dir)}), raised post spans robot y {post.min.y:0.###}..{post.max.y:0.###}.");
                return true;
            }
        }
        return false;
    }

    // ================================================================== BUMPERS
    class BumperCand { public Quaternion Rot; public Vector3 D; public float Score; public string Desc; }

    static Vector3 MoveLimit(GameObject prefab, ValidationRules.PartGroup g) {
        var c = prefab.GetComponentsInChildren<MeshCollider>(true).First(x => PartCatalog.ZoneKeyword(x.name) == "bumper");
        var fpScale = PartCatalog.ScaleIn(c.transform, prefab.transform);
        var lim = Vector3.Scale(c.sharedMesh.bounds.size, fpScale) * (g.MovePercentOfSize / 100f);
        return lim - Vector3.one * Margin;
    }

    static void ApplyBumper(Bot b, int i, Quaternion rot, Vector3 d) {
        var part = b.Bumpers[i];
        part.localRotation = rot;
        var colRot = rot * b.BumperCols[i].transform.localRotation;   // collider axes in body (= robot) space
        part.localPosition = colRot * d - rot * b.BumperCols[i].transform.localPosition;
    }

    static bool BumperOk(Bot b, int i, float wheelLimit, out string why) {
        var col = b.BumperCols[i];
        float body = PenToBody(b, col);
        if (body < MinPen) { why = $"body pen {Mm(body)}"; return false; }
        foreach (var w in b.WheelCols) {
            float p = Pen(w, col);
            if (!float.IsInfinity(wheelLimit) && p > wheelLimit - Margin) { why = $"wheel pen {Mm(p)} > {Mm(wheelLimit - Margin)}"; return false; }
        }
        var box = RBounds(b.Root, col);
        if (box.min.y < FloorClearY) { why = $"bottom {box.min.y:0.###} below {FloorClearY}"; return false; }
        why = "";
        return true;
    }

    static IEnumerable<float> Steps(float lo, float hi, int n) {
        for (int i = 0; i < n; i++) yield return n == 1 ? 0.5f * (lo + hi) : Mathf.Lerp(lo, hi, i / (float)(n - 1));
    }

    static void PlaceFrontPlow(Bot b, GameObject bumperP, ValidationRules.PartGroup g, float wheelLimit) {
        const int i = 0;
        ScaleCollider(b.Bumpers[i], b.BumperCols[i], ColLs(bumperP, "bumper_shape") * PartUpScale);
        var lim = MoveLimit(bumperP, g);
        BumperCand best = null;
        int valid = 0;
        foreach (float dx in Steps(-lim.x, lim.x, 17))
        foreach (float dy in Steps(-lim.y, lim.y, 17)) {
            ApplyBumper(b, i, Quaternion.identity, new Vector3(dx, dy, 0f));
            Sync();
            if (!BumperOk(b, i, wheelLimit, out _)) continue;
            valid++;
            var box = RBounds(b.Root, b.BumperCols[i]);
            float score = box.min.y * 3f - box.max.z; // low first (1 mm lower = 3 mm more forward), then forward
            if (best == null || score < best.Score)
                best = new BumperCand { Rot = Quaternion.identity, D = new Vector3(dx, dy, 0f), Score = score };
        }
        if (best == null) {
            Log("!! Front plow: no valid pose at scale 1.25 (check wheel overlap / floor clearance).");
            return;
        }
        ApplyBumper(b, i, best.Rot, best.D); Sync();
        var bb = RBounds(b.Root, b.BumperCols[i]);
        Log($"Bumper 1 front plow: Bumper_Shape1 x{PartUpScale}, yaw 0, shift {Cm(best.D)} along its collider axes (limit ±{Cm(lim + Vector3.one * Margin)}); " +
            $"{valid} valid poses, chose lowest-then-most-forward. Bottom y {bb.min.y:0.###}, front z {bb.max.z:0.###}, width {bb.size.x:0.###}; " +
            $"body pen {Mm(PenToBody(b, b.BumperCols[i]))}, wheel pen {Mm(b.WheelCols.Max(w => Pen(w, b.BumperCols[i])))} (limit {Mm(wheelLimit)}).");
    }

    static Quaternion MirrorX(Quaternion q) => new Quaternion(q.x, -q.y, -q.z, q.w);

    static void PlaceFlanks(Bot b, Spec spec, ValidationRules rules, GameObject wheelP, ValidationRules.PartGroup g) {
        var levels = new List<(string prefab, float scale, float[] yaws, string label)>();
        foreach (var lvl in new[] { ("Bumper_Shape1", PartUpScale), ("Bumper_Shape2", PartUpScale), ("Bumper_Shape1", 1.0f), ("Bumper_Shape2", 1.0f), ("Bumper_Shape1", 0.75f), ("Bumper_Shape2", 0.75f) })
            levels.Add((lvl.Item1, lvl.Item2, spec.FlankYaws, "requested yaw"));
        if (spec.FallbackYaws != null)
            foreach (var lvl in new[] { ("Bumper_Shape1", PartUpScale), ("Bumper_Shape2", PartUpScale) })
                levels.Add((lvl.Item1, lvl.Item2, spec.FallbackYaws, "FALLBACK yaw"));

        float[] tilts = { 0f, -15f, -30f, -45f, -60f, -75f, -90f, 15f, 30f };
        float[] rolls = { 0f, 45f, -45f, 90f, -90f };
        int attempt = 0;
        foreach (var lvl in levels) {
            attempt++;
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(ShapeDir + lvl.prefab + ".prefab");
            for (int i = 1; i <= 2; i++) SwapBumper(b, i, prefab, lvl.scale);
            float wheelLimit = float.PositiveInfinity; // dd104c5: bumpers may overlap the wheels
            var lim = MoveLimit(prefab, g);
            var cands = new List<BumperCand>();
            int tried = 0;
            var whyCount = new Dictionary<string, int>();
            foreach (float yaw in lvl.yaws)
            foreach (float tilt in tilts)
            foreach (float roll in rolls)
            foreach (float dx in Steps(-lim.x, lim.x, 5))
            foreach (float dy in Steps(-lim.y, lim.y, 5))
            foreach (float dz in Steps(-lim.z, lim.z, 5)) {
                tried++;
                var rotL = Quaternion.Euler(0f, -yaw, 0f) * Quaternion.Euler(tilt, 0f, 0f) * Quaternion.Euler(0f, 0f, roll);
                var d = new Vector3(dx, dy, dz);
                ApplyBumper(b, 1, rotL, d);
                b.Bumpers[2].localRotation = MirrorX(rotL);
                var pL = b.Bumpers[1].localPosition;
                b.Bumpers[2].localPosition = new Vector3(-pL.x, pL.y, pL.z);
                Sync();
                if (!BumperOk(b, 1, wheelLimit, out string why) || !BumperOk(b, 2, wheelLimit, out why)) {
                    string key = Regex.Replace(why, @"[-\d.]+", "#").Split(' ')[0] + " " + Regex.Replace(why, @"[-\d.]+", "#").Split(' ').Skip(1).FirstOrDefault();
                    whyCount[key] = whyCount.TryGetValue(key, out int n) ? n + 1 : 1;
                    continue;
                }
                var box = RBounds(b.Root, b.BumperCols[1]);
                float score = 0.02f * (Mathf.Abs(tilt) + Mathf.Abs(roll)) / 45f + 2f * Mathf.Max(0f, box.min.y) - box.size.z * 0.5f - Mathf.Abs(box.min.x) * 0.5f;
                cands.Add(new BumperCand { Rot = rotL, D = d, Score = score, Desc = $"yaw ±{yaw}, tilt {tilt}, roll {roll}" });
            }
            Log($"Flank search {attempt}: {lvl.prefab} x{lvl.scale} at {lvl.label} {string.Join("/", lvl.yaws.Select(y => "±" + y))}: {cands.Count} valid of {tried}" +
                (cands.Count == 0 ? $" (rejections: {string.Join(", ", whyCount.OrderByDescending(kv => kv.Value).Take(4).Select(kv => $"{kv.Key} x{kv.Value}"))})" : ""));
            foreach (var c in cands.OrderBy(c => c.Score).Take(300)) {
                ApplyBumper(b, 1, c.Rot, c.D);
                b.Bumpers[2].localRotation = MirrorX(c.Rot);
                var pL = b.Bumpers[1].localPosition;
                b.Bumpers[2].localPosition = new Vector3(-pL.x, pL.y, pL.z);
                Sync();
                if (!ExposedAllStates(b, out string expNote)) continue;
                var bb = RBounds(b.Root, b.BumperCols[1]);
                bool fallback = attempt > 1;
                Log($"Bumpers 2/3 flank shields{(fallback ? " (FALLBACK)" : "")}: {lvl.prefab} x{lvl.scale}, {c.Desc}, shift {Cm(c.D)} along collider axes (limit ±{Cm(lim + Vector3.one * Margin)}), right = exact mirror of left. " +
                    $"Left AABB min{V(bb.min)} max{V(bb.max)}; body pen L {Mm(PenToBody(b, b.BumperCols[1]))} R {Mm(PenToBody(b, b.BumperCols[2]))}; " +
                    $"max wheel pen {Mm(b.WheelCols.Max(w => Mathf.Max(Pen(w, b.BumperCols[1]), Pen(w, b.BumperCols[2]))))} (limit {Mm(wheelLimit)}); exposure {expNote}.");
                return;
            }
            if (cands.Count > 0) Log($"  ...but every valid pose blocked body/battery exposure.");
        }
        Log("!! Flanks: no valid pose at any fallback level; flank bumpers removed (robot keeps the front plow only).");
        for (int i = 2; i >= 1; i--) { Object.DestroyImmediate(b.Bumpers[i].gameObject); b.Bumpers.RemoveAt(i); b.BumperCols.RemoveAt(i); }
    }

    static void SwapBumper(Bot b, int i, GameObject prefab, float scale) {
        var old = b.Bumpers[i];
        if (PrefabUtility.GetCorrespondingObjectFromSource(old.gameObject) != prefab) {
            string name = old.name; var parent = old.parent;
            Object.DestroyImmediate(old.gameObject);
            var t = Inst(prefab, parent, name);
            b.Bumpers[i] = t;
            b.BumperCols[i] = ZoneCol(t, "bumper");
        }
        ScaleCollider(b.Bumpers[i], b.BumperCols[i], ColLs(prefab, "bumper_shape") * scale);
    }

    // ================================================================== BATTERY
    static void PlaceBattery(Bot b, ValidationRules rules) {
        float max = rules.BatteryMoveMetres - Margin;
        var t = b.BatteryCol.transform;
        var basePos = t.localPosition;
        for (int iy = 0; iy <= 7; iy++) {
            float dy = -max + iy * max / 7f;
            for (int iz = 0; iz <= 7; iz++) {
                float dz = max - iz * max / 7f;
                SetLocal(b.Body, b.BatteryCol, basePos + new Vector3(0f, dy, dz), t.localRotation, t.localScale);
                Sync();
                if (!ExposedAllStates(b, out string note)) continue;
                var bb = RBounds(b.Root, b.BatteryCol);
                Log($"Battery (+view): moved {Cm(new Vector3(0f, dy, dz))} (lower + forward, limit ±{rules.BatteryMoveMetres * 100f:0.#} cm/axis), size unchanged; " +
                    $"AABB y {bb.min.y:0.###}..{bb.max.y:0.###}, z {bb.min.z:0.###}..{bb.max.z:0.###}; exposure {note}.");
                return;
            }
        }
        SetLocal(b.Body, b.BatteryCol, basePos, t.localRotation, t.localScale);
        Sync();
        Log("!! Battery: no lower/forward offset kept body and battery exposed; left at the prefab position.");
    }

    // ================================================================== EXPOSURE (replica of ValidationRunner.FindExposedSide)
    static readonly string[] DirNames = { "up", "front", "rear", "right", "left", "up+front", "up+rear" };

    static bool Exposed(Bot b, string keyword, out string side) {
        side = "none";
        Resync(b);
        var zone = b.Go.GetComponentsInChildren<CollisionZoneBehaviour>(true).FirstOrDefault(z => PartCatalog.ZoneKeyword(z.name) == keyword);
        var target = zone != null ? zone.GetComponent<Collider>() : null;
        if (target == null) return false;
        var cols = b.Go.GetComponentsInChildren<Collider>(true).Where(c => c.enabled && !c.isTrigger && !(c is WheelCollider)).ToList();
        var aim = target.bounds.center;
        var root = b.Root;
        var dirs = new[] { root.up, root.forward, -root.forward, root.right, -root.right, (root.up + root.forward).normalized, (root.up - root.forward).normalized };
        for (int i = 0; i < dirs.Length; i++) {
            var ray = new Ray(aim + dirs[i] * 1.5f, -dirs[i]);
            Collider first = null; float best = float.MaxValue;
            foreach (var c in cols) if (c.Raycast(ray, out var h, 3f) && h.distance < best) { best = h.distance; first = c; }
            if (first == target) { side = DirNames[i]; return true; }
        }
        return false;
    }

    static string ExposureHits(Bot b, string keyword) {
        Resync(b);
        var zone = b.Go.GetComponentsInChildren<CollisionZoneBehaviour>(true).FirstOrDefault(z => PartCatalog.ZoneKeyword(z.name) == keyword);
        var target = zone != null ? zone.GetComponent<Collider>() : null;
        if (target == null) return "no target";
        var cols = b.Go.GetComponentsInChildren<Collider>(true).Where(c => c.enabled && !c.isTrigger && !(c is WheelCollider)).ToList();
        var aim = target.bounds.center;
        var root = b.Root;
        var dirs = new[] { root.up, root.forward, -root.forward, root.right, -root.right, (root.up + root.forward).normalized, (root.up - root.forward).normalized };
        var parts = new List<string>();
        for (int i = 0; i < dirs.Length; i++) {
            var ray = new Ray(aim + dirs[i] * 1.5f, -dirs[i]);
            Collider first = null; float best = float.MaxValue;
            foreach (var c in cols) if (c.Raycast(ray, out var h, 3f) && h.distance < best) { best = h.distance; first = c; }
            parts.Add($"{DirNames[i]}={(first ? Findings.PathOf(first.transform, root) : "none")}");
        }
        return $"target '{Findings.PathOf(target.transform, root)}' aim {V(root.InverseTransformPoint(aim))}: " + string.Join(", ", parts);
    }

    static bool ExposedAllStates(Bot b, out string note) {
        var parts = new List<string>();
        bool all = true;
        foreach (float a in new[] { 0f, 45f, 90f }) {
            SetArm(b, a);
            bool body = Exposed(b, "body", out string bs), bat = Exposed(b, "battery", out string ts);
            all &= body && bat;
            parts.Add($"arm {a}°: body {(body ? bs : "COVERED")}, battery {(bat ? ts : "COVERED")}");
            if (!all) break;
        }
        SetArm(b, 0f);
        note = string.Join("; ", parts);
        return all;
    }

    // ================================================================== PROXIMITY + BUTT SENSORS
    const float WideAngle = 140f / 6f, WideDist = 0.7f, LongAngle = 45f / 6f, LongDist = 2.5f;

    static List<Vector3> RayDirs(Transform root, float step) {
        var list = new List<Vector3>();
        for (int i = -3; i <= 3; i++) list.Add(Quaternion.AngleAxis(step * i, root.up) * root.forward);
        return list;
    }

    static List<Vector3> ButtTargets(Bot b, Vector3 from) {
        // directions towards an enemy ButtMarker 1 m ahead (±60°), at our own marker height
        var marker = b.Root.Find("ButtMarker");
        float h = marker != null ? b.Root.InverseTransformPoint(marker.position).y : 0.113f;
        var list = new List<Vector3>();
        var local = b.Root.InverseTransformPoint(from);
        for (int a = -60; a <= 60; a += 15) {
            var p = new Vector3(Mathf.Sin(a * Mathf.Deg2Rad), h, Mathf.Cos(a * Mathf.Deg2Rad) + local.z);
            list.Add((b.Root.TransformPoint(p) - from).normalized);
        }
        return list;
    }

    static bool Inside(Collider c, Vector3 p) {
        if (c is MeshCollider mc && !mc.convex) return false;
        if (c is WheelCollider) return false;
        var cp = Physics.ClosestPoint(p, c, c.transform.position, c.transform.rotation);
        return (cp - p).sqrMagnitude < 1e-10f;
    }

    /// Physics.Raycast semantics on a collider list: colliders that contain the origin are not hit.
    static Collider FirstHit(List<Collider> cols, Vector3 o, Vector3 dir, float max, out float dist) {
        Collider best = null; dist = max;
        var ray = new Ray(o, dir);
        foreach (var c in cols) {
            if (Inside(c, o)) continue;
            if (c.Raycast(ray, out var h, max) && h.distance < dist) { dist = h.distance; best = c; }
        }
        return best;
    }

    static List<Collider> OwnRayColliders(Bot b, bool includeSensors) =>
        b.Go.GetComponentsInChildren<Collider>(true)
            .Where(c => c.enabled && c.gameObject.activeInHierarchy && !(c is WheelCollider) && (includeSensors || !b.IsSensor(c))).ToList();

    class SensorCand { public Vector3 P; public bool InPlow; public int RestHits; public float Score; }

    static void PlaceSensors(Bot b) {
        SetArm(b, 0f);
        var all = OwnRayColliders(b, false);
        var nonArm = all.Where(c => !b.IsArm(c)).ToList();
        var arm = all.Where(b.IsArm).ToList();
        var plow = b.BumperCols.Count > 0 ? b.BumperCols[0] : null;
        var wide = RayDirs(b.Root, WideAngle);
        var lng = RayDirs(b.Root, LongAngle);

        var survivors = new List<SensorCand>();
        int total = 0;
        var xs = new[] { 0f, 0.01f, -0.01f, 0.02f, -0.02f, 0.03f, -0.03f, 0.04f, -0.04f };
        for (float y = 0.03f; y <= 0.1601f; y += 0.005f)
        for (float z = -0.05f; z <= 0.4501f; z += 0.005f)
        foreach (float x in xs) {
            total++;
            var local = new Vector3(x, y, z);
            var p = b.Body.TransformPoint(local);
            bool inPlow = false, bad = false;
            float near = float.MaxValue;
            foreach (var c in nonArm) {
                if (Inside(c, p)) { if (c == plow) inPlow = true; else { bad = true; break; } }
                else near = Mathf.Min(near, (Physics.ClosestPoint(p, c, c.transform.position, c.transform.rotation) - p).magnitude);
            }
            if (bad) continue;
            if (!inPlow && near > SensorRadius) continue;            // must be mounted on something
            if (arm.Any(c => Inside(c, p))) continue;
            bool hit = false;
            foreach (var d in wide) if (FirstHit(all, p, d, WideDist, out _) != null) { hit = true; break; }
            if (!hit) foreach (var d in lng) if (FirstHit(all, p, d, LongDist, out _) != null) { hit = true; break; }
            if (!hit) foreach (var d in ButtTargets(b, p)) if (FirstHit(all, p, d, 3f, out _) != null) { hit = true; break; }
            if (hit) continue;
            survivors.Add(new SensorCand { P = local, InPlow = inPlow });
        }
        // rest states: the arm lies forward over the front
        foreach (float a in RestStates) {
            SetArm(b, a);
            foreach (var s in survivors) {
                var p = b.Body.TransformPoint(s.P);
                if (arm.Any(c => Inside(c, p))) { s.RestHits += 100; continue; }
                foreach (var d in wide) if (arm.Contains(FirstHit(all, p, d, WideDist, out _) ?? b.BodyCol)) s.RestHits++;
                foreach (var d in lng) if (arm.Contains(FirstHit(all, p, d, LongDist, out _) ?? b.BodyCol)) s.RestHits++;
            }
        }
        SetArm(b, 0f);
        foreach (var s in survivors)
            s.Score = s.RestHits * 10f + Mathf.Abs(s.P.y - 0.08f) * 100f + Mathf.Abs(s.P.x) * 50f + Mathf.Max(0f, s.P.z) * 5f;
        var best = survivors.OrderBy(s => s.Score).FirstOrDefault();
        if (best == null) {
            Log($"!! Sensors: none of {total} candidate points is mounted and free of own-collider hits; placed at the ReferenceBot spot.");
            best = new SensorCand { P = new Vector3(0f, 0.075f, 0.152f) };
        }
        b.Wide.localPosition = b.Long.localPosition = b.Butt.localPosition = best.P;
        b.Wide.localRotation = b.Long.localRotation = Quaternion.identity;
        Sync();
        Log($"Sensors: ProximityRays Wide + Long + ButtSensorReciever at body-space {V(best.P)} {(best.InPlow ? "(embedded in the front plow hull like ReferenceBot: rays start inside it, so it is never self-hit)" : "(sphere touching the hull)")}; " +
            $"{survivors.Count} of {total} grid points had zero own hits with the arm raised; chosen one has {best.RestHits} arm hits summed over rest states {string.Join("/", RestStates)}°.");
    }

    // ================================================================== CAMERA
    class ViewProxy { public Renderer Src; public bool IsArm; public MeshCollider Col; public Mesh Mesh; }

    static List<ViewProxy> MakeViewProxies(Bot b, List<Object> temps) {
        var list = new List<ViewProxy>();
        foreach (var r in b.Go.GetComponentsInChildren<Renderer>(true)) {
            if (r.gameObject.layer != ViewLayer || !r.enabled || !r.gameObject.activeInHierarchy) continue;
            var mf = r.GetComponent<MeshFilter>();
            if (mf == null || mf.sharedMesh == null) continue;
            var go = new GameObject("OurTeamBuilder_tmp_view_" + r.name);
            SceneManager.MoveGameObjectToScene(go, b.Go.scene);
            go.hideFlags = HideFlags.HideAndDontSave;
            var p = new ViewProxy { Src = r, IsArm = b.Arm != null && r.transform.IsChildOf(b.Arm), Col = go.AddComponent<MeshCollider>(), Mesh = new Mesh() };
            p.Mesh.hideFlags = HideFlags.HideAndDontSave;
            temps.Add(go); temps.Add(p.Mesh);
            Bake(p);
            list.Add(p);
        }
        return list;
    }

    static readonly Dictionary<Mesh, int[]> TriCache = new Dictionary<Mesh, int[]>();

    static void Bake(ViewProxy p) {
        var src = p.Src.GetComponent<MeshFilter>().sharedMesh;
        var m = p.Src.transform.localToWorldMatrix;
        var vs = Verts(src);
        var w = new Vector3[vs.Length];
        for (int i = 0; i < vs.Length; i++) w[i] = m.MultiplyPoint3x4(vs[i]);
        if (!TriCache.TryGetValue(src, out var tris)) TriCache[src] = tris = src.triangles;
        var t = (int[])tris.Clone();
        if (m.determinant < 0f) for (int i = 0; i < t.Length; i += 3) { int k = t[i + 1]; t[i + 1] = t[i + 2]; t[i + 2] = k; }
        p.Mesh.Clear();
        if (w.Length > 65000) p.Mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
        p.Mesh.vertices = w;
        p.Mesh.triangles = t;
        p.Mesh.RecalculateBounds();
        p.Col.enabled = false;
        p.Col.convex = false;
        p.Col.sharedMesh = null;
        p.Col.sharedMesh = p.Mesh;
        p.Col.enabled = true;
    }

    static void Rebake(List<ViewProxy> proxies, bool armOnly) {
        foreach (var p in proxies) if (!armOnly || p.IsArm) Bake(p);
        Sync();
    }

    /// Ray-cast "render" of the 90° (vertical, aspect 1) camera: number of n×n pixels that show one of the given proxies.
    static int Pixels(Vector3 pos, Quaternion rot, int n, IEnumerable<ViewProxy> proxies, float fovDeg = 90f, float near = 0.01f) {
        var cols = proxies.Select(p => p.Col).ToList();
        float t = Mathf.Tan(0.5f * fovDeg * Mathf.Deg2Rad);
        int count = 0;
        for (int j = 0; j < n; j++)
        for (int i = 0; i < n; i++) {
            var d = new Vector3(((i + 0.5f) / n * 2f - 1f) * t, ((j + 0.5f) / n * 2f - 1f) * t, 1f);
            float len = d.magnitude;
            var ray = new Ray(pos, rot * (d / len));
            foreach (var c in cols)
                if (c.Raycast(ray, out var h, 10f) && h.distance > near * len) { count++; break; }
        }
        return count;
    }

    class CamCand { public Vector3 P; public float Pitch; public int Rest; public float Score; }

    static void PlaceCamera(Bot b, List<Object> temps) {
        if (b.Cam == null) { Log("!! Camera: no RobotCamera-tagged camera in the template."); return; }
        var cam = b.Cam.GetComponent<Camera>();
        SetArm(b, 0f);
        var proxies = MakeViewProxies(b, temps);
        var nonArm = proxies.Where(p => !p.IsArm).ToList();
        var armP = proxies.Where(p => p.IsArm).ToList();
        var solids = OwnRayColliders(b, true).Where(c => !c.isTrigger).ToList();

        // Mount the camera over the robot's own footprint: x/z inside the AABB of the body, battery, wheels and bumpers
        // (the resting arm does not count, so the camera never hangs out in front of the plow); height up to the raised arm top.
        SetArm(b, 0f);
        var env = new Bounds(RBounds(b.Root, b.BodyCol).center, Vector3.zero);
        foreach (var c in solids.Where(c => !b.IsArm(c) && !b.IsSensor(c))) { var bb = RBounds(b.Root, c); env.Encapsulate(bb.min); env.Encapsulate(bb.max); }
        float armTop = solids.Where(b.IsArm).Select(c => RBounds(b.Root, c).max.y).DefaultIfEmpty(env.max.y).Max();
        env.Encapsulate(new Vector3(env.center.x, Mathf.Max(env.max.y, armTop), env.center.z));

        bool Clear(Vector3 world, float minDist) {
            foreach (var c in solids) {
                if (Inside(c, world)) return false;
                if ((Physics.ClosestPoint(world, c, c.transform.position, c.transform.rotation) - world).magnitude < minDist) return false;
            }
            return true;
        }

        var survivors = new List<CamCand>();
        int total = 0;
        float[] pitches = { -10f, -5f, 0f, 5f, 10f, 15f, 20f, 25f, 30f, 35f };
        for (float y = 0.08f; y <= 0.5201f; y += 0.02f)
        for (float z = -0.20f; z <= 0.4001f; z += 0.02f) {
            var local = new Vector3(0f, y, z);
            if (!env.Contains(local)) continue;
            var world = b.Root.TransformPoint(local);
            SetArm(b, 0f);
            if (!Clear(world, 0.02f)) continue;
            bool clearRest = true;
            foreach (float a in RestStates) { SetArm(b, a); if (!Clear(world, 0.02f)) { clearRest = false; break; } }
            SetArm(b, 0f);
            if (!clearRest) continue;
            foreach (float pitch in pitches) {
                total++;
                var rot = b.Root.rotation * Quaternion.Euler(pitch, 0f, 0f);
                if (Pixels(world, rot, 8, nonArm) > 0) continue;
                if (Pixels(world, rot, 16, proxies) > 0) continue;
                survivors.Add(new CamCand { P = local, Pitch = pitch });
            }
        }
        foreach (float a in RestStates) {
            SetArm(b, a); Rebake(proxies, true);
            foreach (var s in survivors) s.Rest += Pixels(b.Root.TransformPoint(s.P), b.Root.rotation * Quaternion.Euler(s.Pitch, 0f, 0f), 16, armP);
        }
        SetArm(b, 0f); Rebake(proxies, true);
        foreach (var s in survivors) s.Score = s.Rest + 2f * Mathf.Abs(s.Pitch - 10f) + s.P.y * 20f;

        CamCand best = null;
        string detail = "";
        foreach (var s in survivors.OrderBy(s => s.Score).Take(40)) {
            var world = b.Root.TransformPoint(s.P);
            var rot = b.Root.rotation * Quaternion.Euler(s.Pitch, 0f, 0f);
            if (Pixels(world, rot, CamSize, proxies) > 0 || Pixels(world, rot, CamSize, nonArm) > 0) continue;
            var rest = new List<string>();
            foreach (float a in RestStates) { SetArm(b, a); Rebake(proxies, true); rest.Add($"{a}°: {Pixels(world, rot, CamSize, armP)}"); }
            SetArm(b, 0f); Rebake(proxies, true);
            best = s;
            detail = string.Join(", ", rest);
            break;
        }
        if (best == null) {
            Log($"!! Camera: no pose of {total} keeps own parts out of the 90° view with the arm raised; kept the template pose at x = 0.");
            best = new CamCand { P = new Vector3(0f, b.Cam.localPosition.y, b.Cam.localPosition.z), Pitch = 0f };
        }
        b.Cam.localPosition = best.P;
        b.Cam.localRotation = Quaternion.Euler(best.Pitch, 0f, 0f);
        cam.cullingMask = VisionLayers.AgentCameraMask;
        Sync();
        Log($"Camera: local {V(best.P)}, pitch {best.Pitch}° down, fov {cam.fieldOfView}, cullingMask = RobotView only; mount envelope x/z over the body+wheels+bumpers footprint " +
            $"z {env.min.z:0.###}..{env.max.z:0.###}, y up to the raised arm top {env.max.y:0.###}. {survivors.Count} of {total} poses show no own pixel with the arm raised; " +
            $"chosen one at 32×32: 0 own pixels raised, 0 body/bumper/wheel pixels in every state; own arm pixels at rest {detail} (of {CamSize * CamSize}).");
    }

    // ================================================================== AGENT SETTINGS
    static void ConfigureAgent(Bot b, ModelAsset model) {
        var bp = b.Go.GetComponent<BehaviorParameters>();
        var so = new SerializedObject(bp);
        so.FindProperty("m_BehaviorName").stringValue = "RobotAgent";
        so.FindProperty("m_BrainParameters.VectorObservationSize").intValue = VectorObs;
        so.FindProperty("m_BrainParameters.NumStackedVectorObservations").intValue = StackedVectors;
        so.FindProperty("m_Model").objectReferenceValue = model;
        so.ApplyModifiedPropertiesWithoutUndo();

        var dr = b.Go.GetComponent<DecisionRequester>();
        so = new SerializedObject(dr);
        so.FindProperty("DecisionPeriod").intValue = DecisionPeriod;
        so.FindProperty("TakeActionsBetweenDecisions").boolValue = true;
        so.ApplyModifiedPropertiesWithoutUndo();

        var cs = b.Go.GetComponent<CameraSensorComponent>();
        so = new SerializedObject(cs);
        so.FindProperty("m_Width").intValue = CamSize;
        so.FindProperty("m_Height").intValue = CamSize;
        so.FindProperty("m_Grayscale").boolValue = false;
        so.FindProperty("m_ObservationStacks").intValue = CamStacks;
        var camProp = so.FindProperty("m_Camera");
        if (camProp.objectReferenceValue == null && b.Cam != null) camProp.objectReferenceValue = b.Cam.GetComponent<Camera>();
        so.ApplyModifiedPropertiesWithoutUndo();

        SensorComponent Find(Transform part, SensorComponent.SensorType type) =>
            part == null ? null : part.GetComponentsInChildren<SensorComponent>(true).FirstOrDefault(s => s.GetSensorType == type && PartCatalog.PartRootOf(s.transform) == part);
        var list = new[] {
            Find(b.Wide, SensorComponent.SensorType.Proximity), Find(b.Wide, SensorComponent.SensorType.Rayinfo),
            Find(b.Long, SensorComponent.SensorType.Proximity), Find(b.Long, SensorComponent.SensorType.Rayinfo),
            Find(b.Butt, SensorComponent.SensorType.ButtSensor),
            Find(b.Body, SensorComponent.SensorType.VelocityForwards),
            Find(b.Arm, SensorComponent.SensorType.Angle),
        };
        var agent = b.Go.GetComponent<RobotAgent>();
        so = new SerializedObject(agent);
        var arr = so.FindProperty("sensors");
        arr.arraySize = list.Length;
        for (int i = 0; i < list.Length; i++) arr.GetArrayElementAtIndex(i).objectReferenceValue = list[i];
        so.ApplyModifiedPropertiesWithoutUndo();
        string[] names = { "Wide Proximity", "Wide Rayinfo", "Long Proximity", "Long Rayinfo", "ButtSensor", "Body VelocityForwards", "Arm Angle" };
        Log($"Agent: BehaviorName RobotAgent, VectorObservationSize {VectorObs}, StackedVectors {StackedVectors}, model {(model ? model.name : "none")}; " +
            $"DecisionPeriod {DecisionPeriod} (+actions between); CameraSensor {CamSize}x{CamSize} RGB, stacks {CamStacks}. " +
            $"RobotAgent.sensors = [{string.Join(", ", names.Select((n, i) => n + (list[i] != null ? "" : " MISSING")))}].");
    }

    // ================================================================== AUDIT
    static void Audit(Bot b, string prefix) {
        Sync();
        var lines = new List<string>();
        // exposure
        foreach (float a in new[] { 0f, 45f, 90f }) {
            SetArm(b, a);
            bool body = Exposed(b, "body", out string bs), bat = Exposed(b, "battery", out string ts);
            lines.Add($"exposure arm {a}°: body {(body ? "OK via " + bs : "COVERED")}, battery {(bat ? "OK via " + ts : "COVERED")}");
        }
        SetArm(b, 0f);
        lines.Add("exposure body first hits: " + ExposureHits(b, "body"));
        lines.Add($"poses (robot space): root {V(b.Root.position)} rot {V(b.Root.eulerAngles)}; battery centre {V(b.Root.InverseTransformPoint(b.BatteryCol.bounds.center))}; body centre {V(b.Root.InverseTransformPoint(b.BodyCol.bounds.center))}; " +
                  $"wide {(b.Wide ? V(b.Root.InverseTransformPoint(b.Wide.position)) : "-")}, long {(b.Long ? V(b.Root.InverseTransformPoint(b.Long.position)) : "-")}, butt {(b.Butt ? V(b.Root.InverseTransformPoint(b.Butt.position)) : "-")}; arm {(b.Arm ? V(b.Root.InverseTransformPoint(b.Arm.position)) : "-")}");
        // attachment and overlaps
        if (b.ArmBase != null) lines.Add($"armbase->body {Mm(PenToBody(b, b.ArmBase))}, weapon->armbase {Mm(Pen(b.Weapon, b.ArmBase))}");
        foreach (var (w, i) in b.WheelCols.Select((w, i) => (w, i)))
            lines.Add($"wheel {i}: ->body {Mm(PenToBody(b, w))}, ->bumpers [{string.Join(", ", b.BumperCols.Select(c => Mm(Pen(w, c))))}]");
        foreach (var c in b.BumperCols) {
            var bb = RBounds(b.Root, c);
            lines.Add($"{c.transform.parent.name}: ->body {Mm(PenToBody(b, c))}, AABB min{V(bb.min)} max{V(bb.max)}");
        }
        // proximity + butt rays (all own colliders, including the sensor spheres; origin-inside colliders are skipped like Physics.Raycast)
        var all = OwnRayColliders(b, true);
        foreach (var (s, dirs, dist, label) in new[] { (b.Wide, RayDirs(b.Root, WideAngle), WideDist, "Wide"), (b.Long, RayDirs(b.Root, LongAngle), LongDist, "Long") }) {
            if (s == null) { lines.Add($"{label} sensor missing"); continue; }
            var parts = new List<string>();
            foreach (float a in AllStates) {
                SetArm(b, a);
                int armHits = 0, other = 0; var names = new HashSet<string>();
                foreach (var d in dirs) {
                    var h = FirstHit(all, s.position, d, dist, out _);
                    if (h == null) continue;
                    if (b.IsArm(h)) armHits++; else { other++; names.Add(h.name); }
                }
                parts.Add($"{a}°: arm {armHits}, other {other}{(names.Count > 0 ? " (" + string.Join(",", names) + ")" : "")}");
            }
            lines.Add($"{label} rays self-hits of 7 — {string.Join("; ", parts)}");
        }
        SetArm(b, 0f);
        if (b.Butt != null) {
            int blocked = ButtTargets(b, b.Butt.position).Count(d => FirstHit(all.Where(c => !c.isTrigger).ToList(), b.Butt.position, d, 3f, out _) != null);
            lines.Add($"ButtSensor lines of sight ahead (±60°, arm raised) blocked by own parts: {blocked} of 9");
        }
        // camera
        if (b.Cam != null) {
            var temps = new List<Object>();
            try {
                var proxies = MakeViewProxies(b, temps);
                var parts = new List<string>();
                foreach (float a in AllStates) {
                    SetArm(b, a); Rebake(proxies, true);
                    parts.Add($"{a}°: own {Pixels(b.Cam.position, b.Cam.rotation, CamSize, proxies)} (non-arm {Pixels(b.Cam.position, b.Cam.rotation, CamSize, proxies.Where(p => !p.IsArm))})");
                }
                var cam = b.Cam.GetComponent<Camera>();
                lines.Add($"camera at {V(b.Root.InverseTransformPoint(b.Cam.position))} pitch {b.Cam.localEulerAngles.x:0.#}°, mask {(cam.cullingMask == VisionLayers.AgentCameraMask ? "RobotView only" : cam.cullingMask.ToString())}, own pixels of {CamSize * CamSize} — {string.Join("; ", parts)}");
            } finally {
                foreach (var t in temps) if (t != null) Object.DestroyImmediate(t);
                SetArm(b, 0f);
            }
        }
        foreach (var l in lines) Log(prefix + l);
    }

    // ================================================================== MODEL
    static ModelAsset FindMatchingModel(out string note) {
        var guids = AssetDatabase.FindAssets("t:ModelAsset", new[] { ModelsDir });
        var seen = new List<string>();
        foreach (var g in guids) {
            string path = AssetDatabase.GUIDToAssetPath(g);
            var asset = AssetDatabase.LoadAssetAtPath<ModelAsset>(path);
            if (asset == null) continue;
            try {
                var m = ModelLoader.Load(asset);
                var shapes = m.inputs.Select(x => x.shape.ToString()).ToList();
                var dims = shapes.Select(s => Regex.Matches(s, @"(?<![A-Za-z_\d])\d+").Cast<Match>().Select(x => int.Parse(x.Value)).ToList()).ToList();
                bool vec = dims.Any(d => d.Count > 0 && d.Last() == VectorObs * StackedVectors);
                bool cam = dims.Any(d => d.Count(x => x == CamSize) >= 2 && d.Contains(3 * CamStacks));
                seen.Add($"{path} inputs [{string.Join(" ", m.inputs.Select(x => x.name + x.shape))}]");
                if (vec && cam) {
                    note = $"matching model {path} (vector {VectorObs * StackedVectors}, camera {CamSize}x{CamSize}x{3 * CamStacks}).";
                    return asset;
                }
            } catch (Exception e) { seen.Add($"{path}: could not load ({e.Message})"); }
        }
        note = $"no .onnx under {ModelsDir} matches vector {VectorObs}x{StackedVectors}={VectorObs * StackedVectors} + camera {CamSize}x{CamSize}x{3 * CamStacks}; model left empty, " +
               "so 'No trained model assigned' is the one expected validator error until a model is trained for this setup.\n  checked: " + string.Join("\n  checked: ", seen);
        return null;
    }

    // ================================================================== HELPERS
    static ValidationRules LoadRules() {
        var rules = AssetDatabase.LoadAssetAtPath<ValidationRules>(RulesPath);
        if (rules == null) throw new Exception("ValidationRules not found at " + RulesPath);
        return rules;
    }

    static Transform Inst(GameObject prefab, Transform parent, string name) {
        var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent);
        go.name = name;
        go.transform.localPosition = Vector3.zero;
        go.transform.localRotation = Quaternion.identity; // keep the prefab's own root scale (sensors are 0.01)
        return go.transform;
    }

    static void SetEnum(Object o, string prop, int index) {
        var so = new SerializedObject(o);
        so.FindProperty(prop).enumValueIndex = index;
        so.ApplyModifiedPropertiesWithoutUndo();
    }

    static MeshCollider ZoneCol(Transform part, string keyword) =>
        PartCatalog.OwnColliders(part).OfType<MeshCollider>().FirstOrDefault(c => PartCatalog.ZoneKeyword(c.name) == keyword);

    static Vector3 ColLs(GameObject prefab, string colName) =>
        prefab.GetComponentsInChildren<Collider>(true).First(c => c.name == colName).transform.localScale;

    /// The agent-view copy of a collider: same mesh, else the "<name> (1)" copy (wheels use another view mesh).
    static Transform ViewOf(Transform part, Collider col) {
        var mesh = col is MeshCollider mc ? mc.sharedMesh : null;
        var views = PartCatalog.OwnViews(part, ViewLayer).ToList();
        var r = views.FirstOrDefault(v => v.GetComponent<MeshFilter>() != null && v.GetComponent<MeshFilter>().sharedMesh == mesh);
        if (r == null) r = views.FirstOrDefault(v => v.name == col.name + " (1)");
        return r != null ? r.transform : null;
    }

    static void SetLocal(Transform part, Collider col, Vector3 lp, Quaternion lr, Vector3 ls) {
        var t = col.transform;
        t.localPosition = lp; t.localRotation = lr; t.localScale = ls;
        var v = ViewOf(part, col);
        if (v != null) { v.localPosition = lp; v.localRotation = lr; v.localScale = ls; }
    }

    static void ScaleCollider(Transform part, Collider col, Vector3 ls) {
        var t = col.transform;
        SetLocal(part, col, t.localPosition, t.localRotation, ls);
    }

    static void SetArm(Bot b, float deg) {
        if (b.Arm != null) b.Arm.localRotation = Quaternion.Euler(deg, 0f, 0f);
        Resync(b);
    }

    /// Preview scenes (NewPreviewScene / LoadPrefabContents) own a separate physics scene that Physics.SyncTransforms()
    /// does not update: a collider keeps the pose it had when it was enabled, so Collider.Raycast and Collider.bounds go
    /// stale after a Transform edit. Re-enabling every collider re-registers its current pose. Queries that take an
    /// explicit pose (ComputePenetration, ClosestPoint) do not need this.
    static float MaxActorDrift;

    static void Resync(Bot b) {
        foreach (var rb in b.Go.GetComponentsInChildren<Rigidbody>(true)) {
            MaxActorDrift = Mathf.Max(MaxActorDrift, (rb.position - rb.transform.position).magnitude);
            rb.position = rb.transform.position;
            rb.rotation = rb.transform.rotation;
        }
        foreach (var c in b.Go.GetComponentsInChildren<Collider>(true)) {
            if (!c.enabled || c is WheelCollider) continue;
            c.enabled = false;
            c.enabled = true;
        }
        Sync();
    }

    static float Pen(Collider a, Collider b) => Pen(a, b, out _);

    static float Pen(Collider a, Collider b, out Vector3 dir) {
        dir = Vector3.zero;
        if (a == null || b == null || !a.enabled || !b.enabled) return 0f;
        return Physics.ComputePenetration(a, a.transform.position, a.transform.rotation, b, b.transform.position, b.transform.rotation, out dir, out float d) ? d : 0f;
    }

    static float PenToBody(Bot b, Collider c) => b.BodySolids.Max(x => Pen(c, x));

    static readonly Dictionary<Mesh, Vector3[]> VertCache = new Dictionary<Mesh, Vector3[]>();
    static Vector3[] Verts(Mesh m) {
        if (!VertCache.TryGetValue(m, out var v)) VertCache[m] = v = m.vertices;
        return v;
    }

    /// Exact AABB of a collider in the space of `space` (mesh vertices for mesh colliders).
    static Bounds RBoundsIn(Transform space, Collider c) {
        var w2l = space.worldToLocalMatrix;
        if (c is MeshCollider mc && mc.sharedMesh != null) {
            var m = w2l * c.transform.localToWorldMatrix;
            var vs = Verts(mc.sharedMesh);
            var b = new Bounds(m.MultiplyPoint3x4(vs[0]), Vector3.zero);
            for (int i = 1; i < vs.Length; i++) b.Encapsulate(m.MultiplyPoint3x4(vs[i]));
            return b;
        }
        var wb = c.bounds;
        var r = new Bounds(w2l.MultiplyPoint3x4(wb.center), Vector3.zero);
        for (int i = 0; i < 8; i++) {
            var corner = wb.center + Vector3.Scale(wb.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
            r.Encapsulate(w2l.MultiplyPoint3x4(corner));
        }
        return r;
    }

    static Bounds RBounds(Transform root, Collider c) => RBoundsIn(root, c);

    static void RecordAll(GameObject root) {
        foreach (var t in root.GetComponentsInChildren<Transform>(true)) {
            if (!PrefabUtility.IsPartOfPrefabInstance(t)) continue;
            PrefabUtility.RecordPrefabInstancePropertyModifications(t);
            PrefabUtility.RecordPrefabInstancePropertyModifications(t.gameObject);
            foreach (var c in t.GetComponents<Component>()) if (c != null && !(c is Transform)) PrefabUtility.RecordPrefabInstancePropertyModifications(c);
        }
    }

    static void WriteReport(string file, string text) {
        string dir = Path.Combine(Directory.GetCurrentDirectory(), "Logs");
        Directory.CreateDirectory(dir);
        string path = Path.Combine(dir, file);
        File.WriteAllText(path, text);
        Debug.Log($"[OurTeamBuilder] report written to {path}\n{(text.Length > 14000 ? text.Substring(0, 14000) + "\n…(truncated, see file)" : text)}");
    }
}

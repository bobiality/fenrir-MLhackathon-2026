// OurTeamAxeFix — surgical re-pose of ONLY arm_weapon_shape (+ its exact RobotView copy) on Bot_v1_TriShield.
// Camera, ButtMarker, sensors, body, battery, wheels, bumpers and the arm root/armbase are NOT touched. Adds no component.
// Goal (robot space, HingeJoint at 70° = spring targetPosition, also checked at 65°):
//   * every weapon point with z < ZoneEnd (enemy front plow zone) stays above y 0.165 (blade passes OVER the plow),
//   * the edge comes down at z 0.58..0.72 with its lowest point there at y 0.08..0.16 (roof / battery height),
//   * nothing of the arm below y 0.02 (floor), weapon->armbase >= 2 mm,
//   * at 0/45/70/90°: 0 own Wide/Long/Butt ray hits, body + battery pass the 7-ray exposure, 0 own pixels at 0°.
// Then: Team1 copy (TeamId 1), finalists in Assets/_EvalTemp/Finalists (+ InferenceOnly boss), official RobotCheck.
// Batch: Unity -batchmode -quit -projectPath <p> -executeMethod OurTeamBuilder.BatchAxeFix -logFile <f>

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using AIJam.Validation;
using Turnaj;
using Unity.InferenceEngine;
using Unity.MLAgents.Policies;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

public static partial class OurTeamBuilder {
    const float ZoneEnd = 0.57f, ZoneMinY = 0.165f, TipZMin = 0.58f, TipZMax = 0.72f, TipYMin = 0.08f, TipYMax = 0.16f, FloorY = 0.02f;
    const string FinDir = "Assets/_EvalTemp/Finalists";
    const string EvalModels = "Assets/_EvalTemp/Models";
    static readonly string[] FinalistNames = { "gm2_20M", "ppo2070_26.5M", "gm1_20M" };
    public const string BossPath = FinDir + "/Boss_gm2_20M_InferenceOnly.prefab";

    class AxeCand { public float Yaw, Pitch; public Vector3 Lp; public float TipZ, TipY, ZoneMin65, ZoneMin70, Floor, Pen, Score; }

    public static void BatchAxeFix() {
        R = new StringBuilder();
        bool ok = false;
        try { ok = AxeFixAll(); } catch (Exception e) { Log("!! crashed: " + e); Debug.LogException(e); }
        finally {
            Log(ok ? "AXEFIX OK" : "AXEFIX FAILED");
            WriteReport("OurTeamAxeFix_report.txt", R.ToString());
            if (Application.isBatchMode) EditorApplication.Exit(ok ? 0 : 1);
        }
    }

    static bool AxeFixAll() {
        var rules = LoadRules();
        var root = PrefabUtility.LoadPrefabContents(TriPath);
        bool fixedOk;
        try {
            Sync();
            var b = Bind(root);
            var wt = b.Weapon.transform;
            Log($"Weapon before: lp {V(wt.localPosition)} le {V(wt.localEulerAngles)} ls {V(wt.localScale)}; parent '{wt.parent.name}'; arm root lp {V(b.Arm.localPosition)}");
            LogTip(b, "before");
            Audit(b, "  [before] ");
            fixedOk = SearchAxe(b);
            if (fixedOk) {
                SetArm(b, 0f);
                var v = ViewOf(b.Arm, b.Weapon);
                float off = v ? (v.localPosition - wt.localPosition).magnitude : -1f, ang = v ? Quaternion.Angle(v.localRotation, wt.localRotation) : -1f;
                Log($"View copy: {(v ? v.name : "MISSING")} offset {off * 1000f:0.###} mm, angle {ang:0.###}°, scale diff {(v ? (v.localScale - wt.localScale).magnitude : -1f):0.#####}");
                if (v == null || off >= 0.0005f || ang >= 0.1f) { Log("!! view copy mismatch"); fixedOk = false; }
                LogTip(b, "after");
                Audit(b, "  [after] ");
                var pre = RobotValidator.Validate(root, rules);
                Log(Findings.Report("in-memory RobotValidator", pre));
                if (fixedOk) {
                    SetArm(b, 0f);
                    PrefabUtility.SaveAsPrefabAsset(root, TriPath, out bool saved);
                    Log(saved ? "Saved " + TriPath : "!! save failed");
                    fixedOk &= saved;
                }
            }
        } finally { PrefabUtility.UnloadPrefabContents(root); }
        if (!fixedOk) return false;
        AssetDatabase.SaveAssets();

        MakeTeam1();
        bool ok = ValidateOne(TriPath, rules) & ValidateOne(Tri1Path, rules);
        ok &= MakeFinalists(rules);
        AssetDatabase.SaveAssets();
        return ok;
    }

    static int ButtBlocked(Bot b, List<Collider> all, out string who) {
        var solids = all.Where(c => !c.isTrigger).ToList();
        var names = new HashSet<string>();
        int n = 0;
        foreach (var d in ButtTargets(b, b.Butt.position)) { var h = FirstHit(solids, b.Butt.position, d, 3f, out _); if (h != null) { n++; names.Add(h.name); } }
        who = string.Join(",", names);
        return n;
    }

    static void LogTip(Bot b, string label) {
        var allc = OwnRayColliders(b, true);
        foreach (float a in new[] { 0f, 45f, 70f, 90f }) { SetArm(b, a); int n = ButtBlocked(b, allc, out string who); Log($"  [{label}] Butt LOS at {a}°: {n} of 9 blocked {(n > 0 ? "by " + who : "")}"); }
        foreach (float a in new[] { 0f, 45f, 65f, 70f, 90f }) {
            SetArm(b, a);
            var m = b.Root.worldToLocalMatrix * b.Weapon.transform.localToWorldMatrix;
            var vs = Verts(b.Weapon.sharedMesh).Select(x => m.MultiplyPoint3x4(x)).ToList();
            var front = vs.OrderByDescending(x => x.z).First();
            var low = vs.OrderBy(x => x.y).First();
            float zoneMin = vs.Where(x => x.z < ZoneEnd).Select(x => x.y).DefaultIfEmpty(9f).Min();
            Log($"  [{label}] arm {a}°: weapon max-z point {V(front)}, lowest point {V(low)}, min y in plow zone (z<{ZoneEnd}) {zoneMin:0.###}");
        }
        SetArm(b, 0f);
    }

    static bool SearchAxe(Bot b) {
        var wt = b.Weapon.transform;
        Vector3 lp0 = wt.localPosition, ls0 = wt.localScale; Quaternion lr0 = wt.localRotation;
        var mesh = Verts(b.Weapon.sharedMesh).Distinct().ToArray();
        Matrix4x4 armFromParent = b.Arm.worldToLocalMatrix * wt.parent.localToWorldMatrix;
        float[] angles = { 65f, 70f };
        var robotFromArm = new Matrix4x4[2];
        for (int k = 0; k < 2; k++) { SetArm(b, angles[k]); robotFromArm[k] = b.Root.worldToLocalMatrix * b.Arm.localToWorldMatrix; }
        SetArm(b, 0f);
        // floor check of the (unchanged) armbase
        for (int k = 0; k < 2; k++) {
            var m = robotFromArm[k] * (b.Arm.worldToLocalMatrix * b.ArmBase.transform.localToWorldMatrix);
            float minY = Verts(b.ArmBase.sharedMesh).Min(x => m.MultiplyPoint3x4(x).y);
            Log($"Armbase lowest point at {angles[k]}°: y {minY:0.###}");
        }

        var cands = new List<AxeCand>();
        long tested = 0;
        var basev = new Vector3[2][];
        var mc = b.Weapon.sharedMesh.bounds.center;
        var parentFromArm = armFromParent.inverse;
        foreach (float yaw in new[] { 0f, 90f, 180f, 270f })
        for (float pitch = -180f; pitch < 180f; pitch += 5f) {
            var lr = Quaternion.Euler(pitch, yaw, 0f) * lr0;
            var centreOff = lr * Vector3.Scale(ls0, mc);
            var rs = Matrix4x4.TRS(Vector3.zero, lr, ls0);
            for (int k = 0; k < 2; k++) {
                var lin = robotFromArm[k] * armFromParent * rs; // linear part only (translation zero)
                basev[k] = mesh.Select(x => lin.MultiplyVector(x)).ToArray();
            }
            for (float y = 0.15f; y <= 0.7001f; y += 0.005f)
            for (float z = -0.30f; z <= 0.4001f; z += 0.005f) {
                tested++;
                var lp = parentFromArm.MultiplyPoint3x4(new Vector3(0f, y, z)) - centreOff; // weapon mesh centre at arm-space (0, y, z)
                var a70 = robotFromArm[1].MultiplyPoint3x4(armFromParent.MultiplyPoint3x4(lp));
                var v70 = basev[1];
                // quick bounds at 70°
                float maxZ = float.MinValue, floor = float.MaxValue, zoneMin = float.MaxValue, tipY = float.MaxValue;
                for (int i = 0; i < v70.Length; i++) {
                    var p = v70[i] + a70;
                    if (p.z > maxZ) maxZ = p.z;
                    if (p.y < floor) floor = p.y;
                    if (p.z < ZoneEnd) { if (p.y < zoneMin) zoneMin = p.y; }
                    else if (p.y < tipY) tipY = p.y;
                }
                if (maxZ < TipZMin || maxZ > TipZMax || floor < FloorY || zoneMin <= ZoneMinY || tipY < TipYMin || tipY > TipYMax) continue;
                zoneMin = Mathf.Min(zoneMin, CrossMin(v70, a70));
                if (zoneMin <= ZoneMinY) continue;
                var a65 = robotFromArm[0].MultiplyPoint3x4(armFromParent.MultiplyPoint3x4(lp));
                var v65 = basev[0];
                float floor65 = float.MaxValue, zone65 = float.MaxValue;
                for (int i = 0; i < v65.Length; i++) {
                    var p = v65[i] + a65;
                    if (p.y < floor65) floor65 = p.y;
                    if (p.z < ZoneEnd && p.y < zone65) zone65 = p.y;
                }
                if (floor65 < FloorY || zone65 <= ZoneMinY) continue;
                zone65 = Mathf.Min(zone65, CrossMin(v65, a65));
                if (zone65 <= ZoneMinY) continue;
                cands.Add(new AxeCand { Yaw = yaw, Pitch = pitch, Lp = lp, TipZ = maxZ, TipY = tipY, ZoneMin65 = zone65, ZoneMin70 = zoneMin, Floor = Mathf.Min(floor, floor65) });
            }
        }
        Log($"Axe search: {tested} weapon poses, {cands.Count} pass the 65/70° geometry (plow zone, tip window, floor).");
        if (cands.Count == 0) return false;

        // attachment: weapon -> armbase 2..10 mm (exact ComputePenetration on the real transforms)
        var withPen = new List<AxeCand>();
        foreach (var c in cands.OrderBy(c => Mathf.Abs(c.TipZ - 0.65f) + Mathf.Abs(c.TipY - 0.12f) - 0.5f * Mathf.Min(c.ZoneMin65, c.ZoneMin70)).Take(60000)) {
            wt.localPosition = c.Lp; wt.localRotation = Quaternion.Euler(c.Pitch, c.Yaw, 0f) * lr0;
            c.Pen = Pen(b.Weapon, b.ArmBase);
            if (c.Pen < MinPen || c.Pen > 0.010f) continue;
            c.Score = 2f * Mathf.Abs(c.TipZ - 0.65f) + 2f * Mathf.Abs(c.TipY - 0.12f) - 1f * Mathf.Min(0.06f, Mathf.Min(c.ZoneMin65, c.ZoneMin70) - ZoneMinY)
                      + 10f * Mathf.Abs(c.Pen - 0.004f) + 0.05f * (c.Lp - lp0).magnitude;
            withPen.Add(c);
        }
        Log($"  {withPen.Count} of them grip the armbase by 2-10 mm.");

        // full audit of the best ones
        var temps = new List<Object>();
        try {
            int tried = 0;
            foreach (var c in withPen.OrderBy(c => c.Score).Take(200)) {
                tried++;
                SetLocal(b.Arm, b.Weapon, c.Lp, Quaternion.Euler(c.Pitch, c.Yaw, 0f) * lr0, ls0);
                SetArm(b, 0f);
                if (!AxeFullCheck(b, temps, out string why)) { if (tried <= 25) Log($"  reject #{tried} yaw {c.Yaw} pitch {c.Pitch} lp {V(c.Lp)}: {why}"); continue; }
                Log($"Axe CHOSEN (#{tried}): weapon lp {V(c.Lp)} rot = Euler({c.Pitch}, {c.Yaw}, 0) * original, scale unchanged {V(ls0)}; " +
                    $"at 70°: front tip z {c.TipZ:0.###}, lowest point beyond the plow zone y {c.TipY:0.###}, min y over the plow zone (z<{ZoneEnd}) {c.ZoneMin70:0.###} (65°: {c.ZoneMin65:0.###}); " +
                    $"lowest arm point {c.Floor:0.###}; weapon->armbase {Mm(c.Pen)}.");
                return true;
            }
            Log("!! no candidate passed the full audit");
            SetLocal(b.Arm, b.Weapon, lp0, lr0, ls0);
            return false;
        } finally { foreach (var t in temps) if (t != null) Object.DestroyImmediate(t); temps.Clear(); SetArm(b, 0f); }
    }

    /// Lowest y where the hull edges (all vertex pairs) cross z = ZoneEnd.
    static float CrossMin(Vector3[] v, Vector3 off) {
        float min = float.MaxValue;
        for (int i = 0; i < v.Length; i++) {
            var p = v[i] + off;
            if (p.z >= ZoneEnd) continue;
            for (int j = 0; j < v.Length; j++) {
                var q = v[j] + off;
                if (q.z < ZoneEnd) continue;
                float t = (ZoneEnd - p.z) / (q.z - p.z);
                float y = p.y + t * (q.y - p.y);
                if (y < min) min = y;
            }
        }
        return min;
    }

    static bool AxeFullCheck(Bot b, List<Object> temps, out string why) {
        why = "";
        var all = OwnRayColliders(b, true);
        foreach (float a in new[] { 0f, 45f, 70f, 90f }) {
            SetArm(b, a);
            foreach (var (s, dirs, dist, label) in new[] { (b.Wide, RayDirs(b.Root, WideAngle), WideDist, "Wide"), (b.Long, RayDirs(b.Root, LongAngle), LongDist, "Long") }) {
                int hits = dirs.Count(d => FirstHit(all, s.position, d, dist, out _) != null);
                if (hits > 0) { why = $"{label} rays self-hit {hits} at {a}°"; return false; }
            }
            if (a < 90f) { // at 90° the unchanged armbase post lies across the Butt LOS (pre-existing, reported by ButtReport)
                int butt = ButtBlocked(b, all, out _);
                if (butt > 0) { why = $"Butt LOS blocked {butt} at {a}°"; return false; }
            }
            if (!Exposed(b, "body", out _) || !Exposed(b, "battery", out _)) { why = $"body/battery covered at {a}°"; return false; }
            // weapon must not dig into own non-arm parts
            float own = b.Go.GetComponentsInChildren<Collider>(true).Where(c => Solid(c) && !(c is WheelCollider) && !b.IsArm(c) && !b.IsSensor(c)).Select(c => Pen(b.Weapon, c)).DefaultIfEmpty(0f).Max();
            if (a == 0f && own > 0f) { why = $"weapon overlaps own parts {Mm(own)} at 0°"; return false; }
        }
        SetArm(b, 0f);
        foreach (var t in temps) if (t != null) Object.DestroyImmediate(t);
        temps.Clear();
        var proxies = MakeViewProxies(b, temps);
        int px = Pixels(b.Cam.position, b.Cam.rotation, CamSize, proxies);
        if (px > 0) { why = $"camera sees {px} own pixels at 0°"; return false; }
        return true;
    }

    static bool MakeFinalists(ValidationRules rules) {
        bool ok = true;
        if (!AssetDatabase.IsValidFolder(FinDir)) Directory.CreateDirectory(FinDir);
        AssetDatabase.Refresh();
        foreach (var n in FinalistNames) {
            var model = AssetDatabase.LoadAssetAtPath<ModelAsset>($"{EvalModels}/{n}.onnx");
            if (model == null) { Log("!! no model " + n); ok = false; continue; }
            var path = $"{FinDir}/TriShield_{n}.prefab";
            ok &= CopyWithModel(path, model, false);
            var team = ScriptableObject.CreateInstance<soTeam>();
            team.TeamName = n;
            team.RobotPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            var teamPath = $"{FinDir}/Team_{n}.asset";
            AssetDatabase.DeleteAsset(teamPath);
            AssetDatabase.CreateAsset(team, teamPath);
            var f = TeamValidation.RobotCheck(team.RobotPrefab, rules);
            int e = f.Count(x => x.Severity == Severity.Error), w = f.Count(x => x.Severity == Severity.Warning);
            Log(Findings.Report($"TriShield_{n} RobotCheck", f));
            Log($"  => FINALIST {n}: {e} errors, {w} warnings {(e == 0 && w == 0 ? "OK" : "!! NOT CLEAN")}");
            ok &= e == 0 && w == 0;
        }
        var bossModel = AssetDatabase.LoadAssetAtPath<ModelAsset>($"{EvalModels}/gm2_20M.onnx");
        ok &= CopyWithModel(BossPath, bossModel, true);
        Log($"Boss {BossPath}: gm2_20M, BehaviorType InferenceOnly (training-only opponent, never submitted)");
        return ok;
    }

    static bool CopyWithModel(string path, ModelAsset model, bool inferenceOnly) {
        AssetDatabase.DeleteAsset(path);
        if (!AssetDatabase.CopyAsset(TriPath, path)) { Log("!! copy failed " + path); return false; }
        var root = PrefabUtility.LoadPrefabContents(path);
        try {
            var bp = root.GetComponent<BehaviorParameters>();
            bp.Model = model;
            bp.DeterministicInference = false;
            if (inferenceOnly) bp.BehaviorType = BehaviorType.InferenceOnly;
            PrefabUtility.SaveAsPrefabAsset(root, path);
        } finally { PrefabUtility.UnloadPrefabContents(root); }
        return true;
    }
}

// OurTeamSensorAxe — Stage 3G pre-sleep fix on Bot_v1_TriShield (user-approved: sensor roots + weapon orientation only).
// Camera, ButtMarker, body, battery, wheels, bumpers and the arm root/armbase are NOT touched. Adds no component.
//  1. Sensors: ONLY the localPosition of the roots ProximityRays_FrontWide / ProximityRays_FrontLong / ButtSensorReciever_Front
//     (children and their colliders untouched). Grid search around (0, 0.03..0.05, 0.255..0.275) robot space:
//     sensor sphere fully inside the front plow (z + r <= 0.30), clear of the arm at 0..90°, and
//     Wide 0/7 + Long 0/7 own hits at 0/45/65/70° (90° minimised), Butt LOS 0/9 blocked at 0/45/65/70°.
//  2. Weapon: Arm_Shape1's arm_weapon_shape (and its RobotView copy visualB) is an 8-vertex box (13 x 13 x 1.75 cm,
//     Arm_weapon1_collider; no blade). The 180° yaw of OurTeamAxeFix is re-expressed as yaw 0 relative to the original
//     part (R' = R * Ry(180) about the box centre): the vertex set must stay identical (< 0.05 mm), so hits do not change.
//  3. Sync: Team1 copy, finalists + InferenceOnly bosses (gm2, ppo2070) re-copied from TriShield, Fenrir_Robot gets the
//     same local poses (skin untouched), RobotCheck (Fenrir: only the FenrirSkinDriver review warning).
// Batch: Unity -batchmode -quit -projectPath <p> -executeMethod OurTeamBuilder.BatchSensorAxe -logFile <f>
//        (BatchSensorAxeProbe = read-only dump of the weapon mesh and sensors)
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using AIJam.Validation;
using Unity.InferenceEngine;
using Unity.MLAgents.Policies;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

public static partial class OurTeamBuilder {
    static readonly float[] SaRayAngles = { 0f, 45f, 65f, 70f, 90f };
    static readonly float[] SaButtAngles = { 0f, 45f, 65f, 70f };
    static readonly string[] SensorRoots = { "ProximityRays_FrontWide", "ProximityRays_FrontLong", "ButtSensorReciever_Front" };
    const float SaMaxZ = 0.30f;

    class SaCand { public Vector3 P; public bool Full; public int[] W = new int[5], L = new int[5], B = new int[4]; public float ArmGap = 9f, Inset; public float Score; }

    public static void BatchSensorAxe() {
        R = new StringBuilder();
        bool ok = false;
        try { ok = SensorAxeAll(); } catch (Exception e) { Log("!! crashed: " + e); Debug.LogException(e); }
        finally {
            Log(ok ? "SENSORAXE OK" : "SENSORAXE FAILED");
            WriteReport("OurTeamSensorAxe_report.txt", R.ToString());
            if (Application.isBatchMode) EditorApplication.Exit(ok ? 0 : 1);
        }
    }

    static bool SensorAxeAll() {
        var rules = LoadRules();
        var root = PrefabUtility.LoadPrefabContents(TriPath);
        bool ok;
        Vector3 sensorLp; Vector3 wLp, wLs; Quaternion wLr;
        try {
            Sync();
            var b = Bind(root);
            var plow = b.BumperCols.FirstOrDefault(c => c.transform.parent != null && c.transform.parent.name.Contains("FrontPlow")) ?? b.BumperCols[0];
            Log($"plow collider '{Findings.PathOf(plow.transform, b.Root)}' convex {((MeshCollider)plow).convex}");
            SensorLog(b, "before");

            ok = WeaponYawZero(b);
            ok &= SearchSensors(b, plow, out sensorLp);
            if (ok) {
                SensorLog(b, "after");
                LogTip(b, "after");
                Audit(b, "  [after] ");
                var px = CamPixels(b);
                Log($"  [after] camera own pixels at {string.Join("/", CamCheckAngles)}°: {string.Join("/", px)}");
                ok &= px[0] == 0;
                var pre = RobotValidator.Validate(root, rules);
                Log(Findings.Report("in-memory RobotValidator", pre));
                SetArm(b, 0f);
                var wt = b.Weapon.transform;
                wLp = wt.localPosition; wLr = wt.localRotation; wLs = wt.localScale;
                if (ok && Environment.GetEnvironmentVariable("GM_SA_DRY") == "1") { Log("DRY RUN: nothing saved"); ok = false; }
                if (ok) {
                    PrefabUtility.SaveAsPrefabAsset(root, TriPath, out bool saved);
                    Log(saved ? "Saved " + TriPath : "!! save failed");
                    ok &= saved;
                }
            } else { wLp = wLs = Vector3.zero; wLr = Quaternion.identity; }
        } finally { PrefabUtility.UnloadPrefabContents(root); }
        if (!ok) return false;
        AssetDatabase.SaveAssets();

        MakeTeam1();
        ok &= ValidateOne(TriPath, rules) & ValidateOne(Tri1Path, rules);
        ok &= MakeFinalists(rules);                                  // TriShield_<finalist> + Boss_gm2_20M_InferenceOnly
        ok &= CopyWithModel(BossPpoPath, AssetDatabase.LoadAssetAtPath<ModelAsset>($"{EvalModels}/ppo2070_26.5M.onnx"), true);
        ok &= SyncFenrir(rules, sensorLp, wLp, wLr, wLs);
        AssetDatabase.SaveAssets();
        var tri = AssetDatabase.LoadAssetAtPath<GameObject>(TriPath);
        foreach (var p in new[] { Tri1Path, BossPath, BossPpoPath, OurTeamFenrirSplit.FenrirRobotPath, FinDir + "/TriShield_gm2_20M.prefab" })
            ok &= SameGeometry(tri, AssetDatabase.LoadAssetAtPath<GameObject>(p));
        foreach (var p in new[] { BossPath, BossPpoPath }) {
            var bp = AssetDatabase.LoadAssetAtPath<GameObject>(p).GetComponent<BehaviorParameters>();
            Log($"boss {p}: {bp.BehaviorType}, model {(bp.Model ? bp.Model.name : "NONE")}, TeamId {bp.TeamId}");
            ok &= bp.BehaviorType == BehaviorType.InferenceOnly && bp.Model != null;
        }
        return ok;
    }

    // ------------------------------------------------------------------ weapon: yaw 0 equivalent of the symmetric box
    static bool WeaponYawZero(Bot b) {
        var wt = b.Weapon.transform;
        var mesh = Verts(b.Weapon.sharedMesh).Distinct().ToArray();
        var arm1 = AssetDatabase.LoadAssetAtPath<GameObject>(ShapeDir + "Arm_Shape1.prefab");
        var orig = arm1.GetComponentsInChildren<MeshCollider>(true).First(c => c.name == "arm_weapon_shape").transform.localRotation;
        Vector3 lp = wt.localPosition, ls = wt.localScale; Quaternion lr = wt.localRotation;
        var rel = (lr * Quaternion.Inverse(orig)).eulerAngles;
        Log($"Weapon now: lp {V(lp)} rot = Euler{V(rel)} * Arm_Shape1 original, ls {V(ls)}; mesh {b.Weapon.sharedMesh.name}: {mesh.Length} distinct vertices, bounds size {V(b.Weapon.sharedMesh.bounds.size)}");
        var bb = b.Weapon.sharedMesh.bounds;
        bool box = mesh.Length == 8 && mesh.All(v => (Mathf.Abs(v.x - bb.min.x) < 1e-3f || Mathf.Abs(v.x - bb.max.x) < 1e-3f)
                                                && (Mathf.Abs(v.y - bb.min.y) < 1e-3f || Mathf.Abs(v.y - bb.max.y) < 1e-3f)
                                                && (Mathf.Abs(v.z - bb.min.z) < 1e-3f || Mathf.Abs(v.z - bb.max.z) < 1e-3f));
        Log($"  weapon mesh is an axis-aligned box: {box} (no blade: every edge of the slab is the same)");
        if (!box) { Log("!! weapon mesh is not a box -> not touching it"); return true; }
        var before = new List<Vector3>[SaRayAngles.Length];
        for (int k = 0; k < SaRayAngles.Length; k++) { SetArm(b, SaRayAngles[k]); var m = b.Root.worldToLocalMatrix * wt.localToWorldMatrix; before[k] = mesh.Select(v => m.MultiplyPoint3x4(v)).ToList(); }
        var flip = Quaternion.Euler(0f, 180f, 0f);                    // 180° about the box's own Y axis (a symmetry of the box)
        var c = bb.center;
        var lr2 = lr * flip;
        var lp2 = lp + lr * Vector3.Scale(ls, c - flip * c);
        SetLocal(b.Arm, b.Weapon, lp2, lr2, ls);
        float maxD = 0f;
        for (int k = 0; k < SaRayAngles.Length; k++) {
            SetArm(b, SaRayAngles[k]);
            var m = b.Root.worldToLocalMatrix * wt.localToWorldMatrix;
            foreach (var v in mesh) { var p = m.MultiplyPoint3x4(v); maxD = Mathf.Max(maxD, before[k].Min(q => (q - p).magnitude)); }
        }
        SetArm(b, 0f);
        float grip0 = Pen(b.Weapon, b.ArmBase);
        var rel2 = (lr2 * Quaternion.Inverse(orig)).eulerAngles;
        var v2 = ViewOf(b.Arm, b.Weapon);
        float off = v2 ? (v2.localPosition - wt.localPosition).magnitude : -1f, ang = v2 ? Quaternion.Angle(v2.localRotation, wt.localRotation) : -1f;
        Log($"Weapon re-expressed: lp {V(lp2)} rot = Euler{V(rel2)} * Arm_Shape1 original (yaw 0), ls {V(ls)}; max vertex move over arm {string.Join("/", SaRayAngles)}° = {maxD * 1000f:0.###} mm; " +
            $"view copy {(v2 ? v2.name : "MISSING")} offset {off * 1000f:0.###} mm, angle {ang:0.###}°; weapon->armbase {Mm(grip0)} (min {Mm(MinPen)})");
        if (grip0 < MinPen || maxD > 5e-4f || v2 == null || off > 5e-4f || ang > 0.1f || Mathf.Abs(Mathf.DeltaAngle(rel2.y, 0f)) > 0.5f) {
            Log("!! yaw-0 re-expression not exact -> restored the old pose");
            SetLocal(b.Arm, b.Weapon, lp, lr, ls); SetArm(b, 0f);
            return false;
        }
        return true;
    }

    // ------------------------------------------------------------------ sensors
    static int SaRays(List<Collider> cols, Vector3 p, List<Vector3> dirs, float dist, HashSet<string> who) {
        int n = 0;
        foreach (var d in dirs) { var h = FirstHit(cols, p, d, dist, out _); if (h != null) { n++; who?.Add(h.name); } }
        return n;
    }

    static void SensorLog(Bot b, string label) {
        var cols = OwnRayColliders(b, false);
        var solids = cols.Where(c => !c.isTrigger).ToList();
        var p = b.Wide.position;
        Log($"  [{label}] sensor roots robot {V(b.Root.InverseTransformPoint(b.Wide.position))} / {V(b.Root.InverseTransformPoint(b.Long.position))} / {V(b.Root.InverseTransformPoint(b.Butt.position))}");
        foreach (float a in SaRayAngles.Concat(new[] { 85f })) {
            SetArm(b, a);
            var ww = new HashSet<string>(); var lw = new HashSet<string>(); var bw = new HashSet<string>();
            int w = SaRays(cols, b.Wide.position, RayDirs(b.Root, WideAngle), WideDist, ww);
            int l = SaRays(cols, b.Long.position, RayDirs(b.Root, LongAngle), LongDist, lw);
            int bt = SaRays(solids, b.Butt.position, ButtTargets(b, b.Butt.position), 3f, bw);
            Log($"  [{label}] arm {a}°: Wide {w}/7 [{string.Join(",", ww)}], Long {l}/7 [{string.Join(",", lw)}], Butt {bt}/9 blocked [{string.Join(",", bw)}]");
        }
        SetArm(b, 0f);
    }

    static readonly Vector3[] SphereDirs = BuildSphereDirs();
    static Vector3[] BuildSphereDirs() {
        var l = new List<Vector3>();
        for (int x = -1; x <= 1; x++) for (int y = -1; y <= 1; y++) for (int z = -1; z <= 1; z++) if (x != 0 || y != 0 || z != 0) l.Add(new Vector3(x, y, z).normalized);
        return l.ToArray();
    }

    static bool SearchSensors(Bot b, Collider plow, out Vector3 chosenLp) {
        chosenLp = b.Wide.localPosition;
        SetArm(b, 0f);
        var cols = OwnRayColliders(b, false);
        var nonArm = cols.Where(c => !b.IsArm(c)).ToList();
        var arm = cols.Where(b.IsArm).ToList();
        var parent = b.Wide.parent;
        if (b.Long.parent != parent || b.Butt.parent != parent) { Log("!! sensor roots have different parents"); return false; }
        float r = SensorRadius;
        var cands = new List<SaCand>();
        int total = 0;
        for (float x = -0.03f; x <= 0.0301f; x += 0.005f)
        for (float y = 0.02f; y <= 0.0701f; y += 0.005f)
        for (float z = 0.22f; z <= 0.2851f; z += 0.005f) {
            total++;
            var lp = new Vector3(Mathf.Round(x * 1000f) / 1000f, Mathf.Round(y * 1000f) / 1000f, Mathf.Round(z * 1000f) / 1000f);
            var p = parent.TransformPoint(lp);
            var rp = b.Root.InverseTransformPoint(p);
            if (rp.z + r > SaMaxZ) continue;
            if (!Inside(plow, p)) continue;                                   // ray origin inside the plow -> plow never self-hit
            if (nonArm.Any(c => c != plow && Inside(c, p))) continue;
            cands.Add(new SaCand { P = lp, Inset = r, Full = SphereDirs.All(d => Inside(plow, p + d * r)) });
        }
        Log($"Sensor search: {total} grid points, {cands.Count} with the sensor sphere fully inside the front plow and z+r <= {SaMaxZ}");
        for (int k = 0; k < SaRayAngles.Length; k++) {
            SetArm(b, SaRayAngles[k]);
            var solids = cols.Where(c => !c.isTrigger).ToList();
            var wide = RayDirs(b.Root, WideAngle); var lng = RayDirs(b.Root, LongAngle);
            foreach (var s in cands) {
                var p = parent.TransformPoint(s.P);
                foreach (var c in arm) s.ArmGap = Mathf.Min(s.ArmGap, (Physics.ClosestPoint(p, c, c.transform.position, c.transform.rotation) - p).magnitude - r);
                s.W[k] = SaRays(cols, p, wide, WideDist, null);
                s.L[k] = SaRays(cols, p, lng, LongDist, null);
                if (k < SaButtAngles.Length) s.B[k] = SaRays(solids, p, ButtTargets(b, p), 3f, null);
            }
        }
        SetArm(b, 0f);
        bool Hard(SaCand s) => s.Full && s.ArmGap > 0.001f && s.W.Take(4).Sum() == 0 && s.L.Take(4).Sum() == 0 && s.B.Sum() == 0;
        float BoxOut(Vector3 p) => Mathf.Max(0f, 0.03f - p.y) + Mathf.Max(0f, p.y - 0.05f) + Mathf.Max(0f, 0.255f - p.z) + Mathf.Max(0f, p.z - 0.275f);
        foreach (var s in cands)
            s.Score = 10f * (s.W[4] + s.L[4]) + 100f * Mathf.Abs(s.P.x) + 50f * BoxOut(s.P) + 5f * Mathf.Abs(s.P.y - 0.04f) + 5f * Mathf.Abs(s.P.z - 0.265f);
        var ok = cands.Where(Hard).OrderBy(s => s.Score).ToList();
        foreach (var g in cands.GroupBy(s => s.P.y).OrderBy(g => g.Key))
            Log($"  y {g.Key:0.###}: origin in plow {g.Count()}, sphere fully in plow {g.Count(s => s.Full)}, rays clean 0-70° {g.Count(s => s.W.Take(4).Sum() + s.L.Take(4).Sum() == 0)}, butt clean {g.Count(s => s.B.Sum() == 0)}, arm gap ok {g.Count(s => s.ArmGap > 0.001f)}, hard ok {g.Count(Hard)}");
        foreach (var s in cands.Where(s => Mathf.Abs(s.P.z - 0.265f) < 1e-4f && (Mathf.Abs(s.P.y - 0.04f) < 1e-4f || Mathf.Abs(s.P.y - 0.03f) < 1e-4f) && Mathf.Abs(s.P.x) < 0.016f))
            Log($"    probe {V(s.P)} full {s.Full}: Wide {string.Join("/", s.W)}, Long {string.Join("/", s.L)}, Butt {string.Join("/", s.B)}, arm gap {Mm(s.ArmGap)}");
        string D(SaCand s) => $"{V(s.P)}: Wide {string.Join("/", s.W)}, Long {string.Join("/", s.L)} at {string.Join("/", SaRayAngles)}°; Butt {string.Join("/", s.B)} at {string.Join("/", SaButtAngles)}°; arm gap {Mm(s.ArmGap)}; score {s.Score:0.###}";
        Log($"  {ok.Count} candidates meet the hard targets (0 own hits at 0/45/65/70°, Butt 0/9, arm gap > 1 mm). Best 8:");
        foreach (var s in ok.Take(8)) Log("    " + D(s));
        var x0 = ok.Where(s => Mathf.Abs(s.P.x) < 1e-4f).OrderBy(s => s.Score).FirstOrDefault();
        Log("  best with x = 0: " + (x0 != null ? D(x0) : "none"));
        var best = ok.FirstOrDefault();
        if (best == null) {
            Log("!! no sensor pose meets the hard targets; nearest misses:");
            foreach (var s in cands.OrderBy(s => s.W.Take(4).Sum() + s.L.Take(4).Sum() + s.B.Sum()).Take(5)) Log("    " + D(s));
            return false;
        }
        foreach (var t in new[] { b.Wide, b.Long, b.Butt }) t.localPosition = best.P;   // roots only; rotation and children untouched
        Resync(b);
        chosenLp = best.P;
        Log($"Sensors CHOSEN: roots {string.Join(", ", SensorRoots)} localPosition {V(best.P)} (parent '{parent.name}', robot {V(b.Root.InverseTransformPoint(b.Wide.position))}); " + D(best));
        return true;
    }

    // ------------------------------------------------------------------ Fenrir_Robot: same local poses, skin untouched
    static bool SyncFenrir(ValidationRules rules, Vector3 sensorLp, Vector3 wLp, Quaternion wLr, Vector3 wLs) {
        string path = OurTeamFenrirSplit.FenrirRobotPath;
        if (AssetDatabase.LoadAssetAtPath<GameObject>(path) == null) { Log("!! missing " + path); return false; }
        var root = PrefabUtility.LoadPrefabContents(path);
        try {
            var all = root.GetComponentsInChildren<Transform>(true);
            foreach (var n in SensorRoots) {
                var t = all.Where(x => x.name == n).ToList();
                if (t.Count != 1) { Log($"!! Fenrir: {t.Count} objects named {n}"); return false; }
                t[0].localPosition = sensorLp;
            }
            var b = Bind(root);
            SetLocal(b.Arm, b.Weapon, wLp, wLr, wLs);
            SetArm(b, 0f);
            var v = ViewOf(b.Arm, b.Weapon);
            Log($"Fenrir: sensor roots -> {V(sensorLp)}, weapon lp {V(b.Weapon.transform.localPosition)} view copy {(v ? v.name : "MISSING")}; skin {(root.transform.Find("FenrirSkin") != null)}");
            PrefabUtility.SaveAsPrefabAsset(root, path, out bool saved);
            if (!saved) { Log("!! Fenrir save failed"); return false; }
        } finally { PrefabUtility.UnloadPrefabContents(root); }
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        var f = Turnaj.TeamValidation.RobotCheck(prefab, rules);
        int e = f.Count(x => x.Severity == Severity.Error), w = f.Count(x => x.Severity == Severity.Warning);
        int review = f.Count(x => x.Severity == Severity.Warning && x.ToString().Contains("FenrirSkinDriver"));
        Log(Findings.Report("Fenrir_Robot RobotCheck", f));
        var bp = prefab.GetComponent<BehaviorParameters>();
        Log($"  => Fenrir_Robot: {e} errors, {w} warnings ({review} FenrirSkinDriver); model {(bp.Model ? bp.Model.name : "NONE")}");
        return e == 0 && w == review && w <= 1;
    }

    // ------------------------------------------------------------------ read-only probe
    public static void BatchSensorAxeProbe() {
        R = new StringBuilder();
        try {
            var arm1 = AssetDatabase.LoadAssetAtPath<GameObject>(ShapeDir + "Arm_Shape1.prefab");
            var w0 = arm1.GetComponentsInChildren<MeshCollider>(true).First(c => c.name == "arm_weapon_shape");
            var m = w0.sharedMesh;
            Log($"Arm_Shape1 weapon: lp {V(w0.transform.localPosition)} le {V(w0.transform.localEulerAngles)} ls {V(w0.transform.localScale)}; mesh '{m.name}' bounds c {V(m.bounds.center)} size {V(m.bounds.size)}");
            foreach (var v in m.vertices.Distinct().OrderBy(v => v.x).ThenBy(v => v.y).ThenBy(v => v.z)) Log("  " + V(v));
            var root = PrefabUtility.LoadPrefabContents(TriPath);
            try {
                Sync();
                var bot = Bind(root);
                var wt = bot.Weapon.transform;
                Log($"TriShield weapon lp {V(wt.localPosition)} le {V(wt.localEulerAngles)} ls {V(wt.localScale)} parent '{wt.parent.name}'");
                foreach (var t in new[] { bot.Wide, bot.Long, bot.Butt })
                    Log($"sensor '{t.name}' parent '{t.parent.name}' lp {V(t.localPosition)} le {V(t.localEulerAngles)} robot {V(bot.Root.InverseTransformPoint(t.position))}");
                SensorLog(bot, "probe");
            } finally { PrefabUtility.UnloadPrefabContents(root); }
        } catch (Exception e) { Log("!! crashed: " + e); Debug.LogException(e); }
        finally {
            WriteReport("OurTeamSensorAxeProbe.txt", R.ToString());
            if (Application.isBatchMode) EditorApplication.Exit(0);
        }
    }
}

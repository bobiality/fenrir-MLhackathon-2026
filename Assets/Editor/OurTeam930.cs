// OurTeam930 — adapts Bot_v1_TriShield to the organizers' validator 930882f (bumpers may not reach behind the body's
// rear edge; no part may overlap the battery > 1 mm; bumpers <= 5 cm into the wheels).
// Touches ONLY the two flank bumpers (Bumper_2_FlankLeft / Bumper_3_FlankRight, mirrored): a translation and, if needed,
// a shorter collider (+ its view copy) along the robot's Z axis, within the ±25 % resize window. Adds no component.
// Keeps: rotation, front plow, camera, ButtMarker, sensors, body, battery, wheels, arm. Then Team1 + finalists + RobotCheck.
// Batch: Unity -batchmode -quit -projectPath <p> -executeMethod OurTeamBuilder.Batch930 -logFile <f>

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using AIJam.Validation;
using UnityEditor;
using UnityEngine;

public static partial class OurTeamBuilder {
    const float RearMargin = 0.001f, BatteryMax = 0.0005f, WheelMax = 0.045f;
    static bool DryRun => Environment.GetEnvironmentVariable("GM_DRYRUN") == "1";

    public static void Batch930() {
        R = new StringBuilder();
        bool ok = false;
        try { ok = Fix930(); } catch (Exception e) { Log("!! crashed: " + e); Debug.LogException(e); }
        finally {
            Log(ok ? "FIX930 OK" : "FIX930 FAILED");
            WriteReport("OurTeam930_report.txt", R.ToString());
            if (Application.isBatchMode) EditorApplication.Exit(ok ? 0 : 1);
        }
    }

    class FlankPose { public Vector3 PartLp; public Vector3 ColLs; }

    static FlankPose GetPose(Bot b, int i) => new FlankPose { PartLp = b.Bumpers[i].localPosition, ColLs = b.BumperCols[i].transform.localScale };

    static void SetPose(Bot b, int i, FlankPose p) {
        b.Bumpers[i].localPosition = p.PartLp;
        ScaleCollider(b.Bumpers[i], b.BumperCols[i], p.ColLs);
    }

    static float BodyRear(Bot b) => RBounds(b.Root, b.BodyCol).min.z;

    static string Com(Bot b) {
        var rb = b.Root.GetComponent<Rigidbody>();
        Resync(b);
        rb.ResetCenterOfMass(); rb.ResetInertiaTensor();
        return $"COM {V(rb.centerOfMass)} inertia {V(rb.inertiaTensor)} rot {V(rb.inertiaTensorRotation.eulerAngles)} (implicit {rb.automaticCenterOfMass}/{rb.automaticInertiaTensor})";
    }

    static string FlankState(Bot b, int i) {
        var c = b.BumperCols[i];
        var bb = RBounds(b.Root, c);
        float behind = BodyRear(b) - bb.min.z;
        float bat = Pen(c, b.BatteryCol), body = PenToBody(b, c);
        float wheel = b.WheelCols.Max(w => Pen(c, w));
        return $"{b.Bumpers[i].name}: part lp {V(b.Bumpers[i].localPosition)} col ls {V(c.transform.localScale)}; AABB min{V(bb.min)} max{V(bb.max)}; " +
               $"behind rear {Mm(behind)}, battery {Mm(bat)}, body pen {Mm(body)}, wheel pen {Mm(wheel)}";
    }

    static bool Fix930() {
        var rules = LoadRules();
        var root = PrefabUtility.LoadPrefabContents(TriPath);
        bool ok = true, changed = false;
        try {
            Sync();
            var b = Bind(root);
            SetArm(b, 0f);
            var pre = RobotValidator.Validate(root, rules);
            Log(Findings.Report("BEFORE in-memory RobotValidator (930882f)", pre));
            var bodyBox = RBounds(b.Root, b.BodyCol);
            var batBox = RBounds(b.Root, b.BatteryCol);
            Log($"body_shape AABB min{V(bodyBox.min)} max{V(bodyBox.max)}; battery AABB min{V(batBox.min)} max{V(batBox.max)}");
            foreach (var (w, k) in b.WheelCols.Select((w, k) => (w, k))) { var wb = RBounds(b.Root, w); Log($"wheel {k} AABB min{V(wb.min)} max{V(wb.max)}"); }
            for (int i = 0; i < b.Bumpers.Count; i++) Log("  " + FlankState(b, i));
            int[] px0 = CamPixels(b);
            bool bodyExp0 = Exposed(b, "body", out _), batExp0 = Exposed(b, "battery", out _);
            Log($"camera own px 0/45/60/90 before: {string.Join("/", px0)}; exposure body {bodyExp0} battery {batExp0}");
            Log("mass props before: " + Com(b));

            int L = b.Bumpers.FindIndex(t => t.name.Contains("FlankLeft")), Rt = b.Bumpers.FindIndex(t => t.name.Contains("FlankRight"));
            if (L < 0 || Rt < 0) { Log("!! flank bumpers not found"); return false; }
            bool Bad(int i) {
                var c = b.BumperCols[i];
                return BodyRear(b) - RBounds(b.Root, c).min.z > 0f || Pen(c, b.BatteryCol) > rules.MaxBatteryOverlap || b.WheelCols.Max(w => Pen(c, w)) > rules.MaxBumperWheelOverlap;
            }
            if (!Bad(L) && !Bad(Rt)) {
                Log("Flanks already satisfy 930882f; unchanged.");
            } else {
                var p0L = GetPose(b, L); var p0R = GetPose(b, Rt);
                var bumperP = AssetDatabase.LoadAssetAtPath<GameObject>(ShapeDir + "Bumper_Shape1.prefab");
                var prefabLs = ColLs(bumperP, "bumper_shape");
                // collider local axis that maps onto robot Z (the length we may shorten)
                var colRot = Quaternion.Inverse(b.Root.rotation) * b.BumperCols[L].transform.rotation;
                int ax = 0; float bestDot = 0f;
                for (int k = 0; k < 3; k++) { var a = new Vector3(k == 0 ? 1 : 0, k == 1 ? 1 : 0, k == 2 ? 1 : 0); float d = Mathf.Abs(Vector3.Dot(colRot * a, Vector3.forward)); if (d > bestDot) { bestDot = d; ax = k; } }
                float curRel = p0L.ColLs[ax] / prefabLs[ax];
                Log($"Flank collider axis {ax} maps to robot Z (|dot| {bestDot:0.###}); current scale on it x{curRel:0.###} of the prefab (window 0.75-1.25)");
                var parentL = b.Bumpers[L].parent;
                var cands = new List<(float cost, float s, Vector3 t, string desc)>();
                var rej = new Dictionary<string, int>();
                float rear = BodyRear(b) + RearMargin;
                for (float rel = curRel; rel >= 0.76f - 1e-4f; rel -= 0.025f)
                for (float dx = -0.04f; dx <= 0.0401f; dx += 0.002f)
                for (float dy = -0.03f; dy <= 0.0301f; dy += 0.002f) {
                    var lsL = p0L.ColLs; lsL[ax] = prefabLs[ax] * rel;
                    var lsR = p0R.ColLs; lsR[ax] = prefabLs[ax] * rel;
                    // left first at the given dx/dy, dz from the rear rule
                    SetPose(b, L, new FlankPose { PartLp = p0L.PartLp, ColLs = lsL });
                    SetPose(b, Rt, new FlankPose { PartLp = p0R.PartLp, ColLs = lsR });
                    Sync();
                    float need = Mathf.Max(0f, rear - RBounds(b.Root, b.BumperCols[L]).min.z);
                    var tRoot = new Vector3(dx, dy, need);
                    var tRootR = new Vector3(-dx, dy, need);
                    b.Bumpers[L].localPosition = p0L.PartLp + parentL.InverseTransformVector(b.Root.TransformVector(tRoot));
                    b.Bumpers[Rt].localPosition = p0R.PartLp + parentL.InverseTransformVector(b.Root.TransformVector(tRootR));
                    Sync();
                    bool good = true; string why = "";
                    foreach (int i in new[] { L, Rt }) {
                        var c = b.BumperCols[i];
                        var bb = RBounds(b.Root, c);
                        if (bb.min.z < rear - 1e-5f) { good = false; why = "rear"; break; }
                        if (Pen(c, b.BatteryCol) > BatteryMax) { good = false; why = "battery"; break; }
                        if (b.WheelCols.Max(w => Pen(c, w)) > WheelMax) { good = false; why = "wheel"; break; }
                        if (PenToBody(b, c) < MinPen) { good = false; why = "body"; break; }
                        if (bb.min.y < FloorClearY) { good = false; why = "floor"; break; }
                    }
                    if (!good) { rej[why] = rej.TryGetValue(why, out int rn) ? rn + 1 : 1; continue; }
                    // keep as much of the body's side covered as possible, then move as little as possible
                    var lb = RBounds(b.Root, b.BumperCols[L]);
                    float covered = Mathf.Max(0f, Mathf.Min(lb.max.z, bodyBox.max.z) - Mathf.Max(lb.min.z, bodyBox.min.z));
                    float cost = -covered * 2f + tRoot.magnitude + (curRel - rel) * 0.05f;
                    cands.Add((cost, rel, tRoot, $"scale x{rel:0.###}, shift {Cm(tRoot)}, covers body side z {covered * 100f:0.#} cm of {bodyBox.size.z * 100f:0.#}, flank z {lb.min.z:0.###}..{lb.max.z:0.###}"));
                }
                Log($"candidates meeting rear/battery/wheel/body/floor rules: {cands.Count}; rejections: {string.Join(", ", rej.Select(kv => kv.Key + " x" + kv.Value))}");
                void ApplyCand(float s, Vector3 t) {
                    var lsL = p0L.ColLs; lsL[ax] = prefabLs[ax] * s;
                    var lsR = p0R.ColLs; lsR[ax] = prefabLs[ax] * s;
                    SetPose(b, L, new FlankPose { PartLp = p0L.PartLp + parentL.InverseTransformVector(b.Root.TransformVector(t)), ColLs = lsL });
                    SetPose(b, Rt, new FlankPose { PartLp = p0R.PartLp + parentL.InverseTransformVector(b.Root.TransformVector(new Vector3(-t.x, t.y, t.z))), ColLs = lsR });
                }
                // mass properties: the root Rigidbody has implicit COM + inertia, so moving the flanks changes the handling
                var rb0 = b.Root.GetComponent<Rigidbody>();
                SetPose(b, L, p0L); SetPose(b, Rt, p0R); Resync(b); rb0.ResetCenterOfMass(); rb0.ResetInertiaTensor();
                var com0 = rb0.centerOfMass; var in0 = rb0.inertiaTensor;
                bool byCom = Environment.GetEnvironmentVariable("GM_930_OBJ") == "com";
                var scored = new List<(float cost, float s, Vector3 t, string desc)>();
                foreach (var c in cands) {
                    ApplyCand(c.s, c.t);
                    Resync(b); rb0.ResetCenterOfMass(); rb0.ResetInertiaTensor();
                    var dc = rb0.centerOfMass - com0; var di = rb0.inertiaTensor - in0;
                    float dI = Mathf.Max(Mathf.Abs(di.x) / in0.x, Mathf.Max(Mathf.Abs(di.y) / in0.y, Mathf.Abs(di.z) / in0.z));
                    float comCost = dc.magnitude * 100f + dI * 10f; // 1 cm of COM ~ 10 % of inertia
                    scored.Add((byCom ? comCost : c.cost, c.s, c.t, c.desc + $"; dCOM {Cm(dc)}, dI {di.x / in0.x * 100f:0}%/{di.y / in0.y * 100f:0}%/{di.z / in0.z * 100f:0}%"));
                }
                Log($"objective: {(byCom ? "closest mass properties (GM_930_OBJ=com)" : "max body-side coverage, then least shift")}; top 12:");
                foreach (var c in scored.OrderBy(x => x.cost).Take(12)) Log("  cand " + c.desc);
                foreach (var c in scored.OrderBy(x => -x.cost).Take(1)) Log("  (worst) " + c.desc);
                cands = scored;
                bool found = false; int tested = 0;
                foreach (var c in cands.OrderBy(x => x.cost)) {
                    if (++tested > 60) break;
                    ApplyCand(c.s, c.t);
                    SetArm(b, 0f);
                    var px = CamPixels(b);
                    if (px.Zip(px0, (a, z) => a > z).Any(x => x)) continue;
                    if (bodyExp0 && !Exposed(b, "body", out _)) continue;
                    if (batExp0 && !Exposed(b, "battery", out _)) continue;
                    SetArm(b, 0f);
                    var f = RobotValidator.Validate(root, rules);
                    if (f.Any(x => x.Severity != Severity.Info && !IsMissingModel(x))) continue;
                    Log($"CHOSEN (#{tested}): {c.desc}; camera own px {string.Join("/", px)}; {Com(b)}");
                    found = true; changed = true; break;
                }
                if (!found) {
                    SetPose(b, L, p0L); SetPose(b, Rt, p0R); Sync();
                    Log("!! no flank pose passes the full validator with a clean camera/exposure (tested " + tested + ")");
                    ok = false;
                }
            }
            SetArm(b, 0f);
            for (int i = 0; i < b.Bumpers.Count; i++) Log("  [after] " + FlankState(b, i));
            Audit(b, "  [after] ");
            SetArm(b, 0f);
            var post = RobotValidator.Validate(root, rules);
            Log(Findings.Report("AFTER in-memory RobotValidator (930882f)", post));
            if (post.Any(x => x.Severity != Severity.Info && !IsMissingModel(x))) ok = false;
            if (DryRun) { Log("DRY RUN (GM_DRYRUN=1): nothing saved"); return ok; }
            if (changed && ok) {
                SetArm(b, 0f);
                PrefabUtility.SaveAsPrefabAsset(root, TriPath, out bool saved);
                Log(saved ? "Saved " + TriPath : "!! save failed");
                ok &= saved;
            }
        } finally { PrefabUtility.UnloadPrefabContents(root); }
        if (!ok) return false;
        AssetDatabase.SaveAssets();
        MakeTeam1();
        ok &= ValidateOne(TriPath, rules) & ValidateOne(Tri1Path, rules);
        ok &= MakeFinalists(rules);
        AssetDatabase.SaveAssets();
        return ok;
    }
}

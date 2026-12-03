// OurTeamDd104 — adapts Bot_v1_TriShield to the organizers' validator dd104c5 (CheckCameraMount, CheckRearMarker).
// Touches ONLY the RobotCamera transform (minimal shift so a model vertex is <= 1 mm from the body/bumper) and the
// ButtMarker root (shift so its Cylinder sinks 2-3 mm into the body and MarkerHitPoint touches nothing but the Cylinder),
// and only if the new check fails. Adds no component. Then Team1 copy + finalists + strict RobotCheck.
// Batch: Unity -batchmode -quit -projectPath <p> -executeMethod OurTeamBuilder.BatchDd104 -logFile <f>

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using AIJam.Validation;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

public static partial class OurTeamBuilder {
    const float CamTouch = 0.002f, CamGap = 0.0008f, StemMin = 0.002f, StemMax = 0.003f;
    static readonly float[] CamCheckAngles = { 0f, 45f, 60f, 90f };

    public static void BatchDd104() {
        R = new StringBuilder();
        bool ok = false;
        try { ok = Dd104All(); } catch (Exception e) { Log("!! crashed: " + e); Debug.LogException(e); }
        finally {
            Log(ok ? "DD104 OK" : "DD104 FAILED");
            WriteReport("OurTeamDd104_report.txt", R.ToString());
            if (Application.isBatchMode) EditorApplication.Exit(ok ? 0 : 1);
        }
    }

    static List<Collider> MountCols(Bot b) => new List<Collider> { b.BodyCol, b.BatteryCol }.Concat(b.BumperCols).Where(c => c != null && c.enabled && !c.isTrigger).ToList();

    static List<Vector3> CamVerts(Bot b) {
        var pts = new List<Vector3>();
        foreach (var mf in b.Cam.GetComponentsInChildren<MeshFilter>(true))
            if (mf.sharedMesh != null) pts.AddRange(mf.sharedMesh.vertices.Select(v => mf.transform.TransformPoint(v)));
        if (pts.Count == 0) pts.Add(b.Cam.position);
        return pts;
    }

    static float CamDist(Bot b, out Vector3 from, out Vector3 to, out string colName) {
        float best = float.MaxValue; from = to = Vector3.zero; colName = "";
        foreach (var col in MountCols(b))
            foreach (var p in CamVerts(b)) {
                var q = col.ClosestPoint(p);
                float d = Vector3.Distance(p, q);
                if (d < best) { best = d; from = p; to = q; colName = col.name; }
            }
        return best;
    }

    static int[] CamPixels(Bot b) {
        var res = new List<int>();
        var tmp = new List<Object>();
        foreach (float a in CamCheckAngles) {
            SetArm(b, a);
            foreach (var t in tmp) if (t != null) Object.DestroyImmediate(t);
            tmp.Clear();
            res.Add(Pixels(b.Cam.position, b.Cam.rotation, CamSize, MakeViewProxies(b, tmp)));
        }
        foreach (var t in tmp) if (t != null) Object.DestroyImmediate(t);
        SetArm(b, 0f);
        return res.ToArray();
    }

    class Marker { public Transform Root; public Collider Stem, Hit; }

    static Marker GetMarker(Bot b) {
        var m = b.Root.Find("ButtMarker");
        if (m == null) return null;
        var cols = m.GetComponentsInChildren<Collider>(true).Where(c => c.enabled && !c.isTrigger).ToList();
        return new Marker { Root = m, Stem = cols.FirstOrDefault(c => c.name == "Cylinder"), Hit = cols.FirstOrDefault(c => c.name == "MarkerHitPoint") };
    }

    static List<string> HitTouches(Bot b, Marker m) =>
        b.Root.GetComponentsInChildren<Collider>(true)
            .Where(o => o != m.Hit && o != m.Stem && !(o is WheelCollider) && o.enabled && !o.isTrigger && Pen(m.Hit, o) > 0f)
            .Select(o => o.name).ToList();

    static string MarkerState(Bot b, Marker m, out float stemBody, out float stemHit, out List<string> touches) {
        stemBody = b.BodySolids.Max(x => Pen(m.Stem, x));
        stemHit = Pen(m.Stem, m.Hit);
        touches = HitTouches(b, m);
        return $"stem->body {Mm(stemBody)}, stem->hit {Mm(stemHit)}, hit touches [{string.Join(",", touches)}]";
    }

    static bool MarkerOk(float stemBody, float stemHit, List<string> touches, float min) => stemBody >= min && stemHit >= min && touches.Count == 0;

    static bool Dd104All() {
        var rules = LoadRules();
        var root = PrefabUtility.LoadPrefabContents(TriPath);
        bool changed = false, ok = true;
        try {
            Sync();
            var b = Bind(root);
            SetArm(b, 0f);
            var pre = RobotValidator.Validate(root, rules);
            Log(Findings.Report("BEFORE in-memory RobotValidator (dd104c5)", pre));

            // ------------------------------------------------ camera mount
            // the camera model (ConstructionView layer, invisible to robot cameras) must sit at the lens like in the template
            var model = b.Cam.Find("Cylinder");
            var tplModelLp = new Vector3(0f, -2.12f, 0f);
            if (model != null && (model.localPosition - tplModelLp).magnitude > 0.01f) {
                Log($"Camera model 'Cylinder' was detached from the lens: lp {V(model.localPosition)} (root {V(b.Root.InverseTransformPoint(model.position))}); restored to template lp {V(tplModelLp)}");
                model.localPosition = tplModelLp;
                Sync();
                changed = true;
            }
            int[] px0 = CamPixels(b);
            float d = CamDist(b, out var p, out var q, out var cn);
            Log($"Camera '{b.Cam.name}' lp {V(b.Cam.localPosition)} world {V(b.Cam.position)}; nearest mount '{cn}' {Mm(d)} (vertex {V(p)} -> {V(q)}); own px at 0/45/60/90: {string.Join("/", px0)}");
            foreach (var mf in b.Cam.GetComponentsInChildren<MeshFilter>(true))
                Log($"  cam mesh '{mf.name}' verts {mf.sharedMesh?.vertexCount} world bounds {V(mf.GetComponent<Renderer>()?.bounds.min ?? Vector3.zero)}..{V(mf.GetComponent<Renderer>()?.bounds.max ?? Vector3.zero)}");
            if (d > CamTouch) {
                // grid of pure translations (camera rotation unchanged): vertex gap <= 1 mm, 0 own px at 0/45°, 60/90° not worse than now
                var mounts = MountCols(b);
                var verts = CamVerts(b).Where(v => mounts.Any(c => Vector3.Distance(v, c.ClosestPoint(v)) < 0.02f)).ToList();
                var cands = new List<Vector3>();
                const float Step = 0.0005f, Lim = 0.012f;
                for (float x = -Lim; x <= Lim + 1e-6f; x += Step)
                for (float y = -Lim; y <= Lim + 1e-6f; y += Step)
                for (float z = -Lim; z <= Lim + 1e-6f; z += Step) {
                    var t = new Vector3(x, y, z);
                    if (t.magnitude > Lim) continue;
                    float md = float.MaxValue;
                    foreach (var c in mounts) foreach (var v in verts) { var w = v + t; md = Mathf.Min(md, Vector3.Distance(w, c.ClosestPoint(w))); }
                    if (md <= 0.001f && md >= 0.0001f) cands.Add(t);
                }
                cands = cands.OrderBy(t => t.magnitude).ToList();
                Log($"camera translation candidates with gap 0.1-1.0 mm: {cands.Count} (near verts {verts.Count})");
                var oldPos = b.Cam.position; var oldLp = b.Cam.localPosition;
                bool found = false; int tested = 0;
                foreach (var t in cands) {
                    if (++tested > 400) break;
                    b.Cam.position = oldPos + t;
                    Sync();
                    var px = CamPixels(b);
                    if (px[0] == 0 && px[1] == 0 && px[2] <= px0[2] && px[3] <= px0[3]) {
                        float d2 = CamDist(b, out _, out _, out var cn2);
                        var dl = b.Cam.localPosition - oldLp;
                        Log($"Camera moved by {V(dl * 1000f)} mm (|{dl.magnitude * 1000f:0.##} mm|, world {V(t * 1000f)}) -> lp {V(b.Cam.localPosition)}; nearest '{cn2}' {Mm(d2)}; own px 0/45/60/90: {string.Join("/", px)} (tested {tested})");
                        found = true; break;
                    }
                }
                if (!found) { b.Cam.position = oldPos; Sync(); Log("!! no camera shift ≤ 12 mm keeps the view clean"); ok = false; }
                changed = true;
            } else Log("Camera mount OK, unchanged.");

            // ------------------------------------------------ rear marker
            var m = GetMarker(b);
            if (m == null || m.Stem == null || m.Hit == null) { Log("!! ButtMarker / Cylinder / MarkerHitPoint missing"); ok = false; }
            else {
                float min = rules.MinAttachmentPenetration;
                Log($"ButtMarker lp {V(m.Root.localPosition)}; {MarkerState(b, m, out float sb, out float sh, out var tc)}");
                if (!MarkerOk(sb, sh, tc, min) || sb < StemMin || sb > StemMax + 0.002f) {
                    // shift along the robot-space line from the marker towards the body centre (horizontal), plus small y
                    var lp0 = m.Root.localPosition;
                    var c = b.Root.InverseTransformPoint(b.BodyCol.bounds.center);
                    var mk = b.Root.InverseTransformPoint(m.Stem.bounds.center);
                    var dir = new Vector3(c.x - mk.x, 0f, c.z - mk.z).normalized;
                    var parentFromRoot = m.Root.parent.worldToLocalMatrix * b.Root.localToWorldMatrix;
                    float bestCost = float.MaxValue; Vector3 bestLp = lp0; string bestState = "";
                    for (float s = -0.03f; s <= 0.03f + 1e-6f; s += 0.00025f)
                    for (float dy = -0.01f; dy <= 0.01f + 1e-6f; dy += 0.0025f) {
                        var off = dir * s + Vector3.up * dy;
                        m.Root.localPosition = lp0 + parentFromRoot.MultiplyVector(off);
                        Sync();
                        float a1 = b.BodySolids.Max(x => Pen(m.Stem, x));
                        if (a1 < StemMin || a1 > StemMax) continue;
                        if (Pen(m.Stem, m.Hit) < min) continue;
                        if (HitTouches(b, m).Count > 0) continue;
                        float cost = off.magnitude;
                        if (cost < bestCost) { bestCost = cost; bestLp = m.Root.localPosition; }
                    }
                    m.Root.localPosition = bestLp;
                    Sync();
                    bestState = MarkerState(b, m, out sb, out sh, out tc);
                    if (bestCost == float.MaxValue) { Log("!! ButtMarker: no shift within ±30 mm / ±10 mm meets the rule"); ok = false; }
                    else {
                        Log($"ButtMarker moved by {V((bestLp - lp0) * 1000f)} mm -> lp {V(bestLp)}; {bestState}");
                        changed = true;
                    }
                } else Log("ButtMarker OK, unchanged.");
            }

            Sync();
            Audit(b, "  [after] ");
            var post = RobotValidator.Validate(root, rules);
            Log(Findings.Report("AFTER in-memory RobotValidator (dd104c5)", post));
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

public static class OurTeamCamDiag {
    public static void Run() {
        var sb = new System.Text.StringBuilder();
        foreach (var path in new[] { "Assets/OurTeam/Bot_v1_TriShield.prefab", "Assets/Prefabs/Robot Agent Template.prefab", "Assets/Validation/Robots/ReferenceBot.prefab" }) {
            var go = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            sb.AppendLine("== " + path);
            foreach (var cam in go.GetComponentsInChildren<Camera>(true)) {
                var t = cam.transform;
                string chain = ""; for (var p = t; p != null; p = p.parent) chain = p.name + "/" + chain;
                sb.AppendLine($"  CAM {chain} tag {cam.tag} lp {t.localPosition.ToString("F4")} le {t.localEulerAngles.ToString("F2")} ls {t.localScale.ToString("F4")} rootpos {go.transform.InverseTransformPoint(t.position).ToString("F4")}");
                foreach (var c in t.GetComponentsInChildren<Transform>(true)) if (c != t)
                    sb.AppendLine($"    child {c.name} parent {c.parent.name} lp {c.localPosition.ToString("F4")} le {c.localEulerAngles.ToString("F2")} ls {c.localScale.ToString("F4")} rootpos {go.transform.InverseTransformPoint(c.position).ToString("F4")} layer {LayerMask.LayerToName(c.gameObject.layer)} mesh {c.GetComponent<MeshFilter>()?.sharedMesh?.name} rend {c.GetComponent<Renderer>()?.enabled}");
                sb.AppendLine($"    cullingMask {cam.cullingMask}");
            }
        }
        System.IO.File.WriteAllText("Logs/OurTeamCamDiag.txt", sb.ToString());
        if (Application.isBatchMode) EditorApplication.Exit(0);
    }
}

public static class OurTeamValidateAll {
    public static void Run() {
        var sb = new System.Text.StringBuilder();
        var rules = AssetDatabase.LoadAssetAtPath<ValidationRules>("Assets/Validation/ValidationRules.asset");
        var paths = new System.Collections.Generic.List<string> { "Assets/OurTeam/Bot_v1_TriShield.prefab", "Assets/OurTeam/Bot_v1_TriShield_Team1.prefab" };
        paths.AddRange(System.IO.Directory.GetFiles("Assets/_EvalTemp/Finalists", "*.prefab").Select(p => p.Replace("\\", "/")));
        int bad = 0;
        foreach (var p in paths) {
            var go = AssetDatabase.LoadAssetAtPath<GameObject>(p);
            if (go == null) { sb.AppendLine("!! missing " + p); bad++; continue; }
            var f = Turnaj.TeamValidation.RobotCheck(go, rules);
            sb.AppendLine(Findings.Report(p, f));
            if (f.Any(x => x.Severity != Severity.Info && !x.Message.Contains("No trained model"))) bad++;
        }
        sb.AppendLine(bad == 0 ? "ALL CLEAN (except expected missing model on training prefabs)" : $"!! {bad} prefabs with unexpected findings");
        System.IO.File.WriteAllText("Logs/OurTeamValidateAll.txt", sb.ToString());
        if (Application.isBatchMode) EditorApplication.Exit(bad == 0 ? 0 : 1);
    }
}

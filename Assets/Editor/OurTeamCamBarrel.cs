// OurTeamCamBarrel — Stage 3H (user-approved): RobotCameraSensor sunk into the right front embrasure ("barrel", x > 0) of
// Bot_v1_TriShield. ONLY the RobotCameraSensor root pose changes; its child 'Cylinder' (camera model, no collider) is kept at the
// template local pose (0, -2.12, 0) / Euler(90, 0, 0) / (5, 4, 5). Body, battery, wheels, bumpers, arm, ButtMarker and the sensor
// roots are NOT touched. Adds no component.
// Hard filters (robot space): validator CamDist <= 1 mm; all Cylinder verts z <= 0.295, x <= 0.200, y >= 0.020; >= 40 % of the verts
// inside armour colliders (body / battery / bumpers); Cylinder inflated by 3 mm clear of the arm at 0..90° (5° steps); lens outside
// every own collider; RobotView 32x32 frame (fov 90, near 0.01): 0 non-arm px at every arm angle, 0 arm px at 0° and 45°.
// Choice: pitch closest to 8..10° (exhaustive search: 8/10/12° always see the front plow), then minimal |x|, then fewest arm px at 65/70/90°. Yaw 0 (2/4/6° only if yaw 0 has no solution).
// Sync: Team1, finalists + InferenceOnly bosses (re-copied), Fenrir_Robot (camera pose + every ConstructionView MeshRenderer
// disabled, MeshFilters kept); RobotCheck everywhere. PNG: Logs/cam_barrel_front34.png (TriShield),
// Logs/cam_barrel_front34_Fenrir.png, Logs/cam_agent_view.png (32x32 agent frame, x8) + _256 / _arm0 variants.
// Batch: Unity -batchmode -quit -projectPath <p> -executeMethod OurTeamBuilder.BatchCamBarrel -logFile <f>
//        GM_CB_DRY=1 -> search + report only (nothing saved); OurTeamBuilder.BatchCamBarrelRender -> PNGs only.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using AIJam.Validation;
using Unity.InferenceEngine;
using Unity.MLAgents.Policies;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

public static partial class OurTeamBuilder {
    static readonly float[] CbPitches = { 0f, 4f, 6f, 8f, 10f, 12f };
    static readonly float[] CbPxAngles = { 0f, 45f, 65f, 70f, 90f };
    static readonly float[] CbLogAngles = { 0f, 45f, 60f, 65f, 70f, 75f, 90f };
    const float CbMaxZ = 0.295f, CbMaxX = 0.200f, CbMinY = 0.020f, CbSunkMin = 0.40f, CbGap = 0.003f, CbMaxDist = 0.001f, CbNear = 0.01f;
    static readonly Vector3 CbModelLp = new Vector3(0f, -2.12f, 0f), CbModelLs = new Vector3(5f, 4f, 5f);
    static readonly Quaternion CbModelLr = Quaternion.Euler(90f, 0f, 0f);

    class CbCand {
        public Vector3 R;                      // lens position, robot space
        public float Pitch, Yaw, Sunk;
        public Vector3 Min, Max;
        public int NonArm = -1;
        public readonly int[] Arm = new int[5];
        public float Score, Pre;
        public Quaternion Rot => Quaternion.Euler(Pitch, Yaw, 0f);
        public int ArmRest => Arm[2] + Arm[3] + Arm[4];
        public override string ToString() =>
            $"lens {V(R)} pitch {Pitch}° yaw {Yaw}° | sunk {Sunk * 100f:0}% | verts x {Min.x:0.###}..{Max.x:0.###} y {Min.y:0.###}..{Max.y:0.###} z {Min.z:0.###}..{Max.z:0.###}" +
            $" | non-arm px {NonArm}, arm px 0/45/65/70/90° {string.Join("/", Arm)} | score {Score:0.##}";
    }

    public static void BatchCamBarrel() {
        R = new StringBuilder();
        bool ok = false;
        try {
            ok = CamBarrelAll();
            if (ok) ok &= CamBarrelRender();
        } catch (Exception e) { Log("!! crashed: " + e); Debug.LogException(e); }
        finally {
            Log(ok ? "CAMBARREL OK" : "CAMBARREL FAILED");
            WriteReport("OurTeamCamBarrel_report.txt", R.ToString());
            if (Application.isBatchMode) EditorApplication.Exit(ok ? 0 : 1);
        }
    }

    public static void BatchCamBarrelRender() {
        R = new StringBuilder();
        bool ok = false;
        try { ok = CamBarrelRender(); } catch (Exception e) { Log("!! crashed: " + e); Debug.LogException(e); }
        finally {
            Log(ok ? "CAMBARREL RENDER OK" : "CAMBARREL RENDER FAILED");
            WriteReport("OurTeamCamBarrelRender_report.txt", R.ToString());
            if (Application.isBatchMode) EditorApplication.Exit(ok ? 0 : 1);
        }
    }

    static bool CamBarrelAll() {
        var rules = LoadRules();
        bool dry = Environment.GetEnvironmentVariable("GM_CB_DRY") == "1";
        var root = PrefabUtility.LoadPrefabContents(TriPath);
        bool ok;
        Vector3 camLp = Vector3.zero; Quaternion camLr = Quaternion.identity;
        try {
            Sync();
            var b = Bind(root);
            Resync(b);
            var model = b.Cam != null ? b.Cam.Find("Cylinder") : null;
            if (model == null || model.GetComponent<MeshFilter>() == null) { Log("!! RobotCameraSensor/Cylinder (MeshFilter) missing"); return false; }
            var cc = b.Cam.GetComponent<Camera>();
            Log($"camera before: lp {V(b.Cam.localPosition)} le {V(b.Cam.localEulerAngles)} ls {V(b.Cam.localScale)} parent '{b.Cam.parent.name}'; " +
                $"fov {cc.fieldOfView} near {cc.nearClipPlane} far {cc.farClipPlane} mask {cc.cullingMask}; model lp {V(model.localPosition)} le {V(model.localEulerAngles)} ls {V(model.localScale)}, " +
                $"{model.GetComponent<MeshFilter>().sharedMesh.vertexCount} verts, colliders on model {model.GetComponents<Collider>().Length}");
            foreach (var c in MountCols(b)) Log($"  armour collider '{Findings.PathOf(c.transform, b.Root)}' {c.GetType().Name} convex {(c is MeshCollider mc ? mc.convex.ToString() : "-")}");
            CamLog(b, model, cc.nearClipPlane, "before");

            ok = SearchBarrel(b, model, out var best);
            if (ok) {
                var parent = b.Cam.parent;
                camLp = parent.InverseTransformPoint(b.Root.TransformPoint(best.R));
                camLr = Quaternion.Inverse(parent.rotation) * b.Root.rotation * best.Rot;
                b.Cam.localPosition = camLp; b.Cam.localRotation = camLr;
                model.localPosition = CbModelLp; model.localRotation = CbModelLr; model.localScale = CbModelLs;
                Resync(b);
                ok &= CamLog(b, model, cc.nearClipPlane, "after");
                Audit(b, "  [after] ");
                var pre = RobotValidator.Validate(root, rules);
                Log(Findings.Report("in-memory RobotValidator", pre));
                int bad = pre.Count(f => (f.Severity == Severity.Error && !IsMissingModel(f)) || f.Severity == Severity.Warning);
                Log($"  in-memory: {bad} unexpected errors/warnings");
                ok &= bad == 0;
                SetArm(b, 0f);
                if (ok && dry) { Log("DRY RUN: nothing saved"); ok = false; }
                if (ok) {
                    PrefabUtility.SaveAsPrefabAsset(root, TriPath, out bool saved);
                    Log(saved ? "Saved " + TriPath : "!! save failed");
                    ok &= saved;
                }
            }
        } finally { PrefabUtility.UnloadPrefabContents(root); }
        if (!ok) return false;
        AssetDatabase.SaveAssets();

        MakeTeam1();
        ok &= ValidateOne(TriPath, rules) & ValidateOne(Tri1Path, rules);
        ok &= MakeFinalists(rules);
        ok &= CopyWithModel(BossPpoPath, AssetDatabase.LoadAssetAtPath<ModelAsset>($"{EvalModels}/ppo2070_26.5M.onnx"), true);
        ok &= SyncFenrirCam(rules, camLp, camLr);
        AssetDatabase.SaveAssets();
        var tri = AssetDatabase.LoadAssetAtPath<GameObject>(TriPath);
        var copies = new[] { Tri1Path, BossPath, BossPpoPath, OurTeamFenrirSplit.FenrirRobotPath }
            .Concat(AssetDatabase.FindAssets("t:Prefab", new[] { FinDir }).Select(AssetDatabase.GUIDToAssetPath).Where(p => Path.GetFileName(p).StartsWith("TriShield_"))).Distinct().ToList();
        foreach (var p in copies) {
            var go = AssetDatabase.LoadAssetAtPath<GameObject>(p);
            if (go == null || go.GetComponent<BehaviorParameters>() == null) continue;
            ok &= SameGeometry(tri, go) & SameCamera(tri, go);
        }
        foreach (var p in new[] { BossPath, BossPpoPath }) {
            var bp = AssetDatabase.LoadAssetAtPath<GameObject>(p).GetComponent<BehaviorParameters>();
            Log($"boss {p}: {bp.BehaviorType}, model {(bp.Model ? bp.Model.name : "NONE")}, TeamId {bp.TeamId}");
            ok &= bp.BehaviorType == BehaviorType.InferenceOnly && bp.Model != null;
        }
        return ok;
    }

    // ------------------------------------------------------------------ search
    static bool SearchBarrel(Bot b, Transform model, out CbCand best) {
        best = null;
        var watch = System.Diagnostics.Stopwatch.StartNew();
        SetArm(b, 0f);
        var mesh = model.GetComponent<MeshFilter>().sharedMesh;
        var mv = mesh.vertices;
        var modelM = Matrix4x4.TRS(CbModelLp, CbModelLr, CbModelLs);
        var camLs = b.Cam.localScale;
        var parent = b.Cam.parent;
        var r2w = b.Root.localToWorldMatrix;
        var armour = MountCols(b);
        var own = OwnRayColliders(b, true);
        var armCols = b.Go.GetComponentsInChildren<Collider>(true).Where(c => c.enabled && !c.isTrigger && !(c is WheelCollider) && b.IsArm(c)).ToList();
        Log($"search: {mv.Length} model verts, {armour.Count} armour colliders, {own.Count} own colliders, {armCols.Count} arm colliders ({string.Join(", ", armCols.Select(c => c.name))})");

        // robot space -> world matrix of the model for a candidate lens pose (parent-independent)
        Matrix4x4 ModelToWorld(Vector3 rp, Quaternion rr) {
            var wPos = b.Root.TransformPoint(rp);
            var wRot = b.Root.rotation * rr;
            var lossy = Vector3.Scale(parent.lossyScale, camLs);
            return Matrix4x4.TRS(wPos, wRot, lossy) * modelM;
        }

        // arm collider poses at 0..90° (5° steps) for the gap test
        var gapAngles = Enumerable.Range(0, 19).Select(i => i * 5f).ToArray();
        var armPoses = new List<(Collider c, Vector3 p, Quaternion r, float a)>();
        foreach (float a in gapAngles) {
            b.Arm.localRotation = Quaternion.Euler(a, 0f, 0f);
            foreach (var c in armCols) armPoses.Add((c, c.transform.position, c.transform.rotation, a));
        }
        SetArm(b, 0f);

        // inflated (r + 3 mm, half-height + 3 mm) convex hull of the Cylinder for the arm gap test
        float rad = 0.5f * CbModelLs.x * camLs.x * parent.lossyScale.x, half = 1f * CbModelLs.y * camLs.y * parent.lossyScale.y;
        float kr = (rad + CbGap) / rad, kh = (half + CbGap) / half;
        var inflated = mv.Select(v => new Vector3(v.x * kr, v.y * kh, v.z * kr)).ToArray();
        var temps = new List<Object>();
        var hullGo = new GameObject("OurTeamBuilder_tmp_camhull");
        SceneManager.MoveGameObjectToScene(hullGo, b.Go.scene);
        hullGo.hideFlags = HideFlags.HideAndDontSave;
        temps.Add(hullGo);
        var hull = hullGo.AddComponent<MeshCollider>();
        var hullMesh = new Mesh { hideFlags = HideFlags.HideAndDontSave };
        temps.Add(hullMesh);
        var tris = mesh.triangles;
        Log($"  camera model: radius {rad * 1000f:0.#} mm, half-length {half * 1000f:0.#} mm; gap hull scale radial {kr:0.###} axial {kh:0.###}");

        bool GapOk(CbCand s, out string why) {
            var m = ModelToWorld(s.R, s.Rot);
            hullMesh.Clear();
            hullMesh.vertices = inflated.Select(v => m.MultiplyPoint3x4(v)).ToArray();
            hullMesh.triangles = tris;
            hullMesh.RecalculateBounds();
            hull.enabled = false; hull.sharedMesh = null; hull.convex = true; hull.sharedMesh = hullMesh; hull.enabled = true;
            foreach (var (c, p, r, a) in armPoses)
                if (Physics.ComputePenetration(hull, Vector3.zero, Quaternion.identity, c, p, r, out _, out float d) && d > 0f) { why = $"arm '{c.name}' within 3 mm at {a}° (pen {d * 1000f:0.#} mm)"; return false; }
            why = null; return true;
        }

        var yawSets = new[] { new[] { 0f }, new[] { 2f, 4f, 6f } };
        List<CbCand> passed = null;
        try {
            // pixel proxies: non-arm once (arm 0°), arm per check angle
            var tmpPx = new List<Object>();
            List<ViewProxy> nonArm = null;
            var armPx = new List<List<ViewProxy>>();
            foreach (float a in CbPxAngles) {
                SetArm(b, a);
                var px = MakeViewProxies(b, tmpPx);
                if (nonArm == null) nonArm = px.Where(p => !p.IsArm).ToList();
                armPx.Add(px.Where(p => p.IsArm).ToList());
            }
            SetArm(b, 0f);
            Sync();
            temps.AddRange(tmpPx);
            Log($"  view proxies: {nonArm.Count} non-arm, {armPx[0].Count} arm per angle");

            foreach (var yaws in yawSets) {
                var geo = new List<CbCand>();
                int total = 0, nBox = 0, nLens = 0, nSunk = 0, nGap = 0;
                float bestSunk = 0f; CbCand bestSunkC = null;
                var boxFail = new Dictionary<string, int> { ["z"] = 0, ["x"] = 0, ["y"] = 0 };
                for (int ix = 0; ix <= 16; ix++)
                for (int iy = 0; iy <= 20; iy++)
                for (int iz = 0; iz <= 16; iz++)
                foreach (float pitch in CbPitches)
                foreach (float yaw in yaws) {
                    total++;
                    var rp = new Vector3(0.095f + 0.005f * ix, 0.045f + 0.005f * iy, 0.185f + 0.005f * iz);
                    var s = new CbCand { R = rp, Pitch = pitch, Yaw = yaw };
                    var m = ModelToWorld(rp, s.Rot);
                    var w2r = b.Root.worldToLocalMatrix * m;
                    Vector3 mn = Vector3.one * 9f, mx = -Vector3.one * 9f;
                    foreach (var v in mv) { var q = w2r.MultiplyPoint3x4(v); mn = Vector3.Min(mn, q); mx = Vector3.Max(mx, q); }
                    s.Min = mn; s.Max = mx;
                    if (mx.z > CbMaxZ) { boxFail["z"]++; continue; }
                    if (mx.x > CbMaxX) { boxFail["x"]++; continue; }
                    if (mn.y < CbMinY) { boxFail["y"]++; continue; }
                    nBox++;
                    var lens = b.Root.TransformPoint(rp);
                    if (own.Any(c => Inside(c, lens))) continue;
                    nLens++;
                    int sunk = 0, need = Mathf.CeilToInt(CbSunkMin * mv.Length);
                    for (int i = 0; i < mv.Length; i++) {
                        var wp = m.MultiplyPoint3x4(mv[i]);
                        if (armour.Any(c => Inside(c, wp))) sunk++;
                        if (sunk + (mv.Length - 1 - i) < need) break;
                    }
                    s.Sunk = sunk / (float)mv.Length;
                    if (s.Sunk > bestSunk) { bestSunk = s.Sunk; bestSunkC = s; }
                    if (s.Sunk < CbSunkMin) continue;
                    nSunk++;
                    geo.Add(s);
                }
                float PitchDev(float p) => p < 8f ? 8f - p : p > 10f ? p - 10f : 0f;
                foreach (var s in geo) s.Pre = Mathf.Abs(s.R.x) * 1000f + 2f * PitchDev(s.Pitch) + Mathf.Abs(s.Yaw) + Mathf.Abs(s.Sunk - 0.6f);
                geo = geo.OrderBy(s => s.Pre).ToList();
                var gapFails = new Dictionary<string, int>();
                var gapOk = new List<CbCand>();
                foreach (var s in geo) {
                    if (GapOk(s, out var why)) gapOk.Add(s);
                    else { var k = why.Split('(')[0]; gapFails[k] = gapFails.TryGetValue(k, out var n0) ? n0 + 1 : 1; }
                }
                nGap = gapOk.Count;
                Log($"[yaw {string.Join("/", yaws)}] {total} poses: verts box ok {nBox} (fail z {boxFail["z"]}, x {boxFail["x"]}, y {boxFail["y"]}), lens outside colliders {nLens}, sunk >= 40% {nSunk} (best sunk {bestSunk * 100f:0}% at {(bestSunkC != null ? bestSunkC.ToString() : "-")}), arm gap >= 3 mm {nGap} — {watch.Elapsed.TotalSeconds:0} s");
                foreach (var kv in gapFails.OrderByDescending(k => k.Value).Take(6)) Log($"    gap fail: {kv.Key} x{kv.Value}");
                for (int iy = 0; iy <= 20; iy += 2) {
                    float y = 0.045f + 0.005f * iy;
                    var row = gapOk.Where(s => Mathf.Abs(s.R.y - y) < 1e-4f).ToList();
                    if (row.Count > 0) Log($"    y {y:0.###}: {row.Count} gap-ok, x {row.Min(s => s.R.x):0.###}..{row.Max(s => s.R.x):0.###}, z {row.Min(s => s.R.z):0.###}..{row.Max(s => s.R.z):0.###}, sunk {row.Min(s => s.Sunk) * 100f:0}..{row.Max(s => s.Sunk) * 100f:0}%");
                }

                // pixels: every gap-ok pose, in preference order, early abort on the first forbidden pixel
                passed = new List<CbCand>();
                int evaluated = 0, failNonArm = 0, failArm0 = 0, failArm45 = 0;
                var nearMiss = new List<CbCand>();
                foreach (var s in gapOk) {
                    evaluated++;
                    var pos = b.Root.TransformPoint(s.R);
                    var rot = b.Root.rotation * s.Rot;
                    s.NonArm = PixelsUpTo(pos, rot, CamSize, nonArm, CbNear, 0);
                    if (s.NonArm > 0) { failNonArm++; nearMiss.Add(s); continue; }
                    s.Arm[0] = PixelsUpTo(pos, rot, CamSize, armPx[0], CbNear, 0);
                    if (s.Arm[0] > 0) { failArm0++; continue; }
                    s.Arm[1] = PixelsUpTo(pos, rot, CamSize, armPx[1], CbNear, 0);
                    if (s.Arm[1] > 0) { failArm45++; continue; }
                    for (int k = 2; k < 5; k++) s.Arm[k] = Pixels(pos, rot, CamSize, armPx[k], 90f, CbNear);
                    s.Score = 100f * PitchDev(s.Pitch) + s.Pre + s.ArmRest / 200f;   // pitch nearest 8..10° first (8..12° have no clean frame: the plow fills the bottom rows), then minimal |x|
                    passed.Add(s);
                }
                Log($"  pixels: evaluated {evaluated} of {gapOk.Count}: non-arm fail {failNonArm}, arm@0° fail {failArm0}, arm@45° fail {failArm45}, PASS {passed.Count} — {watch.Elapsed.TotalSeconds:0} s");
                foreach (float pitch in CbPitches) {
                    var pp = passed.Where(s => s.Pitch == pitch).OrderBy(s => Mathf.Abs(s.R.x)).ThenBy(s => s.ArmRest).ToList();
                    Log($"    pitch {pitch}°: {pp.Count} pass{(pp.Count > 0 ? $"; min |x| {pp[0]}" : "")}");
                }
                foreach (float pitch in CbPitches.Where(p => p >= 8f)) {
                    var miss = nearMiss.Where(s => s.Pitch == pitch).Take(60).ToList();
                    foreach (var s in miss) { var pos = b.Root.TransformPoint(s.R); var rot = b.Root.rotation * s.Rot; s.NonArm = Pixels(pos, rot, CamSize, nonArm, 90f, CbNear); }
                    foreach (var s in miss.OrderBy(s => s.NonArm).Take(3)) {
                        var pos = b.Root.TransformPoint(s.R); var rot = b.Root.rotation * s.Rot;
                        var hitBy = nonArm.Select(p => (p, n: Pixels(pos, rot, CamSize, new[] { p }, 90f, CbNear))).Where(t => t.n > 0).Select(t => $"{t.p.Src.transform.parent.name}/{t.p.Src.name}:{t.n}");
                        Log($"    pitch {pitch}° near-miss {s} <- {string.Join(", ", hitBy)}");
                    }
                }
                if (passed.Count == 0) {
                    foreach (var s in nearMiss.Take(8)) {
                        var pos = b.Root.TransformPoint(s.R); var rot = b.Root.rotation * s.Rot;
                        s.NonArm = Pixels(pos, rot, CamSize, nonArm, 90f, CbNear);
                        var hitBy = nonArm.Select(p => (p, n: Pixels(pos, rot, CamSize, new[] { p }, 90f, CbNear))).Where(t => t.n > 0).Select(t => $"{t.p.Src.name}:{t.n}");
                        Log($"    near-miss {s} <- {string.Join(", ", hitBy)}");
                    }
                    continue;
                }
                var ranked = passed.OrderBy(s => s.Score).ToList();
                Log($"  top candidates (score = 100*pitch dev + |x| mm + 2*pitch dev from 8..10° + |yaw| + |sunk-60%| + arm px(65+70+90)/200):");
                foreach (var s in ranked.Take(15)) Log("    " + s);
                best = ranked[0];
                break;
            }
        } finally {
            foreach (var t in temps) if (t != null) Object.DestroyImmediate(t);
            SetArm(b, 0f);
        }
        if (best == null) { Log("!! no camera pose satisfies all hard requirements (nothing changed)"); return false; }
        Log($"CHOSEN: {best}");
        return true;
    }

    /// Pixels() with early exit once more than `max` pixels are hit (returns max + 1 then).
    static int PixelsUpTo(Vector3 pos, Quaternion rot, int n, List<ViewProxy> proxies, float near, int max) {
        var cols = proxies.Select(p => p.Col).ToList();
        float t = Mathf.Tan(0.25f * Mathf.PI);
        int count = 0;
        for (int j = 0; j < n; j++)
        for (int i = 0; i < n; i++) {
            var d = new Vector3(((i + 0.5f) / n * 2f - 1f) * t, ((j + 0.5f) / n * 2f - 1f) * t, 1f);
            float len = d.magnitude;
            var ray = new Ray(pos, rot * (d / len));
            foreach (var c in cols)
                if (c.Raycast(ray, out var h, 10f) && h.distance > near * len) { if (++count > max) return count; break; }
        }
        return count;
    }

    // ------------------------------------------------------------------ full check of the current camera pose
    static bool CamLog(Bot b, Transform model, float camNear, string tag) {
        bool ok = true;
        SetArm(b, 0f);
        var rp = b.Root.InverseTransformPoint(b.Cam.position);
        var re = (Quaternion.Inverse(b.Root.rotation) * b.Cam.rotation).eulerAngles;
        bool tpl = (model.localPosition - CbModelLp).sqrMagnitude < 1e-10f && Quaternion.Angle(model.localRotation, CbModelLr) < 0.01f && (model.localScale - CbModelLs).sqrMagnitude < 1e-10f;
        Log($"[{tag}] lens robot {V(rp)} euler {V(re)}; model at template pose: {tpl} (lp {V(model.localPosition)} le {V(model.localEulerAngles)} ls {V(model.localScale)})");
        ok &= tpl;
        float dist = CamDist(b, out var from, out var to, out var colName);
        Log($"[{tag}] validator CamDist {dist * 1000f:0.###} mm to '{colName}' (limit 2 mm, ours <= 1 mm) {(dist <= CbMaxDist ? "OK" : "!! FAIL")}");
        ok &= dist <= CbMaxDist;
        var verts = CamVerts(b);
        var rv = verts.Select(v => b.Root.InverseTransformPoint(v)).ToList();
        Vector3 mn = new Vector3(rv.Min(v => v.x), rv.Min(v => v.y), rv.Min(v => v.z)), mx = new Vector3(rv.Max(v => v.x), rv.Max(v => v.y), rv.Max(v => v.z));
        var armour = MountCols(b);
        int sunk = verts.Count(v => armour.Any(c => Inside(c, v)));
        var sunkBy = armour.Select(c => $"{c.transform.parent.name}/{c.name}:{verts.Count(v => Inside(c, v))}").Where(s => !s.EndsWith(":0"));
        bool box = mx.z <= CbMaxZ + 1e-5f && mx.x <= CbMaxX + 1e-5f && mn.y >= CbMinY - 1e-5f;
        Log($"[{tag}] {verts.Count} model verts robot min {V(mn)} max {V(mx)} (max z <= 0.295, max x <= 0.200, min y >= 0.020: {(box ? "OK" : "!! FAIL")}); " +
            $"inside armour {sunk}/{verts.Count} = {100f * sunk / verts.Count:0}% ({string.Join(", ", sunkBy)}) {(sunk >= CbSunkMin * verts.Count ? "OK" : "!! FAIL")}");
        ok &= box && sunk >= CbSunkMin * verts.Count;
        var own = OwnRayColliders(b, true);
        var lensIn = own.Where(c => Inside(c, b.Cam.position)).Select(c => c.name).ToList();
        float lensClear = own.Where(c => !lensIn.Contains(c.name)).Min(c => (Physics.ClosestPoint(b.Cam.position, c, c.transform.position, c.transform.rotation) - b.Cam.position).magnitude);
        Log($"[{tag}] lens inside colliders: {(lensIn.Count == 0 ? "none OK" : "!! " + string.Join(", ", lensIn))}; nearest own collider {lensClear * 1000f:0.#} mm");
        ok &= lensIn.Count == 0;

        // arm gap: vertex distances both ways (approximate) + 3 mm inflated-hull test (exact, conservative)
        var armCols = b.Go.GetComponentsInChildren<Collider>(true).Where(c => c.enabled && !c.isTrigger && !(c is WheelCollider) && b.IsArm(c)).ToList();
        var mesh = model.GetComponent<MeshFilter>().sharedMesh;
        var temps = new List<Object>();
        try {
            var hullGo = new GameObject("OurTeamBuilder_tmp_camhull_log");
            SceneManager.MoveGameObjectToScene(hullGo, b.Go.scene);
            hullGo.hideFlags = HideFlags.HideAndDontSave; temps.Add(hullGo);
            var hull = hullGo.AddComponent<MeshCollider>();
            var hm = new Mesh { hideFlags = HideFlags.HideAndDontSave }; temps.Add(hm);
            hm.vertices = mesh.vertices.Select(v => model.TransformPoint(v)).ToArray(); hm.triangles = mesh.triangles; hm.RecalculateBounds();
            hull.convex = true; hull.sharedMesh = hm;
            float minGap = 9f; string minAt = "";
            var parts = new List<string>();
            for (int a = 0; a <= 90; a += 5) {
                b.Arm.localRotation = Quaternion.Euler(a, 0f, 0f);
                float g = 9f;
                foreach (var c in armCols) {
                    bool pen = Physics.ComputePenetration(hull, Vector3.zero, Quaternion.identity, c, c.transform.position, c.transform.rotation, out _, out float pd) && pd > 0f;
                    if (pen) { g = -pd; continue; }
                    foreach (var v in verts) g = Mathf.Min(g, (Physics.ClosestPoint(v, c, c.transform.position, c.transform.rotation) - v).magnitude);
                    if (c is MeshCollider mc && mc.sharedMesh != null)
                        foreach (var v in Verts(mc.sharedMesh)) { var w = c.transform.TransformPoint(v); g = Mathf.Min(g, (Physics.ClosestPoint(w, hull, Vector3.zero, Quaternion.identity) - w).magnitude); }
                }
                if (g < minGap) { minGap = g; minAt = a + "°"; }
                if (a % 15 == 0) parts.Add($"{a}°:{g * 1000f:0.#}");
            }
            SetArm(b, 0f);
            Log($"[{tag}] Cylinder <-> arm gap (mm, vertex-based) {string.Join(" ", parts)}; min {minGap * 1000f:0.#} mm at {minAt} {(minGap >= CbGap ? "OK" : "!! FAIL")}");
            ok &= minGap >= CbGap;
        } finally { foreach (var t in temps) if (t != null) Object.DestroyImmediate(t); }

        // pixels
        var tmp = new List<Object>();
        var lines = new List<string>();
        bool pxOk = true;
        try {
            foreach (float a in CbLogAngles) {
                SetArm(b, a);
                foreach (var t in tmp) if (t != null) Object.DestroyImmediate(t);
                tmp.Clear();
                var px = MakeViewProxies(b, tmp);
                Sync();
                int all = Pixels(b.Cam.position, b.Cam.rotation, CamSize, px, 90f, CbNear);
                int nonArm = Pixels(b.Cam.position, b.Cam.rotation, CamSize, px.Where(p => !p.IsArm), 90f, CbNear);
                int real = Mathf.Abs(camNear - CbNear) > 1e-5f ? Pixels(b.Cam.position, b.Cam.rotation, CamSize, px, 90f, camNear) : all;
                lines.Add($"{a}°: own {all} (non-arm {nonArm}{(real != all ? $", at camera near {camNear}: {real}" : "")})");
                pxOk &= nonArm == 0 && ((a != 0f && a != 45f) || all == 0);
            }
        } finally { foreach (var t in tmp) if (t != null) Object.DestroyImmediate(t); SetArm(b, 0f); }
        Log($"[{tag}] RobotView {CamSize}x{CamSize} own px of {CamSize * CamSize} — {string.Join("; ", lines)} {(pxOk ? "OK" : "!! FAIL")}");
        ok &= pxOk;
        Log($"[{tag}] hard requirements: {(ok ? "ALL OK" : "NOT MET")}");
        return ok;
    }

    static bool SameCamera(GameObject a, GameObject b) {
        Transform Cam(GameObject g) => g.GetComponentsInChildren<Camera>(true).FirstOrDefault(c => c.CompareTag("RobotCamera"))?.transform;
        Transform ca = Cam(a), cb = Cam(b);
        if (ca == null || cb == null) { Log($"!! camera missing on {(ca == null ? a.name : b.name)}"); return false; }
        Transform ma = ca.Find("Cylinder"), mb = cb.Find("Cylinder");
        bool same = (a.transform.InverseTransformPoint(ca.position) - b.transform.InverseTransformPoint(cb.position)).sqrMagnitude < 1e-10f
            && Quaternion.Angle(Quaternion.Inverse(a.transform.rotation) * ca.rotation, Quaternion.Inverse(b.transform.rotation) * cb.rotation) < 0.01f
            && ma != null && mb != null && (ma.localPosition - mb.localPosition).sqrMagnitude < 1e-10f && Quaternion.Angle(ma.localRotation, mb.localRotation) < 0.01f
            && (ma.localScale - mb.localScale).sqrMagnitude < 1e-10f;
        var mr = mb != null ? mb.GetComponent<MeshRenderer>() : null;
        Log($"camera {b.name} vs {a.name}: {(same ? "same pose" : "!! DIFFERENT")} (Cylinder renderer {(mr == null ? "none" : mr.enabled ? "on" : "off")})");
        return same;
    }

    // ------------------------------------------------------------------ Fenrir_Robot: camera pose + ConstructionView renderers off
    static bool SyncFenrirCam(ValidationRules rules, Vector3 camLp, Quaternion camLr) {
        string path = OurTeamFenrirSplit.FenrirRobotPath;
        if (AssetDatabase.LoadAssetAtPath<GameObject>(path) == null) { Log("!! missing " + path); return false; }
        var root = PrefabUtility.LoadPrefabContents(path);
        try {
            var b = Bind(root);
            var model = b.Cam != null ? b.Cam.Find("Cylinder") : null;
            if (model == null) { Log("!! Fenrir: RobotCameraSensor/Cylinder missing"); return false; }
            b.Cam.localPosition = camLp; b.Cam.localRotation = camLr;
            model.localPosition = CbModelLp; model.localRotation = CbModelLr; model.localScale = CbModelLs;
            int cv = LayerMask.NameToLayer("ConstructionView"), n = 0, was = 0;
            foreach (var mr in root.GetComponentsInChildren<MeshRenderer>(true)) {
                if (mr.gameObject.layer != cv) continue;
                n++; if (mr.enabled) was++;
                mr.enabled = false;
            }
            int other = root.GetComponentsInChildren<Renderer>(true).Count(r => r.gameObject.layer == cv && !(r is MeshRenderer) && r.enabled);
            int filters = root.GetComponentsInChildren<MeshFilter>(true).Count(f => f.gameObject.layer == cv && f.sharedMesh != null);
            Log($"Fenrir: camera lp {V(camLp)} le {V(camLr.eulerAngles)}; ConstructionView MeshRenderers disabled {n} (were enabled {was}); MeshFilters with mesh kept {filters}; other enabled ConstructionView renderers {other}; skin {(root.transform.Find("FenrirSkin") != null)}");
            Resync(b);
            float dist = CamDist(b, out _, out _, out var colName);
            Log($"Fenrir: validator CamDist {dist * 1000f:0.###} mm to '{colName}'");
            if (dist > CbMaxDist) return false;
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

    // ------------------------------------------------------------------ PNGs
    static bool CamBarrelRender() {
        string dir = Path.Combine(Directory.GetCurrentDirectory(), "Logs");
        Directory.CreateDirectory(dir);
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        var lightGo = new GameObject("Sun");
        var light = lightGo.AddComponent<Light>();
        light.type = LightType.Directional; light.intensity = 1.2f; light.shadows = LightShadows.Soft;
        lightGo.transform.rotation = Quaternion.Euler(50f, -35f, 0f);
        RenderSettings.ambientMode = AmbientMode.Flat;
        RenderSettings.ambientLight = new Color(0.55f, 0.55f, 0.58f);

        var floor = GameObject.CreatePrimitive(PrimitiveType.Plane);
        floor.transform.localScale = Vector3.one * 0.4f;
        var fm = new Material(Shader.Find("Universal Render Pipeline/Lit"));
        fm.SetColor("_BaseColor", new Color(0.85f, 0.85f, 0.85f));
        floor.GetComponent<Renderer>().sharedMaterial = fm;

        bool ok = true;
        ok &= RenderBarrel(TriPath, Path.Combine(dir, "cam_barrel_front34.png"));
        ok &= RenderBarrel(OurTeamFenrirSplit.FenrirRobotPath, Path.Combine(dir, "cam_barrel_front34_Fenrir.png"));
        Object.DestroyImmediate(floor);
        ok &= RenderAgentView(dir);
        return ok;
    }

    static bool RenderBarrel(string prefabPath, string file) {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
        if (prefab == null) { Log("!! render: missing " + prefabPath); return false; }
        var bot = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
        try {
            bot.transform.position = new Vector3(0f, 0.095f, 0f);   // wheel contact on the plane at y = 0
            var cam = bot.GetComponentsInChildren<Camera>(true).First(c => c.CompareTag("RobotCamera")).transform;
            var model = cam.Find("Cylinder");
            var focus = model != null ? model.position : cam.position;
            var camGo = new GameObject("ShotCam");
            try {
                var c = camGo.AddComponent<Camera>();
                c.fieldOfView = 30f; c.nearClipPlane = 0.02f; c.farClipPlane = 20f;
                c.clearFlags = CameraClearFlags.SolidColor; c.backgroundColor = new Color(0.75f, 0.78f, 0.82f);
                c.cullingMask = ~(1 << 6);                                    // tournament cameras: everything but RobotView
                var dir = (bot.transform.right * 0.75f + Vector3.up * 0.45f + bot.transform.forward * 1f).normalized;
                camGo.transform.position = focus + dir * 0.75f;
                camGo.transform.LookAt(focus);
                Shot(c, 1280, 800, file, 1);
                Log($"wrote {file} ({prefab.name}, barrel at {V(bot.transform.InverseTransformPoint(focus))}, Cylinder renderer {(model != null && model.GetComponent<MeshRenderer>().enabled ? "on" : "off")})");
            } finally { Object.DestroyImmediate(camGo); }
        } finally { Object.DestroyImmediate(bot); }
        return true;
    }

    static bool RenderAgentView(string dir) {
        var arenaP = AssetDatabase.LoadAssetAtPath<GameObject>(OurTeamHomeArena.HomePath);
        var triP = AssetDatabase.LoadAssetAtPath<GameObject>(TriPath);
        var enemyP = AssetDatabase.LoadAssetAtPath<GameObject>(Tri1Path);
        if (arenaP == null || triP == null || enemyP == null) { Log("!! agent view: missing arena / robots"); return false; }
        var arena = (GameObject)PrefabUtility.InstantiatePrefab(arenaP);
        GameObject me = null, enemy = null;
        try {
            arena.transform.position = Vector3.zero;
            var home = Turnaj.TeamValidation.Find(arena, Turnaj.SpawnSide.Home);
            var guest = Turnaj.TeamValidation.Find(arena, Turnaj.SpawnSide.Guest);
            if (home == null || guest == null) { Log("!! agent view: spawn markers missing"); return false; }
            me = (GameObject)PrefabUtility.InstantiatePrefab(triP);
            enemy = (GameObject)PrefabUtility.InstantiatePrefab(enemyP);
            me.transform.SetPositionAndRotation(home.transform.position + Vector3.up * 0.022f, Quaternion.Euler(0f, home.transform.eulerAngles.y, 0f));
            enemy.transform.SetPositionAndRotation(guest.transform.position + Vector3.up * 0.022f, Quaternion.Euler(0f, guest.transform.eulerAngles.y, 0f));
            // move the enemy closer (1.2 m ahead) so it is readable at 32x32
            var fwd = me.transform.forward;
            enemy.transform.position = me.transform.position + fwd * 1.2f;
            enemy.transform.rotation = Quaternion.LookRotation(-fwd, Vector3.up);
            Physics.SyncTransforms();
            var robotCam = me.GetComponentsInChildren<Camera>(true).First(c => c.CompareTag("RobotCamera"));
            var arm = me.GetComponentsInChildren<ArmComponent>(true).First().transform;
            var camGo = new GameObject("AgentShot");
            try {
                var c = camGo.AddComponent<Camera>();
                c.CopyFrom(robotCam);
                c.cullingMask = VisionLayers.AgentCameraMask;
                Log($"agent view camera: fov {c.fieldOfView} near {c.nearClipPlane} mask {c.cullingMask} clear {c.clearFlags}; robot at {V(me.transform.position)} facing {V(fwd)}, enemy 1.2 m ahead");
                foreach (var (deg, suffix) in new[] { (70f, ""), (0f, "_arm0"), (90f, "_arm90") }) {
                    arm.localRotation = Quaternion.Euler(deg, 0f, 0f);
                    camGo.transform.SetPositionAndRotation(robotCam.transform.position, robotCam.transform.rotation);
                    Shot(c, CamSize, CamSize, Path.Combine(dir, $"cam_agent_view{suffix}.png"), 8);
                    if (deg == 70f) Shot(c, 256, 256, Path.Combine(dir, "cam_agent_view_256.png"), 1);
                }
                Log($"wrote {dir}\\cam_agent_view.png (32x32 x8, arm at rest 70°) + cam_agent_view_256.png + _arm0 / _arm90");
            } finally { Object.DestroyImmediate(camGo); }
        } finally {
            if (me != null) Object.DestroyImmediate(me);
            if (enemy != null) Object.DestroyImmediate(enemy);
            Object.DestroyImmediate(arena);
        }
        return true;
    }

    /// Renders `c` at w x h and writes a PNG upscaled by an integer factor (nearest neighbour).
    static void Shot(Camera c, int w, int h, string file, int up) {
        var rt = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32);
        var old = c.targetTexture;
        c.targetTexture = rt;
        c.Render();
        RenderTexture.active = rt;
        var tex = new Texture2D(w, h, TextureFormat.RGB24, false);
        tex.ReadPixels(new Rect(0, 0, w, h), 0, 0); tex.Apply();
        RenderTexture.active = null;
        c.targetTexture = old;
        var outTex = tex;
        if (up > 1) {
            outTex = new Texture2D(w * up, h * up, TextureFormat.RGB24, false);
            var src = tex.GetPixels32();
            var dst = new Color32[w * up * h * up];
            for (int y = 0; y < h * up; y++) for (int x = 0; x < w * up; x++) dst[y * w * up + x] = src[(y / up) * w + x / up];
            outTex.SetPixels32(dst); outTex.Apply();
        }
        File.WriteAllBytes(file, outTex.EncodeToPNG());
        if (outTex != tex) Object.DestroyImmediate(outTex);
        Object.DestroyImmediate(tex); rt.Release(); Object.DestroyImmediate(rt);
    }
}

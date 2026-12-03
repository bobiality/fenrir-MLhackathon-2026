// OurTeamMount — re-mounts the RobotCamera and the ButtMarker on the saved Bot_v1_* prefabs WITHOUT rebuilding the robot.
//
// Organiser rulings (27.11 evening):
//  * the camera must be attached to the robot body (its housing must touch it, it may not float);
//  * the ButtMarker SPHERE must not touch the body, the marker PIPE is the mandatory connector and must enter the body
//    (fully sunk or a short visible stub are both fine).
// Only Transform values of the camera and of the ButtMarker root change; nothing is added to the prefabs.
//
// Menu:  AI Jam/OurTeam/3. Mount Camera & ButtMarker
// Batch: Unity -batchmode -quit -projectPath <p> -executeMethod OurTeamBuilder.BatchMountCameraAndButt

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using AIJam.Validation;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using Debug = UnityEngine.Debug;
using Object = UnityEngine.Object;

public static partial class OurTeamBuilder {
    const float CamContactMin = 0.001f, CamContactMax = 0.008f;   // housing must sink 1–8 mm into body/battery
    const float SphereMinGap = 0.004f;                            // sphere stays >= 4 mm away from every own solid
    const float PipeMinPen = 0.003f;                              // pipe enters body/battery by >= 3 mm

    [MenuItem("AI Jam/OurTeam/3. Mount Camera & ButtMarker")]
    public static void MountMenu() => MountCameraAndButt();
    public static void BatchMountCameraAndButt() => MountCameraAndButt();

    static void MountCameraAndButt() {
        R = new StringBuilder();
        var rules = LoadRules();
        Log($"OurTeamMount report — {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
        var paths = new[] { OutDir + "/Bot_v1_TriShield.prefab", OutDir + "/Bot_v1_SideSkirt.prefab" };
        foreach (var path in paths) {
            if (AssetDatabase.LoadAssetAtPath<GameObject>(path) == null) { Log($"!! {path} missing"); continue; }
            Log(""); Log($"==================== {path}");
            var root = PrefabUtility.LoadPrefabContents(path);
            var temps = new List<Object>();
            try {
                Sync();
                var b = Bind(root);
                var armRot = b.Arm != null ? b.Arm.localRotation : Quaternion.identity;
                SetArm(b, 0f);
                MountButt(b);
                SetArm(b, 0f);
                MountCamera(b, temps, Path.GetFileNameWithoutExtension(path));
                if (b.Arm != null) b.Arm.localRotation = armRot;
                Resync(b);
                foreach (var o in temps) if (o != null) Object.DestroyImmediate(o);
                temps.Clear();
                PrefabUtility.SaveAsPrefabAsset(root, path);
            } catch (Exception e) {
                Log($"!! crashed: {e}"); Debug.LogException(e);
            } finally {
                foreach (var o in temps) if (o != null) Object.DestroyImmediate(o);
                PrefabUtility.UnloadPrefabContents(root);
            }
        }
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        Log(""); Log("==================== VALIDATION (Turnaj.TeamValidation.RobotCheck)");
        foreach (var path in paths) {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (prefab == null) continue;
            var findings = Turnaj.TeamValidation.RobotCheck(prefab, rules);
            int e = findings.Count(f => f.Severity == Severity.Error), w = findings.Count(f => f.Severity == Severity.Warning);
            int unexpected = findings.Count(f => f.Severity != Severity.Info && !IsMissingModel(f));
            Log(Findings.Report($"{prefab.name} RobotCheck", findings));
            Log($"  => {prefab.name}: {e} errors, {w} warnings, unexpected {unexpected}");
            var r2 = PrefabUtility.LoadPrefabContents(path);
            try { Sync(); var b = Bind(r2); SetArm(b, 0f); ReportButt(b, "  [saved] "); ReportCamContact(b, "  [saved] "); }
            finally { PrefabUtility.UnloadPrefabContents(r2); }
        }
        WriteReport("OurTeamMount_report.txt", R.ToString());
    }

    // ------------------------------------------------------------------ helpers
    static List<Collider> SolidsOf(Bot b) {
        var bm = b.Root.Find("ButtMarker");
        return b.Go.GetComponentsInChildren<Collider>(true)
            .Where(c => c.enabled && c.gameObject.activeInHierarchy && !(c is WheelCollider) && !c.isTrigger && !b.IsSensor(c)
                        && (bm == null || !c.transform.IsChildOf(bm)))
            .ToList();
    }

    static float PenAt(Collider a, Vector3 pa, Quaternion ra, Collider c) =>
        Physics.ComputePenetration(a, pa, ra, c, c.transform.position, c.transform.rotation, out _, out float d) ? d : 0f;

    static float SphereGap(SphereCollider s, Collider c) {
        var center = s.transform.TransformPoint(s.center);
        float rad = s.radius * Mathf.Max(Mathf.Abs(s.transform.lossyScale.x), Mathf.Abs(s.transform.lossyScale.y), Mathf.Abs(s.transform.lossyScale.z));
        float pen = PenAt(s, s.transform.position, s.transform.rotation, c);
        if (pen > 0f) return -pen;
        if (c is MeshCollider mc && !mc.convex) return 1f;
        var cp = Physics.ClosestPoint(center, c, c.transform.position, c.transform.rotation);
        return (cp - center).magnitude - rad;
    }

    // ------------------------------------------------------------------ BUTT MARKER
    static void ParseButt(Bot b, out Transform marker, out SphereCollider sphere, out Collider pipe) {
        marker = b.Root.Find("ButtMarker"); sphere = null; pipe = null;
        if (marker == null) return;
        sphere = marker.GetComponentsInChildren<SphereCollider>(true).FirstOrDefault();
        var sp = sphere;
        pipe = marker.GetComponentsInChildren<Collider>(true).FirstOrDefault(c => c != sp && !(c is WheelCollider));
    }

    static void ReportButt(Bot b, string pre) {
        ParseButt(b, out var marker, out var sphere, out var pipe);
        if (marker == null || sphere == null || pipe == null) { Log(pre + "!! ButtMarker/sphere/pipe not found"); return; }
        var solids = SolidsOf(b);
        float gapBody = b.BodySolids.Where(c => c != null).Min(c => SphereGap(sphere, c));
        float gapAll = solids.Min(c => SphereGap(sphere, c));
        var nearest = solids.OrderBy(c => SphereGap(sphere, c)).First();
        float pipePen = b.BodySolids.Where(c => c != null).Max(c => PenAt(pipe, pipe.transform.position, pipe.transform.rotation, c));
        var pb = RBounds(b.Root, pipe); var sb = RBounds(b.Root, sphere);
        Log($"{pre}ButtMarker local {V(marker.localPosition)} euler {V(marker.localEulerAngles)}; sphere z {sb.min.z:0.###}..{sb.max.z:0.###} y {sb.center.y:0.###}; pipe z {pb.min.z:0.###}..{pb.max.z:0.###}");
        Log($"{pre}  sphere gap to body/battery {gapBody * 1000f:0.#} mm, to nearest own solid ({nearest.transform.name}) {gapAll * 1000f:0.#} mm; pipe penetration into body/battery {pipePen * 1000f:0.#} mm" +
            $"  => {(gapBody > 0f && gapAll > 0f && pipePen > 0.001f ? "OK" : "VIOLATION")}");
    }

    static void MountButt(Bot b) {
        ParseButt(b, out var marker, out var sphere, out var pipe);
        if (marker == null || sphere == null || pipe == null) { Log("!! ButtMarker: parts not found"); return; }
        ReportButt(b, "[before] ");
        var solids = SolidsOf(b);
        var bodies = b.BodySolids.Where(c => c != null).ToArray();
        // pipe axis (sphere -> pipe) in root space
        var sC = b.Root.InverseTransformPoint(sphere.transform.TransformPoint(sphere.center));
        var pC = b.Root.InverseTransformPoint(pipe.bounds.center);
        var axis = (pC - sC); axis.y = 0f; axis = axis.sqrMagnitude > 1e-8f ? axis.normalized : Vector3.forward;
        var orig = marker.localPosition;

        bool Ok(out float gap, out float pen) {
            gap = solids.Min(c => SphereGap(sphere, c));
            pen = bodies.Max(c => PenAt(pipe, pipe.transform.position, pipe.transform.rotation, c));
            return gap >= SphereMinGap && pen >= PipeMinPen;
        }
        if (Ok(out float g0, out float p0)) { Log($"ButtMarker: already OK (sphere gap {g0 * 1000f:0.#} mm, pipe in body {p0 * 1000f:0.#} mm) — unchanged."); return; }

        Vector3 best = orig; float bestCost = float.MaxValue; float bg = 0, bp = 0;
        for (float dy = -0.04f; dy <= 0.0401f; dy += 0.005f)
        for (float d = -0.15f; d <= 0.1501f; d += 0.002f) {
            var p = orig + axis * d + Vector3.up * dy;
            marker.localPosition = p;
            if (!Ok(out float g, out float pen)) continue;
            // prefer a short visible stub: smallest move, sphere just clear of the body
            float cost = Mathf.Abs(d) + 2f * Mathf.Abs(dy) + 0.2f * Mathf.Abs(g - 0.01f);
            if (cost < bestCost) { bestCost = cost; best = p; bg = g; bp = pen; }
        }
        marker.localPosition = best;
        if (bestCost == float.MaxValue) { marker.localPosition = orig; Log("!! ButtMarker: no pose found, kept as is."); return; }
        Resync(b);
        Log($"ButtMarker: moved {V(orig)} -> {V(best)} (Δ {(best - orig).magnitude * 100f:0.#} cm); sphere gap {bg * 1000f:0.#} mm, pipe in body {bp * 1000f:0.#} mm.");
        ReportButt(b, "[after] ");
    }

    // ------------------------------------------------------------------ CAMERA
    class MountCand { public Vector3 P; public float Pitch; public float Contact; public string Touch; public int Own8, Own16, Own32, Arm0, ArmRest; public string PerState = ""; public float Score; }

    static MeshCollider CamHousingProxy(Bot b, List<Object> temps, out Matrix4x4 camFromHousing) {
        camFromHousing = Matrix4x4.identity;
        var mf = b.Cam.GetComponentsInChildren<MeshFilter>(true).FirstOrDefault(m => m.sharedMesh != null);
        if (mf == null) return null;
        var camPose = Matrix4x4.TRS(b.Cam.position, b.Cam.rotation, Vector3.one);
        var m = camPose.inverse * mf.transform.localToWorldMatrix; camFromHousing = m;
        var src = mf.sharedMesh;
        var vs = src.vertices.Select(v => m.MultiplyPoint3x4(v)).ToArray();
        var mesh = new Mesh { hideFlags = HideFlags.HideAndDontSave, vertices = vs, triangles = src.triangles };
        mesh.RecalculateBounds();
        var go = new GameObject("OurTeamMount_tmp_cam");
        SceneManager.MoveGameObjectToScene(go, b.Go.scene);
        go.hideFlags = HideFlags.HideAndDontSave;
        var mc = go.AddComponent<MeshCollider>();
        mc.convex = true; mc.sharedMesh = mesh;
        temps.Add(go); temps.Add(mesh);
        return mc;
    }

    static void ReportCamContact(Bot b, string pre) {
        if (b.Cam == null) return;
        var temps = new List<Object>();
        try {
            var hous = CamHousingProxy(b, temps, out _);
            if (hous == null) { Log(pre + "camera housing mesh not found"); return; }
            float body = b.BodySolids.Where(c => c != null).Max(c => PenAt(hous, b.Cam.position, b.Cam.rotation, c));
            var others = SolidsOf(b).Where(c => !b.BodySolids.Contains(c)).Select(c => (c, d: PenAt(hous, b.Cam.position, b.Cam.rotation, c))).Where(t => t.d > 0f).ToList();
            Log($"{pre}Camera local {V(b.Cam.localPosition)} euler {V(b.Cam.localEulerAngles)}; housing sinks {body * 1000f:0.#} mm into body/battery" +
                $"{(others.Count > 0 ? "; also touches " + string.Join(", ", others.Select(t => $"{t.c.transform.name} {t.d * 1000f:0.#} mm")) : "")}  => {(body > 0f ? "ATTACHED" : "FLOATING")}");
        } finally { foreach (var o in temps) if (o != null) Object.DestroyImmediate(o); }
    }

    static void MountCamera(Bot b, List<Object> temps, string name) {
        if (b.Cam == null) { Log("!! Camera missing"); return; }
        var cam = b.Cam.GetComponent<Camera>();
        ReportCamContact(b, "[before] ");
        var hous = CamHousingProxy(b, temps, out _);
        if (hous == null) { Log("!! camera housing mesh not found"); return; }
        float fov = cam.fieldOfView, near = cam.nearClipPlane;
        Log($"Camera: fov {fov}, near {near}, housing proxy local bounds {V(hous.sharedMesh.bounds.min)}..{V(hous.sharedMesh.bounds.max)}");

        var proxies = MakeViewProxies(b, temps);
        var nonArm = proxies.Where(p => !p.IsArm).ToList();
        var armP = proxies.Where(p => p.IsArm).ToList();
        var solids = SolidsOf(b);
        var bodies = b.BodySolids.Where(c => c != null).ToList();
        var nonArmSolids = solids.Where(c => !b.IsArm(c)).ToList();

        var strict = SearchMount(b, hous, proxies, nonArm, armP, bodies, nonArmSolids, fov, near, "BODY/BATTERY");
        var loose = SearchMount(b, hous, proxies, nonArm, armP, nonArmSolids, nonArmSolids, fov, near, "ANY NON-ARM PART");
        var ranked = MountAnyPart ? loose : strict;
        if (ranked.Count == 0) { Log("!! Camera: no attached pose found; camera NOT changed."); return; }
        var best = ranked[0];
        var oldP = b.Cam.localPosition; var oldR = b.Cam.localEulerAngles;
        int oldOwn = Pixels(b.Cam.position, b.Cam.rotation, CamSize, nonArm, fov, near);
        b.Cam.localPosition = best.P;
        b.Cam.localRotation = Quaternion.Euler(best.Pitch, 0f, 0f);
        Resync(b);
        Log($"Camera APPLIED ({(MountAnyPart ? "any part" : "body/battery")}): {V(oldP)} pitch {oldR.x:0.#}° (own px {oldOwn}) -> {V(best.P)} pitch {best.Pitch}° (on {best.Touch}, sunk {best.Contact * 1000f:0.#} mm), own px {best.Own32}/1024, arm px by angle [{best.PerState}] of 1024.");
        ReportCamContact(b, "[after] ");
        RenderCamView(b, cam, name);
    }

    static readonly float[] ArmProbeAngles = { 0f, 15f, 30f, 45f, 60f, 75f, 90f };
    public static bool MountAnyPart = false;
    public static void BatchMountAny() { MountAnyPart = true; MountCameraAndButt(); }
    public static bool MountCenter = false;
    public static void BatchMountCenter() { MountAnyPart = true; MountCenter = true; MountCameraAndButt(); }

    static List<MountCand> SearchMount(Bot b, MeshCollider hous, List<ViewProxy> proxies, List<ViewProxy> nonArm, List<ViewProxy> armP,
                                       List<Collider> mounts, List<Collider> nonArmSolids, float fov, float near, string label) {
        var armCols = SolidsOf(b).Where(b.IsArm).ToList();
        var others = nonArmSolids.Where(c => !mounts.Contains(c)).ToList();
        SetArm(b, 0f);
        var env = RBounds(b.Root, mounts[0]);
        foreach (var c in mounts) { var bb = RBounds(b.Root, c); env.Encapsulate(bb.min); env.Encapsulate(bb.max); }
        env.Expand(0.12f);
        float[] pitches = { 0f, 5f, 10f, 15f, 20f, 25f, 30f };
        var cands = new List<MountCand>();
        int tested = 0;
        var up = b.Root.up;
        var xs = new List<float>();
        if (MountCenter) xs.Add(0f); else for (float xx = Mathf.Max(env.min.x, -0.25f); xx <= Mathf.Min(env.max.x, 0.25f) + 1e-4f; xx += 0.01f) xs.Add(xx);
        foreach (float x in xs)
        for (float y = Mathf.Max(env.min.y, 0.04f); y <= env.max.y + 1e-4f; y += 0.01f)
        for (float z = env.min.z; z <= env.max.z + 1e-4f; z += 0.01f) {
            var local = new Vector3(x, y, z);
            var world = b.Root.TransformPoint(local);
            bool near6 = false;
            foreach (var c in mounts)
                if ((Physics.ClosestPoint(world, c, c.transform.position, c.transform.rotation) - world).sqrMagnitude < 0.0036f) { near6 = true; break; }
            if (!near6) continue;
            if (nonArmSolids.Any(c => Inside(c, world))) continue;
            // sits ON a mount surface (first own solid straight below is a mount) and nothing of ours is above it
            var below = FirstHit(nonArmSolids, world, -up, 0.08f, out _);
            if (below == null || !mounts.Contains(below)) continue;
            if (FirstHit(nonArmSolids, world, up, 0.6f, out _) != null) continue;
            foreach (float pitch in pitches) {
                tested++;
                var rot = b.Root.rotation * Quaternion.Euler(pitch, 0f, 0f);
                float contact = mounts.Max(c => PenAt(hous, world, rot, c));
                if (contact < CamContactMin || contact > CamContactMax) continue;
                if (others.Any(c => PenAt(hous, world, rot, c) > 0.004f)) continue;
                cands.Add(new MountCand { P = local, Pitch = pitch, Contact = contact,
                    Touch = string.Join("+", mounts.Where(c => PenAt(hous, world, rot, c) > 0f).Select(c => PartCatalog.PartRootOf(c.transform) != null ? PartCatalog.PartRootOf(c.transform).name : c.transform.name).Distinct()) });
            }
        }
        Log($"[{label}] {cands.Count} attached, exposed-from-above poses of {tested} tested.");
        if (cands.Count == 0) return cands;
        var restOk = cands.ToList();
        foreach (float a in RestStates.Prepend(0f)) {
            SetArm(b, a);
            restOk.RemoveAll(s => armCols.Any(c => PenAt(hous, b.Root.TransformPoint(s.P), b.Root.rotation * Quaternion.Euler(s.Pitch, 0f, 0f), c) > 0.002f));
        }
        SetArm(b, 0f);
        Log($"[{label}] {restOk.Count} stay clear of the arm at 0/60/75/90°.");
        if (restOk.Count > 0) cands = restOk;

        Quaternion Rot(MountCand s) => b.Root.rotation * Quaternion.Euler(s.Pitch, 0f, 0f);
        foreach (var s in cands) s.Own8 = Pixels(b.Root.TransformPoint(s.P), Rot(s), 8, proxies, fov, near);
        var stage2 = cands.OrderBy(s => s.Own8 * 4 + Mathf.Abs(s.Pitch - 10f) * 0.1f).Take(400).ToList();
        foreach (var s in stage2) s.Own16 = Pixels(b.Root.TransformPoint(s.P), Rot(s), 16, proxies, fov, near);
        var stage3 = stage2.OrderBy(s => s.Own16 + Mathf.Abs(s.Pitch - 10f) * 0.05f).Take(40).Concat(stage2.GroupBy(r => r.Touch).Select(g => g.OrderBy(s => s.Own16).First())).Distinct().ToList();
        // arm pixels: FRESH proxies per arm angle (re-baking proxies in place returned stale arm meshes)
        var tmp = new List<Object>();
        foreach (var s in stage3) s.Own32 = Pixels(b.Root.TransformPoint(s.P), Rot(s), CamSize, nonArm, fov, near);
        foreach (float a in ArmProbeAngles) {
            SetArm(b, a);
            foreach (var o in tmp) if (o != null) Object.DestroyImmediate(o);
            tmp.Clear();
            var ap = MakeViewProxies(b, tmp).Where(p => p.IsArm).ToList(); Sync();
            foreach (var s in stage3) { int k = Pixels(b.Root.TransformPoint(s.P), Rot(s), CamSize, ap, fov, near); if (a == 0f) s.Arm0 = k; s.ArmRest += k; s.PerState += $" {a}°:{k}"; }
        }
        foreach (var o in tmp) if (o != null) Object.DestroyImmediate(o);
        SetArm(b, 0f);
        foreach (var s in stage3) s.Score = s.Own32 * 3f + 2f * s.ArmRest / ArmProbeAngles.Length + Mathf.Abs(s.Pitch - 10f) * 0.5f + Mathf.Abs(s.P.x) * 20f;
        var ranked = stage3.OrderBy(s => s.Score).ToList();
        Log($"[{label}] top candidates (own non-arm px @32x32 of 1024, sum arm px over rest 60/75/90° of 3072):");
        foreach (var s in ranked.Take(6).Concat(ranked.GroupBy(r => r.Touch).Select(g => g.First())).Distinct())
            Log($"   p {V(s.P)} pitch {s.Pitch}° on {s.Touch} {s.Contact * 1000f:0.#} mm | own {s.Own32}, arm px by angle [{s.PerState}], score {s.Score:0.#}");
        return ranked;
    }

    static void RenderCamView(Bot b, Camera cam, string name) {
        try {
            string dir = Path.Combine(Directory.GetCurrentDirectory(), "Logs");
            foreach (var (size, tag) in new[] { (32, "32"), (256, "256") }) {
                var rt = new RenderTexture(size, size, 24);
                var old = cam.targetTexture;
                cam.targetTexture = rt;
                cam.scene = b.Go.scene;
                cam.Render();
                RenderTexture.active = rt;
                var tex = new Texture2D(size, size, TextureFormat.RGB24, false);
                tex.ReadPixels(new Rect(0, 0, size, size), 0, 0); tex.Apply();
                RenderTexture.active = null;
                cam.targetTexture = old;
                File.WriteAllBytes(Path.Combine(dir, $"{name}_camview_{tag}.png"), tex.EncodeToPNG());
                Object.DestroyImmediate(tex); rt.Release(); Object.DestroyImmediate(rt);
            }
        } catch (Exception e) { Log("  (camera render skipped: " + e.Message + ")"); }
    }
}

// OurTeamFenrirSkin — builds the "Fenrir Unleashed" fancy model and hangs it on our robot prefabs.
//
// README 2.1 / 2.4: a fancy model lives in the TournamentView layer (9), is seen only by the tournament cameras and
// must have NO colliders. The skin therefore contains only engine components (Animator, SkinnedMeshRenderer,
// ParticleSystem) — no custom script, no collider, no Rigidbody — and nothing on the RobotView layer, so neither the
// physics nor the agent camera are affected. The only script is FenrirSkinDriver (visual only: reads the robot's
// Rigidbody / arm hinge, writes Animator parameters of the skin) — allowed by the organizers on 2026-11-28; the
// validator lists it as one "Custom script – review by hand" warning, which Attach accepts and reports.
//
// Animation (one Animator, parameters set by FenrirSkinDriver):
//   layer "Base"  (bones): Idle <-> Run by "Moving"; the gallop cadence follows "RunRate"
//   layer "Upper" (spine, chest, neck, head only): None -> Howl ("Howl" trigger) / Bite ("Bite" trigger) -> None
//   layer "FX"    (looks, GameObject toggles only): Bound (grey, cold chains) -> Ignite (flash + fireball at the
//                 peak of the howl) -> Unleashed (burning wolf, hot chains, fire); back to Bound when "Unleashed" is off
//
// Menu:  AI Jam/OurTeam/Skin/1. Build Fenrir skin prefab
//        AI Jam/OurTeam/Skin/2. Attach Fenrir to robots + validate
//        AI Jam/OurTeam/Skin/3. Hide basic look (white parts) + validate     <- only MeshRenderer.enabled of the
//        AI Jam/OurTeam/Skin/4. Show basic look                                 ConstructionView meshes; colliders untouched
//        AI Jam/OurTeam/Skin/5. Remove Fenrir from robots
// Batch: -executeMethod OurTeamFenrirSkin.BatchBuild | BatchAttach | BatchHideBasic | BatchShowBasic | BatchRemove | BatchPreview

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using AIJam.Validation;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

public static class OurTeamFenrirSkin {
    const string Dir = "Assets/OurTeam/Skin/Fenrir";
    const string FbxPath = Dir + "/Fenrir.fbx";
    const string PrefabPath = Dir + "/FenrirSkin.prefab";
    const string CtrlPath = Dir + "/Fenrir.controller";
    const string IntroPath = Dir + "/Fenrir_Intro.anim";
    const string RulesPath = "Assets/Validation/ValidationRules.asset";
    const string SkinName = "FenrirSkin";
    const string TournamentLayerName = "TournamentView";
    static readonly string[] Robots = {
        "Assets/OurTeam/Bot_v1_TriShield.prefab",
        "Assets/OurTeam/Bot_v1_TriShield_Team1.prefab",
    };

    // ---- look / placement knobs
    const float LengthFactor = 1.35f;    // wolf length = whole robot length (parts, without the arm) × this
    const float ForwardShift = 0.0f;     // metres, +Z = towards the robot's front
    const float GroundLift = 0.0f;       // metres above the lowest point of the chassis
    const float RunSpeed = 1.0f;         // animator speed of the run loop
    const float FurEmission = 3.0f;
    const float HowlBlendIn = 0.12f;     // s: blend into the howl (upper body)
    const float HowlIgnite = 0.5f;       // s into the howl clip (frames 36..84): head is up -> flash
    const float HowlExit = 1.33f;        // s into the howl clip: start blending back to idle / run
    const float HowlBlendOut = 0.3f;     // s
    const float IntroFlash = 0.28f;      // s: over-bright frame of the ignition
    const float IgniteLength = 1.3f;     // s: ignition FX clip (flash at HowlIgnite, fireball lives ~0.7 s)
    const float BiteBlend = 0.07f;       // s
    const float MoveBlend = 0.18f;       // s: idle <-> run
    // jaw flames: nudge of the emitters from the mouth corners (wolf metres) and the direction they lick (back = 1)
    // the corner of the mouth (start of the cheek) from the modelled teeth: behind the rear-most tooth, above the top of the teeth
    const float JawBack = 0.020f, JawLift = 0.022f;
    // painted eyes (decals on the sculpted surface): half extents of the decal quad in wolf metres (the almond fills
    // ~80 % of the width), the slant of the outer corner (degrees, up) and the lift off the fur
    const bool MirrorEyeR = true;
    const float PatchHalf = 0.0135f;      // half size of the fur patch over the painted R eyeball (opaque to 58 %, gone at 93 %)
    const float EyeHalfWidth = 0.0170f, EyeHalfHeight = 0.0135f, EyeSlant = 16f, EyeLift = 0.0009f, EyeDepth = 0.012f;
    const int EyeTexW = 256, EyeTexH = 204;
    const float TongueStretch = 2.2f;    // length / width the flame sheet is painted for (gen_flame_sheet.py)
    const string DriverName = nameof(FenrirSkinDriver);

    static StringBuilder R = new StringBuilder();
    static void Log(string s) { R.AppendLine(s); }

    // ================================================================== MENU / BATCH
    [MenuItem("AI Jam/OurTeam/Skin/1. Build Fenrir skin prefab")]
    public static void BuildMenu() { R = new StringBuilder(); Build(); Flush("FenrirSkin_build.txt"); }

    [MenuItem("AI Jam/OurTeam/Skin/2. Attach Fenrir to robots + validate")]
    public static void AttachMenu() { R = new StringBuilder(); AttachAll(); Flush("FenrirSkin_attach.txt"); }

    [MenuItem("AI Jam/OurTeam/Skin/3. Hide basic look (white parts) + validate")]
    public static void HideBasicMenu() { R = new StringBuilder(); BasicLookAll(false); Flush("FenrirSkin_basiclook.txt"); }

    [MenuItem("AI Jam/OurTeam/Skin/4. Show basic look")]
    public static void ShowBasicMenu() { R = new StringBuilder(); BasicLookAll(true); Flush("FenrirSkin_basiclook.txt"); }

    [MenuItem("AI Jam/OurTeam/Skin/5. Remove Fenrir from robots")]
    public static void RemoveMenu() { R = new StringBuilder(); RemoveAll(); Flush("FenrirSkin_remove.txt"); }

    public static void BatchBuild() => BuildMenu();
    public static void BatchAttach() => AttachMenu();
    public static void BatchRemove() => RemoveMenu();
    public static void BatchHideBasic() => HideBasicMenu();
    public static void BatchShowBasic() => ShowBasicMenu();
    public static void BatchBuildAttach() { R = new StringBuilder(); Build(); AttachAll(); Flush("FenrirSkin_attach.txt"); }

    static void Flush(string file) {
        string dir = Path.Combine(Directory.GetCurrentDirectory(), "Logs");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, file), R.ToString());
        Debug.Log("[FenrirSkin]\n" + R);
    }

    // ================================================================== BUILD
    static void Build() {
        Log($"FenrirSkin build — {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
        int layer = LayerMask.NameToLayer(TournamentLayerName);
        if (layer < 0) throw new Exception("Layer TournamentView not found");
        if (AssetImporter.GetAtPath(FbxPath) == null) throw new Exception(FbxPath + " missing");

        // ---- textures
        var fireAlbedo = Tex("Fenrir_Fire_Albedo.png");
        var fireEmission = Tex("Fenrir_Fire_Emission.png");
        var greyAlbedo = Tex("Fenrir_Grey_BaseColor.png");
        var normal = Tex("Fenrir_Normal.png", normal: true);
        var flame = Tex("Fenrir_Flame.png", alpha: true, size: 128);            // soft dot: embers (and the arena's heart flames)
        var flameSheet = Tex("Fenrir_FlameSheet.png", alpha: true, size: 512);   // painted flame tongues, 2x2 frames (gen_flame_sheet.py)

        // ---- model import settings
        var mi = (ModelImporter)AssetImporter.GetAtPath(FbxPath);
        mi.globalScale = 1f;
        mi.useFileScale = true;
        mi.importCameras = false;
        mi.importLights = false;
        mi.importBlendShapes = false;
        mi.isReadable = false;
        mi.animationType = ModelImporterAnimationType.Generic;
        mi.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
        mi.optimizeGameObjects = false;
        mi.importAnimation = true;
        mi.animationCompression = ModelImporterAnimationCompression.Off;
        var takes = mi.defaultClipAnimations;
        if (takes == null || takes.Length == 0) throw new Exception("No animation take in " + FbxPath);
        Log($"  model: take '{takes[0].takeName}' frames {takes[0].firstFrame}..{takes[0].lastFrame}");
        if (takes[0].lastFrame < 176f) throw new Exception("Fenrir.fbx has no Idle/Bite clips (frames 90-176) — re-export it from fenrir.blend (scripts/fenrir_anim2.py)");
        ModelImporterClipAnimation Take(string name, float first, float last, bool loop) {
            var t = mi.defaultClipAnimations[0];
            t.name = name; t.firstFrame = first; t.lastFrame = last; t.loopTime = loop; t.loopPose = false;
            return t;
        }
        mi.clipAnimations = new[] {
            Take("Run", 0f, 16f, true),       // gallop loop (16 == 0)
            Take("Stand", 20f, 21f, true),    // rest pose (prefab pose, sizing)
            Take("Howl", 36f, 84f, false),    // growl (head shake) -> head thrown up, howl with tremble
            Take("Idle", 90f, 150f, true),    // breathing loop in a low stance (150 == 90)
            Take("Bite", 160f, 176f, false),  // rear back -> lunge -> snap
        };
        mi.SaveAndReimport();

        var fbxClips = AssetDatabase.LoadAllAssetsAtPath(FbxPath).OfType<AnimationClip>().Where(c => !c.name.StartsWith("__preview__")).ToList();
        AnimationClip Clip(string name) => fbxClips.FirstOrDefault(c => c.name == name) ?? throw new Exception($"clip '{name}' not imported");
        var clip = Clip("Run");
        var stand = Clip("Stand");
        var howl = Clip("Howl");
        var idle = Clip("Idle");
        var bite = Clip("Bite");
        Log($"  clips: Run {clip.length:F3}s loop {clip.isLooping}, Idle {idle.length:F3}s loop {idle.isLooping}, Howl {howl.length:F3}s, Bite {bite.length:F3}s");
        if (HowlExit > howl.length ||HowlIgnite + IntroFlash > IgniteLength) throw new Exception("howl / ignition timing does not fit the clips");

        // ---- materials
        var fur = Lit("Fenrir_Fur_Unleashed", m => {
            m.SetTexture("_BaseMap", fireAlbedo); m.SetColor("_BaseColor", Color.white);   // the texture itself is painted charcoal (fenrir_grade.py)
            Normal(m, normal);
            m.SetFloat("_Metallic", 0f); m.SetFloat("_Smoothness", 0.32f);
            Emission(m, new Color(1f, 0.92f, 0.82f) * FurEmission, fireEmission);
        });
        var ignite = Lit("Fenrir_Fur_Ignite", m => {     // over-bright copy shown for a blink when the wolf ignites
            m.SetTexture("_BaseMap", fireAlbedo); m.SetColor("_BaseColor", new Color(1f, 0.75f, 0.45f));
            Normal(m, normal);
            m.SetFloat("_Metallic", 0f); m.SetFloat("_Smoothness", 0.25f);
            Emission(m, new Color(1f, 0.8f, 0.55f) * (FurEmission * 4f), fireEmission);
        });
        var bound = Lit("Fenrir_Fur_Bound", m => {     // grey "bound" look, kept for an intro / alternative
            m.SetTexture("_BaseMap", greyAlbedo); m.SetColor("_BaseColor", Color.white);
            Normal(m, normal);
            m.SetFloat("_Metallic", 0f); m.SetFloat("_Smoothness", 0.12f);   // painted texture: keep it matte
        });
        var eyeCold = Lit("Fenrir_EyeCold", m => {      // white glowing eyes of the bound wolf
            m.SetColor("_BaseColor", new Color(0.9f, 0.95f, 1f));
            m.SetFloat("_Metallic", 0f); m.SetFloat("_Smoothness", 0.3f);
            Emission(m, new Color(1.5f, 1.7f, 1.9f), null);
        });
        var iron = Lit("Fenrir_Iron", m => {
            m.SetColor("_BaseColor", new Color(0.045f, 0.05f, 0.06f).gamma);
            m.SetFloat("_Metallic", 0.85f); m.SetFloat("_Smoothness", 0.5f);
        });
        var hot = Lit("Fenrir_HotIron", m => {
            m.SetColor("_BaseColor", new Color(0.35f, 0.05f, 0.01f).gamma);
            m.SetFloat("_Metallic", 0.3f); m.SetFloat("_Smoothness", 0.4f);
            Emission(m, new Color(1.5f, 0.38f, 0.05f), null);
        });
        var eye = Lit("Fenrir_EyeFire", m => {
            m.SetColor("_BaseColor", new Color(1f, 0.55f, 0.08f).gamma);
            m.SetFloat("_Metallic", 0f); m.SetFloat("_Smoothness", 0.3f);
            Emission(m, new Color(2.4f, 1.0f, 0.15f), null);
        });
        var tooth = Lit("Fenrir_Tooth", m => {         // modelled teeth (both phases); a little emission keeps them readable
            m.SetColor("_BaseColor", new Color(0.93f, 0.89f, 0.78f));
            m.SetFloat("_Metallic", 0f); m.SetFloat("_Smoothness", 0.45f);
            Emission(m, new Color(0.16f, 0.15f, 0.12f), null);
        });
        var flameMat = ParticleMat("Fenrir_Flame", flame);
        var tongueMat = ParticleMat("Fenrir_FlameTongue", flameSheet);

        // ---- prefab
        var fbx = AssetDatabase.LoadAssetAtPath<GameObject>(FbxPath);
        var root = new GameObject(SkinName);
        try {
            var model = (GameObject)PrefabUtility.InstantiatePrefab(fbx);
            model.name = "Model";
            model.transform.SetParent(root.transform, false);
            stand.SampleAnimation(model, 0f);        // the prefab's own pose = standing (the Animator's default pose during the intro)

            // face +Z (robot forward), feet on y = 0, centred in x/z
            var head = Find(model.transform, "head");
            var pelvis = Find(model.transform, "pelvis");
            if (head == null || pelvis == null) throw new Exception("bones 'head'/'pelvis' not found in the model");
            var fwd = head.position - pelvis.position; fwd.y = 0f;
            model.transform.rotation = Quaternion.FromToRotation(fwd.normalized, Vector3.forward) * model.transform.rotation;
            var b0 = MeshBounds(model);
            model.transform.position -= new Vector3(b0.center.x, b0.min.y, b0.center.z);
            var b = MeshBounds(model);
            Log($"  wolf bounds: centre {b.center:F3} size {b.size:F3}; head {head.position:F3} pelvis {pelvis.position:F3}");

            foreach (var smr in model.GetComponentsInChildren<Renderer>(true)) {
                var mats = smr.sharedMaterials;
                for (int i = 0; i < mats.Length; i++) {
                    string n = mats[i] != null ? mats[i].name : "";
                    mats[i] = n.Contains("Tooth") ? tooth : n.Contains("HotIron") ? hot : n.Contains("Eye") ? eye : n.Contains("Iron") ? iron : fur;
                }
                smr.sharedMaterials = mats;
                smr.shadowCastingMode = ShadowCastingMode.On;
                smr.receiveShadows = true;
                smr.lightProbeUsage = LightProbeUsage.Off;
                smr.reflectionProbeUsage = ReflectionProbeUsage.BlendProbes;
                if (smr is SkinnedMeshRenderer s) {
                    s.updateWhenOffscreen = false;
                    var lb = s.localBounds; lb.Expand(lb.size * 0.35f); s.localBounds = lb;   // run poses reach outside the bind pose
                    s.quality = SkinQuality.Bone4;
                }
                Log($"  renderer {smr.name}: {string.Join(", ", mats.Select(m => m.name))}");
            }

            // ---- "Bound" (grey) and ignition-flash copies of the body, switched by the intro
            var fireSmr = model.GetComponentsInChildren<SkinnedMeshRenderer>(true).First(x => !x.name.Contains("Gear"));
            Renderer Copy(Renderer src, string name, Material mat) {
                var go = Object.Instantiate(src.gameObject, src.transform.parent);
                go.name = name;
                var c = go.GetComponent<Renderer>();
                c.sharedMaterials = Enumerable.Repeat(mat, src.sharedMaterials.Length).ToArray();
                go.SetActive(false);
                return c;
            }
            var gear = model.GetComponentsInChildren<Renderer>(true).FirstOrDefault(x => x.name.Contains("Gear"));
            var greySmr = Copy(fireSmr, "Fenrir_Bound", bound);
            var flashSmr = Copy(fireSmr, "Fenrir_Ignite", ignite);
            var coldGear = gear != null ? Copy(gear, "Fenrir_Gear_Cold", iron) : null;   // chains are cold iron while bound
            if (coldGear != null) {                                                       // ... and the eyes glow white, not fire
                var srcMats = gear.sharedMaterials;
                var coldMats = coldGear.sharedMaterials;
                for (int i = 0; i < srcMats.Length; i++) coldMats[i] = srcMats[i] == eye ? eyeCold : srcMats[i] == tooth ? tooth : coldMats[i];
                coldGear.sharedMaterials = coldMats;
            }

            // ---- fire (offsets are in wolf metres: x right, y up, z forward)
            var chest = Find(model.transform, "chest");
            var tail = Find(model.transform, "tail3");
            var fx = new List<Transform>();
            var eyesHot = new List<Transform>(); var eyesCold = new List<Transform>();
            // the generated head is turned and its eye sockets are not symmetric: the eye flames are placed from the real
            // eyes (the two islands of the gear's eye submesh) and the jaw flames from the real mouth corners (just behind
            // the rear-most modelled teeth of each side), not from mirrored constants
            Vector3 eyeOffL = new Vector3(0.030f, 0.008f, 0.094f), eyeDirL = new Vector3(0.5f, 1f, -0.8f);
            Vector3 eyeOffR = new Vector3(-0.030f, 0.008f, 0.094f), eyeDirR = new Vector3(-0.5f, 1f, -0.8f);
            Vector3 jawOffL = new Vector3(0.050f, -0.055f, 0.060f), jawDirL = new Vector3(0.3f, 0.55f, -1f);
            Vector3 jawOffR = new Vector3(-0.050f, -0.055f, 0.060f), jawDirR = new Vector3(-0.3f, 0.55f, -1f);
            if (EyeCentres(gear as SkinnedMeshRenderer, eye, head, model.transform.right, out var eL, out var nL, out var eR, out var nR)) {
                // the generated eye sockets are not symmetric (one eye sits 1.4 cm further forward), the sculpted head is:
                // measure in the model's own frame, centred on the teeth, at the height / depth of the eyes
                var headFwd = model.transform.forward; headFwd.y = 0f; headFwd.Normalize();
                var side = Vector3.Cross(Vector3.up, headFwd);                                            // level, towards the "L" eye
                if (Vector3.Dot(side, eL - eR) < 0f) side = -side;
                var mid = (eL + eR) * 0.5f;
                var teeth = HeadPoints(gear as SkinnedMeshRenderer, tooth, head);
                {
                    float cx = teeth != null ? (teeth.Min(q => Vector3.Dot(q - mid, side)) + teeth.Max(q => Vector3.Dot(q - mid, side))) * 0.5f
                                             : Vector3.Dot(head.position - mid, side);
                    mid += side * cx;
                }
                Vector3 Rel(Vector3 p) => new Vector3(Vector3.Dot(p - mid, side), p.y - mid.y, Vector3.Dot(p - mid, headFwd));
                Vector3 Abs(Vector3 r) => mid + side * r.x + Vector3.up * r.y + headFwd * r.z;
                // the "R" island of the generated eye shell sits ~1.5 cm towards the nose and 1.4 cm in front of the sculpted
                // socket (seen from straight ahead that eye was out of place); the sculpt itself is symmetric about the
                // teeth, so the R eye is the mirror image of the L eye (EyeDecalMesh then puts it on the skin)
                Vector3 eR0 = eR, nR0 = nR;
                if (MirrorEyeR) {
                    var m = Rel(eL);
                    Log($"  eye R: island {Rel(eR):F3} -> mirror of L {new Vector3(-m.x, m.y, m.z):F3} (side, up, fwd from the eye midpoint)");
                    eR = Abs(new Vector3(-m.x, m.y, m.z));
                    nR = (nL - 2f * Vector3.Dot(nL, side) * side).normalized;
                }
                // the head is a thick sculpt: a flame rooted at the teeth / eyeball is buried in it. Root the flames on the
                // SURFACE of the head (its skinned vertices) and aim them so that they lick back and up along it.
                var skin = new List<Vector3>();
                foreach (var smr in model.GetComponentsInChildren<SkinnedMeshRenderer>(true)) skin.AddRange(BonePoints(smr, head).Select(Rel));
                float Surface(float sgn, float up, float fwd, float fallback) {
                    float best = -1f;
                    foreach (var q in skin)
                        if (Mathf.Abs(q.y - up) < 0.006f && Mathf.Abs(q.z - fwd) < 0.006f) best = Mathf.Max(best, sgn * q.x);
                    return best > 0f ? best : fallback;
                }
                // root at (up, fwd) on the surface, pointing towards (up + du, fwd + df) while staying clear of the surface
                void Lick(float sgn, float up, float fwd, float du, float df, float gap, float maxLean, float fallback, out Vector3 off, out Vector3 dir, out string info) {
                    float s0 = Surface(sgn, up, fwd, fallback), lean = 0.12f;
                    for (int k = 1; k <= 4; k++) {
                        float t = k / 4f, sk = Surface(sgn, up + du * t, fwd + df * t, s0);
                        lean = Mathf.Max(lean, (sk - s0) / (t * Mathf.Sqrt(du * du + df * df)));
                    }
                    lean = Mathf.Min(lean, maxLean);
                    var root = new Vector3(sgn * (s0 + gap), up, fwd);
                    off = Abs(root) - head.position;
                    dir = (side * (sgn * lean) + (Vector3.up * du + headFwd * df).normalized).normalized;
                    info = $"{root:F3} lean {lean:F2}";
                }
                float cornerUp = -0.055f, cornerFwd = -0.020f;                       // fallback: below and behind the eyes
                if (teeth != null) {
                    var tp = teeth.Select(Rel).ToArray();
                    cornerUp = tp.Max(q => q.y) + JawLift; cornerFwd = tp.Min(q => q.z) - JawBack;
                    Log($"  teeth: {tp.Length} points, side {tp.Min(q => q.x):F3}..{tp.Max(q => q.x):F3}, up {tp.Min(q => q.y):F3}..{tp.Max(q => q.y):F3}, fwd {tp.Min(q => q.z):F3}..{tp.Max(q => q.z):F3} (from the eye midpoint)");
                } else Log("  WARNING: tooth submesh not found, jaw flames are placed from the eyes");
                // jaws: from the corner of the mouth up and back along the cheek (gap outside the surface, largest lean away from it)
                Lick(+1f, cornerUp, cornerFwd, 0.052f, -0.034f, 0.007f, 0.85f, 0.052f, out jawOffL, out jawDirL, out var iJL);
                Lick(-1f, cornerUp, cornerFwd, 0.052f, -0.034f, 0.007f, 0.85f, 0.052f, out jawOffR, out jawDirR, out var iJR);
                // eyes: a wisp from the outer corner of each eye, back and up along the temple
                var rL = Rel(eL); var rR = Rel(eR);
                Lick(+1f, rL.y, rL.z, 0.045f, -0.045f, 0.004f, 0.70f, 0.058f, out eyeOffL, out eyeDirL, out var iEL);
                Lick(-1f, rR.y, rR.z, 0.045f, -0.045f, 0.004f, 0.70f, 0.058f, out eyeOffR, out eyeDirR, out var iER);
                Log($"  eyes: L {eL:F3} n {nL:F2}, R {eR:F3} n {nR:F2}; head {head.position:F3} fwd {headFwd:F2}; head skin {skin.Count} points, side {skin.Min(q => q.x):F3}..{skin.Max(q => q.x):F3}, up {skin.Min(q => q.y):F3}..{skin.Max(q => q.y):F3}, fwd {skin.Min(q => q.z):F3}..{skin.Max(q => q.z):F3}");
                Log($"  flame roots (side, up, fwd from the eye midpoint): jaw L {iJL}, R {iJR}; eye L {iEL}, R {iER}; eyes L {rL:F3} R {rR:F3}");

                // painted eyes: the old eyes (an emissive shell cut out of the head's triangles) were ragged one-colour
                // blobs. Each eye is now a decal that follows the sculpted surface, with a painted almond (iris glow,
                // slit pupil, dark lid line, soft halo) in its alpha texture; the shell submesh is hidden.
                var matEyeHot = EyeDecalMat("Fenrir_EyeDecal_Fire", EyeTexture("Fenrir_Eye_Fire.png", false), 1.20f);
                var matEyeCold = EyeDecalMat("Fenrir_EyeDecal_Cold", EyeTexture("Fenrir_Eye_Cold.png", true), 1.00f);
                foreach (var (tag, c, n, sgn) in new[] { ("L", eL, nL, 1f), ("R", eR, nR, -1f) }) {
                    var mesh = EyeDecalMesh("Fenrir_EyeDecal_" + tag, fireSmr, head, c, n, side * sgn, out var info);
                    Log($"  eye decal {tag}: {info}");
                    if (mesh == null) continue;
                    eyesHot.Add(EyeDecal("Eye_" + tag + "_Fire", head, fireSmr, mesh, matEyeHot, true));
                    eyesCold.Add(EyeDecal("Eye_" + tag + "_Cold", head, fireSmr, mesh, matEyeCold, false));
                }
                if (MirrorEyeR && eyesCold.Count == 2) {
                    // the grey albedo has the R eyeball painted where the old island was: beside the eye it read as a second,
                    // blind eye. Cover it with a soft patch of the fur around it (lit like the fur, drawn before the eyes).
                    var furCol = FurColour(fireSmr, head, "Fenrir_Grey_BaseColor.png", eR0, PatchHalf * 0.95f, PatchHalf * 1.6f, out int furN);
                    var pm = EyeDecalMesh("Fenrir_EyePatch_R", fireSmr, head, eR0, nR0, -side, out var pinfo, PatchHalf, PatchHalf, 0.0005f);
                    Log($"  eye patch R: fur colour {furCol} from {furN} vertices; {pinfo}");
                    if (pm != null) EyeDecal("Patch", head, fireSmr, pm, EyePatchMat("Fenrir_EyePatch", EyePatchTexture("Fenrir_EyePatch.png", furCol)), true, eyesCold[1]);
                }
                if (eyesHot.Count == 2) {
                    var hidden = EyeDecalMat("Fenrir_EyeHidden", null, 0f);
                    foreach (var rnd in new[] { gear, coldGear }) {
                        if (rnd == null) continue;
                        var ms = rnd.sharedMaterials;
                        for (int i = 0; i < ms.Length; i++) if (ms[i] == eye || ms[i] == eyeCold) ms[i] = hidden;
                        rnd.sharedMaterials = ms;
                    }
                } else Log("  WARNING: eye decals not built, the old eye shells stay visible");
            } else Log("  WARNING: eye submesh not found, eye / jaw flames use default offsets");
            // tongues live in the emitter's space: the wolf wears its fire at any speed (world-space flames were left behind
            // as a row of dots while running); only the small embers stay behind in the world
            var tongueMesh = FlameMesh();
            Transform T(string name, Transform bone, Vector3 off, Vector3 dir, float rate, float width, float length, float life, float speed, float radius, float rise, float angle) =>
                Flame(name, bone, off, dir, tongueMat, tongueMesh, rate, width, length, life, speed, radius, rise, angle);
            fx.Add(T("FX_Jaw_L", head, jawOffL, jawDirL, rate: 14f, width: 0.046f, length: 0.092f, life: 0.36f, speed: 0.20f, radius: 0.004f, rise: 0.10f, angle: 8f));
            fx.Add(T("FX_Jaw_R", head, jawOffR, jawDirR, rate: 14f, width: 0.046f, length: 0.092f, life: 0.36f, speed: 0.20f, radius: 0.004f, rise: 0.10f, angle: 8f));
            fx.Add(T("FX_Eye_L", head, eyeOffL, eyeDirL, rate: 8f, width: 0.022f, length: 0.055f, life: 0.30f, speed: 0.10f, radius: 0.002f, rise: 0.06f, angle: 6f));
            fx.Add(T("FX_Eye_R", head, eyeOffR, eyeDirR, rate: 8f, width: 0.022f, length: 0.055f, life: 0.30f, speed: 0.10f, radius: 0.002f, rise: 0.06f, angle: 6f));
            if (chest != null) fx.Add(T("FX_Mane", chest, new Vector3(0f, 0.105f, 0.03f), new Vector3(0f, 1f, -0.9f), rate: 16f, width: 0.070f, length: 0.165f, life: 0.50f, speed: 0.16f, radius: 0.050f, rise: 0.10f, angle: 12f));
            if (pelvis != null) fx.Add(T("FX_Back", pelvis, new Vector3(0f, 0.095f, 0.02f), new Vector3(0f, 1f, -1f), rate: 9f, width: 0.055f, length: 0.130f, life: 0.45f, speed: 0.14f, radius: 0.040f, rise: 0.09f, angle: 12f));
            if (tail != null) fx.Add(T("FX_Tail", tail, new Vector3(0f, 0.085f, -0.04f), new Vector3(0f, 1f, -0.8f), rate: 13f, width: 0.062f, length: 0.150f, life: 0.45f, speed: 0.16f, radius: 0.028f, rise: 0.10f, angle: 12f));
            if (chest != null) fx.Add(Fire("FX_Embers", chest, new Vector3(0f, 0.12f, -0.05f), new Vector3(0f, 1f, -0.3f), flameMat, rate: 5f, size: 0.016f, life: 0.80f, speed: 0.30f, radius: 0.09f, rise: 0.35f));
            if (tail != null) fx.Add(Fire("FX_Embers_Tail", tail, new Vector3(0f, 0.09f, -0.04f), new Vector3(0f, 1f, -0.3f), flameMat, rate: 3f, size: 0.014f, life: 0.70f, speed: 0.25f, radius: 0.03f, rise: 0.35f));
            var burst = Burst("FX_Ignite", chest != null ? chest : pelvis, tongueMat, tongueMesh);

            // ---- animator
            Transform hotT = gear != null ? gear.transform : null, coldT = coldGear != null ? coldGear.transform : null;
            var fxClips = FxClips(model.transform, fireSmr.transform, greySmr.transform, flashSmr.transform, fx, burst.transform, hotT, coldT, eyesHot, eyesCold);
            var mask = UpperMask(model.transform);
            var ctrl = AssetDatabase.LoadAssetAtPath<AnimatorController>(CtrlPath);
            if (ctrl == null) ctrl = AnimatorController.CreateAnimatorControllerAtPath(CtrlPath);
            while (ctrl.layers.Length > 1) ctrl.RemoveLayer(ctrl.layers.Length - 1);
            foreach (var prm in ctrl.parameters.ToArray()) ctrl.RemoveParameter(prm);
            ctrl.AddParameter("Unleashed", AnimatorControllerParameterType.Bool);
            ctrl.AddParameter("Howl", AnimatorControllerParameterType.Trigger);
            ctrl.AddParameter("Moving", AnimatorControllerParameterType.Bool);
            ctrl.AddParameter("Bite", AnimatorControllerParameterType.Trigger);
            ctrl.AddParameter(new AnimatorControllerParameter { name = "RunRate", type = AnimatorControllerParameterType.Float, defaultFloat = 1f });

            AnimatorStateTransition Go(AnimatorState from, AnimatorState to, float blend, float exitAt = -1f) {
                var t = from.AddTransition(to);
                t.hasExitTime = exitAt >= 0f; t.exitTime = Mathf.Max(exitAt, 0f);
                t.hasFixedDuration = true; t.duration = blend; t.offset = 0f; t.canTransitionToSelf = false;
                return t;
            }

            // Base: legs and body follow the robot's motion
            var sm = ctrl.layers[0].stateMachine;
            foreach (var cs in sm.states.ToArray()) sm.RemoveState(cs.state);
            var idleState = sm.AddState("Idle");
            idleState.motion = idle; idleState.writeDefaultValues = true;
            var run = sm.AddState("Run");
            run.motion = clip; run.speed = RunSpeed; run.speedParameterActive = true; run.speedParameter = "RunRate"; run.writeDefaultValues = true;
            sm.defaultState = idleState;
            Go(idleState, run, MoveBlend).AddCondition(AnimatorConditionMode.If, 0f, "Moving");
            Go(run, idleState, MoveBlend).AddCondition(AnimatorConditionMode.IfNot, 0f, "Moving");

            ctrl.AddLayer("Upper");                      // spine / chest / neck / head only, on top of idle or run
            ctrl.AddLayer("FX");                         // looks: GameObject toggles only
            var layers = ctrl.layers;
            layers[1].defaultWeight = 1f; layers[1].blendingMode = AnimatorLayerBlendingMode.Override; layers[1].avatarMask = mask;
            layers[2].defaultWeight = 1f; layers[2].blendingMode = AnimatorLayerBlendingMode.Override;
            ctrl.layers = layers;

            var up = ctrl.layers[1].stateMachine;
            var none = up.AddState("None");              // no motion: the base layer shows through
            none.writeDefaultValues = true;
            var howlState = up.AddState("Howl");
            howlState.motion = howl; howlState.writeDefaultValues = true;
            var biteState = up.AddState("Bite");
            biteState.motion = bite; biteState.writeDefaultValues = true;
            up.defaultState = none;
            Go(none, howlState, HowlBlendIn).AddCondition(AnimatorConditionMode.If, 0f, "Howl");
            Go(biteState, howlState, HowlBlendIn).AddCondition(AnimatorConditionMode.If, 0f, "Howl");
            Go(howlState, none, HowlBlendOut, HowlExit / howl.length);
            Go(none, biteState, BiteBlend).AddCondition(AnimatorConditionMode.If, 0f, "Bite");
            Go(biteState, none, 0.12f, (bite.length - 0.12f) / bite.length);

            var fxSm = ctrl.layers[2].stateMachine;
            var boundState = fxSm.AddState("Bound");
            boundState.motion = fxClips.bound; boundState.writeDefaultValues = true;
            var igniteState = fxSm.AddState("Ignite");
            igniteState.motion = fxClips.ignite; igniteState.writeDefaultValues = true;
            var fireState = fxSm.AddState("Unleashed");
            fireState.motion = fxClips.unleashed; fireState.writeDefaultValues = true;
            fxSm.defaultState = boundState;
            Go(boundState, igniteState, 0f).AddCondition(AnimatorConditionMode.If, 0f, "Unleashed");
            Go(igniteState, boundState, 0f).AddCondition(AnimatorConditionMode.IfNot, 0f, "Unleashed");
            Go(igniteState, fireState, 0f, 1f);
            Go(fireState, boundState, 0f).AddCondition(AnimatorConditionMode.IfNot, 0f, "Unleashed");
            EditorUtility.SetDirty(ctrl);

            var anim = model.GetComponent<Animator>();
            if (anim == null) anim = model.AddComponent<Animator>();
            anim.runtimeAnimatorController = ctrl;
            anim.applyRootMotion = false;
            anim.updateMode = AnimatorUpdateMode.Normal;
            anim.cullingMode = AnimatorCullingMode.AlwaysAnimate;   // the look toggles must not wait for a camera (21 bones — free)

            var driver = root.AddComponent<FenrirSkinDriver>();     // visual only: sets the Animator parameters
            var so = new SerializedObject(driver);
            so.FindProperty("animator").objectReferenceValue = anim;
            so.ApplyModifiedPropertiesWithoutUndo();

            foreach (var t in root.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = layer;
            int cols = root.GetComponentsInChildren<Collider>(true).Length;
            int mbs = root.GetComponentsInChildren<MonoBehaviour>(true).Count(m => !(m is FenrirSkinDriver));
            int rbs = root.GetComponentsInChildren<Rigidbody>(true).Length + root.GetComponentsInChildren<Joint>(true).Length;
            if (cols != 0 || mbs != 0 || rbs != 0) throw new Exception($"skin must have no colliders / physics / scripts other than {DriverName} (found {cols} / {rbs} / {mbs})");

            PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
            Log($"  saved {PrefabPath}: {root.GetComponentsInChildren<Transform>(true).Length} objects, {root.GetComponentsInChildren<ParticleSystem>(true).Length} particle systems");
        } finally {
            Object.DestroyImmediate(root);
        }
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
    }

    // ------------------------------------------------------------------ build helpers
    static Texture2D Tex(string file, bool normal = false, bool alpha = false, int size = 2048) {
        string path = Dir + "/" + file;
        var ti = AssetImporter.GetAtPath(path) as TextureImporter;
        if (ti == null) throw new Exception(path + " missing");
        ti.textureType = normal ? TextureImporterType.NormalMap : TextureImporterType.Default;
        ti.sRGBTexture = !normal;
        ti.alphaIsTransparency = alpha;
        ti.alphaSource = alpha ? TextureImporterAlphaSource.FromInput : TextureImporterAlphaSource.None;
        ti.mipmapEnabled = true;
        ti.maxTextureSize = size;
        ti.wrapMode = alpha ? TextureWrapMode.Clamp : TextureWrapMode.Repeat;
        ti.SaveAndReimport();
        return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
    }

    static Material Asset(string name, string shader) {
        string path = Dir + "/" + name + ".mat";
        var sh = Shader.Find(shader);
        if (sh == null) throw new Exception("shader not found: " + shader);
        var m = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (m == null) { m = new Material(sh); AssetDatabase.CreateAsset(m, path); }
        else m.shader = sh;
        return m;
    }

    static Material Lit(string name, Action<Material> setup) {
        var m = Asset(name, "Universal Render Pipeline/Lit");
        setup(m);
        EditorUtility.SetDirty(m);
        return m;
    }

    static void Normal(Material m, Texture2D n) {
        m.SetTexture("_BumpMap", n); m.SetFloat("_BumpScale", 1f); m.EnableKeyword("_NORMALMAP");
    }

    static void Emission(Material m, Color c, Texture2D map) {
        if (map != null) m.SetTexture("_EmissionMap", map);
        m.SetColor("_EmissionColor", c);
        m.EnableKeyword("_EMISSION");
        m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.BakedEmissive;   // otherwise the Lit GUI switches the keyword off
    }

    static Material ParticleMat(string name, Texture2D tex) {
        var m = Asset(name, "Universal Render Pipeline/Particles/Unlit");
        m.SetTexture("_BaseMap", tex);
        m.SetColor("_BaseColor", Color.white);
        // alpha blended (additive fire vanishes on the bright tournament floor)
        m.SetFloat("_Surface", 1f); m.SetFloat("_Blend", 0f);
        m.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha); m.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
        if (m.HasProperty("_SrcBlendAlpha")) m.SetFloat("_SrcBlendAlpha", (float)BlendMode.One);
        if (m.HasProperty("_DstBlendAlpha")) m.SetFloat("_DstBlendAlpha", (float)BlendMode.OneMinusSrcAlpha);
        m.SetFloat("_ZWrite", 0f);
        m.SetOverrideTag("RenderType", "Transparent");
        m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        m.DisableKeyword("_ALPHATEST_ON");
        m.renderQueue = (int)RenderQueue.Transparent;
        EditorUtility.SetDirty(m);
        return m;
    }

    static Transform Find(Transform root, string name) =>
        root.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == name);

    /// <summary>World AABB of the skinned meshes in their current (bind) pose.</summary>
    static Bounds MeshBounds(GameObject go) {
        bool any = false; var b = new Bounds();
        foreach (var smr in go.GetComponentsInChildren<SkinnedMeshRenderer>(true)) {
            if (smr.name.Contains("Gear") || !smr.gameObject.activeSelf) continue;
            var baked = new Mesh();
            smr.BakeMesh(baked, true);
            var l2w = smr.transform.localToWorldMatrix;
            foreach (var v in baked.vertices) {
                var p = l2w.MultiplyPoint3x4(v);
                if (!any) { b = new Bounds(p, Vector3.zero); any = true; } else b.Encapsulate(p);
            }
            Object.DestroyImmediate(baked);
        }
        if (!any) throw new Exception("no skinned mesh in the model");
        return b;
    }

    /// World-space centres and outward normals of the two eyes: the islands of the gear submesh that uses eyeMat
    /// (rigid on the head bone). "L" is the eye on the +side axis.
    static bool EyeCentres(SkinnedMeshRenderer gear, Material eyeMat, Transform head, Vector3 side,
                           out Vector3 cL, out Vector3 nL, out Vector3 cR, out Vector3 nR) {
        cL = cR = nL = nR = Vector3.zero;
        if (gear == null || gear.sharedMesh == null) return false;
        var mesh = gear.sharedMesh;
        int sub = Array.IndexOf(gear.sharedMaterials, eyeMat);
        int bone = Array.IndexOf(gear.bones, head);
        if (sub < 0 || sub >= mesh.subMeshCount || bone < 0) return false;
        var toWorld = head.localToWorldMatrix * mesh.bindposes[bone];
        var verts = mesh.vertices; var norms = mesh.normals;
        var ids = mesh.GetTriangles(sub).Distinct().ToArray();
        if (ids.Length < 6 || norms.Length != verts.Length) return false;
        var pts = ids.Select(i => toWorld.MultiplyPoint3x4(verts[i])).ToArray();
        var nrm = ids.Select(i => toWorld.MultiplyVector(norms[i]).normalized).ToArray();
        var mean = pts.Aggregate(Vector3.zero, (a, b) => a + b) / pts.Length;
        int kL = 0, kR = 0;
        for (int i = 0; i < pts.Length; i++) {
            if (Vector3.Dot(pts[i] - mean, side) > 0f) { cL += pts[i]; nL += nrm[i]; kL++; }
            else { cR += pts[i]; nR += nrm[i]; kR++; }
        }
        if (kL < 3 || kR < 3) return false;
        cL /= kL; cR /= kR; nL.Normalize(); nR.Normalize();
        return true;
    }

    // ------------------------------------------------------------------ painted eyes
    /// <summary>Painted eye (sRGB, alpha): an almond with a glowing iris, a slit pupil, a dark lid line (heavier on top)
    /// and a soft halo. u = 1 is the outer corner, v = 1 the upper lid.</summary>
    static Texture2D EyeTexture(string file, bool cold) {
        int W = EyeTexW, H = EyeTexH;
        // a real eye, not a lamp: a narrow almond filled by the iris (dark limbal ring, bright ring round the pupil),
        // a pupil (round while bound, a slit once unleashed), a catchlight, a heavy upper lid and the socket's shadow
        Color inner = cold ? new Color(0.80f, 0.95f, 1.00f) : new Color(1.00f, 0.93f, 0.50f);
        Color mid = cold ? new Color(0.27f, 0.62f, 0.96f) : new Color(1.00f, 0.60f, 0.05f);
        Color limb = cold ? new Color(0.04f, 0.16f, 0.42f) : new Color(0.70f, 0.14f, 0.0f);
        Color corner = cold ? new Color(0.07f, 0.11f, 0.19f) : new Color(0.24f, 0.04f, 0.0f);
        Color line = cold ? new Color(0.015f, 0.025f, 0.06f) : new Color(0.10f, 0.012f, 0.0f);
        Color pupil = cold ? new Color(0.0f, 0.01f, 0.04f) : new Color(0.10f, 0.01f, 0.0f);
        Color haloCol = cold ? line : new Color(1.00f, 0.33f, 0.02f);
        float haloA = cold ? 0.55f : 0.34f;
        const float AX = 0.84f, UP = 0.50f, LO = 0.40f;          // almond: half width / upper / lower height (of the half extents)
        float F(float px, float py) {
            float x = (px / (W - 1f) * 2f - 1f) / AX, y = py / (H - 1f) * 2f - 1f;
            return (y >= 0f ? y / UP : -y / LO) + x * x;
        }
        float S(float a, float b, float v) => Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(a, b, v));
        float irisR = 0.55f * H * 0.5f;                          // pixels: wider than the lids are open, they cut it top and bottom
        var px = new Color[W * H];
        for (int j = 0; j < H; j++) for (int i = 0; i < W; i++) {
            float f = F(i, j), gx = F(i + 0.5f, j) - F(i - 0.5f, j), gy = F(i, j + 0.5f) - F(i, j - 0.5f);
            float d = (f - 1f) / Mathf.Max(1e-4f, Mathf.Sqrt(gx * gx + gy * gy));          // ~pixels outside the almond (< 0 inside)
            float y = j / (H - 1f) * 2f - 1f;
            float qx = (i - (W - 1f) * 0.5f), qy = (j - (H - 1f) * 0.5f) - 0.03f * H;       // pixels from the iris centre (square pixels)
            float r = Mathf.Sqrt(qx * qx + qy * qy) / irisR;
            Color col = r < 0.42f ? Color.Lerp(inner, mid, S(0.22f, 0.42f, r) * 0.55f)
                      : r < 0.80f ? Color.Lerp(Color.Lerp(inner, mid, 0.55f), mid, (r - 0.42f) / 0.38f)
                      : Color.Lerp(mid, limb, S(0.80f, 0.98f, r));
            col = Color.Lerp(col, corner, S(0.98f, 1.06f, r));                               // the dark corners of the eye
            if (cold) {
                col = Color.Lerp(pupil, col, S(-1.3f, 1.3f, Mathf.Sqrt(qx * qx + qy * qy) - 0.36f * irisR));
            } else {
                // slit pupil, upright on the head: the decal is slanted by EyeSlant, so the slit leans back by the same angle
                float sa = Mathf.Sin(EyeSlant * Mathf.Deg2Rad), ca = Mathf.Cos(EyeSlant * Mathf.Deg2Rad);
                float along = qx * sa + qy * ca, across = qx * ca - qy * sa;
                float pLen = 0.86f * irisR, pHalf = 0.20f * irisR;
                if (Mathf.Abs(along) < pLen) {
                    float pd = Mathf.Abs(across) - pHalf * Mathf.Sqrt(1f - (along / pLen) * (along / pLen));   // pixels outside the slit
                    col = Color.Lerp(pupil, col, S(-1.2f, 1.2f, pd));
                }
            }
            // the lids shade the eyeball (the upper one more), so it sits in the socket
            float shade = Mathf.Lerp(y > 0f ? 0.38f : 0.62f, 1f, S(0f, y > 0f ? 22f : 12f, -d));
            col = new Color(col.r * shade, col.g * shade, col.b * shade);
            {   // catchlight, up and a little to the outer side
                float hx = qx - 0.26f * irisR, hy = qy - 0.30f * irisR;
                float h = S(0.17f * irisR, 0.07f * irisR, Mathf.Sqrt(hx * hx + hy * hy));
                col = Color.Lerp(col, Color.white, h * 0.92f);
            }
            float lw = y > 0f ? 12f : 6f;                                                    // lid line, pixels
            col = Color.Lerp(col, line, S(-lw - 2f, -lw + 2f, d));
            float inside = S(1.2f, -1.2f, d);
            float halo = d > 0f ? haloA * Mathf.Pow(Mathf.Clamp01(1f - d / 26f), 2f) : 0f;
            // keep the halo clear of the texture border (clamped sampling would smear it over the fur)
            float border = Mathf.Min(Mathf.Min(i, W - 1 - i), Mathf.Min(j, H - 1 - j));
            halo *= S(1f, 7f, border);
            var c = Color.Lerp(haloCol, col, inside);
            c.a = Mathf.Max(inside, halo) * S(0f, 2f, border);
            px[j * W + i] = c;
        }
        var tex = new Texture2D(W, H, TextureFormat.RGBA32, false);
        tex.SetPixels(px); tex.Apply();
        string path = Dir + "/" + file;
        File.WriteAllBytes(path, tex.EncodeToPNG());
        Object.DestroyImmediate(tex);
        AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
        return Tex(file, alpha: true, size: 256);
    }

    /// <summary>Unlit alpha-blended material of an eye decal (tex == null: an invisible material for the old eye shell).</summary>
    static Material EyeDecalMat(string name, Texture2D tex, float gain) {
        var m = Asset(name, "Universal Render Pipeline/Unlit");
        if (tex != null) m.SetTexture("_BaseMap", tex);
        m.SetColor("_BaseColor", tex != null ? new Color(gain, gain, gain, 1f) : new Color(0f, 0f, 0f, 0f));
        m.SetFloat("_Surface", 1f); m.SetFloat("_Blend", 0f);
        m.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha); m.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
        if (m.HasProperty("_SrcBlendAlpha")) m.SetFloat("_SrcBlendAlpha", (float)BlendMode.One);
        if (m.HasProperty("_DstBlendAlpha")) m.SetFloat("_DstBlendAlpha", (float)BlendMode.OneMinusSrcAlpha);
        m.SetFloat("_ZWrite", 0f);
        m.SetOverrideTag("RenderType", "Transparent");
        m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        m.DisableKeyword("_ALPHATEST_ON");
        m.renderQueue = (int)RenderQueue.Transparent;
        EditorUtility.SetDirty(m);
        return m;
    }

    /// <summary>The body triangles around one eye, lifted off the fur, with the eye texture projected along the eye's
    /// normal (u towards the outer corner, slanted up by EyeSlant). The decal is skinned exactly like the body under
    /// it (same bind space, bone weights and bind poses): the skin round the eyes is only 84..98 % on the head bone,
    /// so a rigid decal slid off the eyeball whenever the head turned on the neck.</summary>
    static Mesh EyeDecalMesh(string name, SkinnedMeshRenderer body, Transform head, Vector3 c, Vector3 n, Vector3 outer, out string info,
                             float halfW = EyeHalfWidth, float halfH = EyeHalfHeight, float lift = EyeLift) {
        info = "no head bone in the body mesh";
        var src = body != null ? body.sharedMesh : null;
        int bone = src != null ? Array.IndexOf(body.bones, head) : -1;
        if (bone < 0) return null;
        var toWorld = head.localToWorldMatrix * src.bindposes[bone];
        var verts = src.vertices; var norms = src.normals; var tris = src.triangles;
        n.Normalize();
        var r0 = (outer - n * Vector3.Dot(outer, n)).normalized;
        var u0 = Vector3.Cross(n, r0); if (u0.y < 0f) u0 = -u0;
        float a = EyeSlant * Mathf.Deg2Rad;
        var r = r0 * Mathf.Cos(a) + u0 * Mathf.Sin(a);
        var u = -r0 * Mathf.Sin(a) + u0 * Mathf.Cos(a);

        var wp = new Dictionary<int, Vector3>(); var wn = new Dictionary<int, Vector3>();
        float reach = (halfW + halfH) * 2.5f, snap = 0f;
        for (int i = 0; i < verts.Length; i++) {
            var p = toWorld.MultiplyPoint3x4(verts[i]);
            if ((p - c).sqrMagnitude > reach * reach) continue;
            wp[i] = p; wn[i] = toWorld.MultiplyVector(norms[i]).normalized;
        }
        {   // put the centre on the skin: the outermost surface facing n within 5 mm of the axis
            float top = float.MinValue;
            foreach (var kv in wp) {
                var d = kv.Value - c; float dn = Vector3.Dot(d, n);
                if ((d - n * dn).sqrMagnitude < 0.005f * 0.005f && Mathf.Abs(dn) < 0.03f && Vector3.Dot(wn[kv.Key], n) > 0.3f) top = Mathf.Max(top, dn);
            }
            if (top > float.MinValue) { c += n * top; snap = top; }
        }
        bool In(Vector3 p) {
            var d = p - c;
            return Mathf.Abs(Vector3.Dot(d, r)) < halfW && Mathf.Abs(Vector3.Dot(d, u)) < halfH && Mathf.Abs(Vector3.Dot(d, n)) < EyeDepth;
        }
        // a triangle belongs to the decal when its footprint (across / up) overlaps the decal rectangle: the head's
        // triangles are ~1 cm, so "a vertex inside" would leave holes
        bool Overlaps(Vector3 q0, Vector3 q1, Vector3 q2) {
            Vector3 d0 = q0 - c, d1 = q1 - c, d2 = q2 - c;
            float a0 = Vector3.Dot(d0, r), a1 = Vector3.Dot(d1, r), a2 = Vector3.Dot(d2, r);
            float b0 = Vector3.Dot(d0, u), b1 = Vector3.Dot(d1, u), b2 = Vector3.Dot(d2, u);
            if (Mathf.Min(a0, Mathf.Min(a1, a2)) > halfW || Mathf.Max(a0, Mathf.Max(a1, a2)) < -halfW) return false;
            if (Mathf.Min(b0, Mathf.Min(b1, b2)) > halfH || Mathf.Max(b0, Mathf.Max(b1, b2)) < -halfH) return false;
            float n0 = Vector3.Dot(d0, n), n1 = Vector3.Dot(d1, n), n2 = Vector3.Dot(d2, n);
            return Mathf.Min(Mathf.Abs(n0), Mathf.Min(Mathf.Abs(n1), Mathf.Abs(n2))) < EyeDepth;
        }
        var bw = src.boneWeights; float wMin = 1f; int soft = 0;
        var map = new Dictionary<int, int>(); var toMesh = toWorld.inverse; var w = new List<BoneWeight>();
        var v = new List<Vector3>(); var nn = new List<Vector3>(); var uv = new List<Vector2>(); var tri = new List<int>();
        float dMin = 1f, dMax = -1f;
        for (int t = 0; t < tris.Length; t += 3) {
            int i0 = tris[t], i1 = tris[t + 1], i2 = tris[t + 2];
            if (!wp.TryGetValue(i0, out var p0) || !wp.TryGetValue(i1, out var p1) || !wp.TryGetValue(i2, out var p2)) continue;
            if (!Overlaps(p0, p1, p2)) continue;
            if (Vector3.Dot((wn[i0] + wn[i1] + wn[i2]).normalized, n) < 0.15f) continue;            // folds that face away
            foreach (int id in new[] { i0, i1, i2 }) {
                if (!map.TryGetValue(id, out int k)) {
                    k = v.Count; map[id] = k;
                    var d = wp[id] - c;
                    v.Add(toMesh.MultiplyPoint3x4(wp[id] + wn[id] * lift));
                    nn.Add(norms[id]);
                    if (bw.Length == verts.Length) w.Add(bw[id]);
                    uv.Add(new Vector2(0.5f + Vector3.Dot(d, r) / (2f * halfW), 0.5f + Vector3.Dot(d, u) / (2f * halfH)));
                    float dn = Vector3.Dot(d, n); dMin = Mathf.Min(dMin, dn); dMax = Mathf.Max(dMax, dn);
                    if (bw.Length == verts.Length) {
                        var q = bw[id];
                        float hw = (q.boneIndex0 == bone ? q.weight0 : 0f) + (q.boneIndex1 == bone ? q.weight1 : 0f) + (q.boneIndex2 == bone ? q.weight2 : 0f) + (q.boneIndex3 == bone ? q.weight3 : 0f);
                        wMin = Mathf.Min(wMin, hw); if (hw < 0.98f) soft++;
                    }
                }
                tri.Add(k);
            }
        }
        info = $"{v.Count} vertices, {tri.Count / 3} triangles, relief {dMin * 1000f:F1}..{dMax * 1000f:F1} mm, head weight min {wMin:F2} ({soft} vertices < 0.98), snapped {snap * 1000f:F1} mm, centre {c:F3} normal {n:F2} across {r:F2} up {u:F2}";
        if (tri.Count < 9) return null;
        string path = Dir + "/" + name + ".asset";
        var m = AssetDatabase.LoadAssetAtPath<Mesh>(path);
        if (m == null) { m = new Mesh { name = name }; AssetDatabase.CreateAsset(m, path); }
        m.Clear();
        m.SetVertices(v); m.SetNormals(nn); m.SetUVs(0, uv); m.SetTriangles(tri, 0);
        if (w.Count != v.Count) { info += " (no bone weights in the body mesh)"; return null; }
        m.boneWeights = w.ToArray(); m.bindposes = src.bindposes;
        m.RecalculateBounds();
        EditorUtility.SetDirty(m);
        return m;
    }

    static Transform EyeDecal(string name, Transform head, SkinnedMeshRenderer body, Mesh mesh, Material mat, bool active, Transform parent = null) {
        var go = new GameObject(name);
        go.transform.SetParent(parent != null ? parent : head, false);
        var mr = go.AddComponent<SkinnedMeshRenderer>();
        mr.sharedMesh = mesh; mr.bones = body.bones; mr.rootBone = head;
        // bounds in the head bone's space, with room for the blend with the neighbouring bones
        int bone = Array.IndexOf(body.bones, head);
        var toHead = mesh.bindposes[bone];
        var bb = new Bounds(toHead.MultiplyPoint3x4(mesh.vertices[0]), Vector3.zero);
        foreach (var q in mesh.vertices) bb.Encapsulate(toHead.MultiplyPoint3x4(q));
        bb.Expand(0.08f);
        mr.localBounds = bb; mr.updateWhenOffscreen = false;
        mr.sharedMaterial = mat;
        mr.shadowCastingMode = ShadowCastingMode.Off; mr.receiveShadows = false;
        mr.lightProbeUsage = LightProbeUsage.Off; mr.reflectionProbeUsage = ReflectionProbeUsage.Off;
        go.SetActive(active);
        return go.transform;
    }

    /// <summary>The typical dark fur colour (sRGB) of the body texture round a point: the darker third of the texels under
    /// the vertices r0..r1 away from c.</summary>
    static Color FurColour(SkinnedMeshRenderer body, Transform head, string png, Vector3 c, float r0, float r1, out int count) {
        count = 0;
        var src = body.sharedMesh; int bone = Array.IndexOf(body.bones, head);
        var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
        tex.LoadImage(File.ReadAllBytes(Dir + "/" + png));
        var toWorld = head.localToWorldMatrix * src.bindposes[bone];
        var verts = src.vertices; var uvs = src.uv;
        var cols = new List<Color>();
        for (int i = 0; i < verts.Length; i++) {
            float d = (toWorld.MultiplyPoint3x4(verts[i]) - c).magnitude;
            if (d >= r0 && d <= r1) cols.Add(tex.GetPixelBilinear(uvs[i].x, uvs[i].y));
        }
        Object.DestroyImmediate(tex);
        count = cols.Count;
        if (cols.Count < 8) return new Color(0.27f, 0.32f, 0.42f);
        cols.Sort((x, y) => x.grayscale.CompareTo(y.grayscale));
        int i0 = cols.Count / 8, i1 = cols.Count * 3 / 8;
        var sum = Color.black;
        for (int i = i0; i < i1; i++) sum += cols[i];
        sum /= (i1 - i0); sum.a = 1f;
        return sum;
    }

    static Texture2D EyePatchTexture(string file, Color fur) {
        const int N = 64;
        var px = new Color[N * N];
        for (int j = 0; j < N; j++) for (int i = 0; i < N; i++) {
            float x = i / (N - 1f) * 2f - 1f, y = j / (N - 1f) * 2f - 1f, r = Mathf.Sqrt(x * x + y * y);
            var c = fur; c.a = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.93f, 0.58f, r));
            px[j * N + i] = c;
        }
        var tex = new Texture2D(N, N, TextureFormat.RGBA32, false);
        tex.SetPixels(px); tex.Apply();
        string path = Dir + "/" + file;
        File.WriteAllBytes(path, tex.EncodeToPNG());
        Object.DestroyImmediate(tex);
        AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
        return Tex(file, alpha: true, size: 64);
    }

    /// <summary>Matte lit alpha-blended material of the fur patch (drawn just before the eye decals).</summary>
    static Material EyePatchMat(string name, Texture2D tex) {
        var m = Asset(name, "Universal Render Pipeline/Lit");
        m.SetTexture("_BaseMap", tex); m.SetColor("_BaseColor", Color.white);
        m.SetFloat("_Metallic", 0f); m.SetFloat("_Smoothness", 0.12f);
        m.SetFloat("_Surface", 1f); m.SetFloat("_Blend", 0f);
        m.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha); m.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
        if (m.HasProperty("_SrcBlendAlpha")) m.SetFloat("_SrcBlendAlpha", (float)BlendMode.One);
        if (m.HasProperty("_DstBlendAlpha")) m.SetFloat("_DstBlendAlpha", (float)BlendMode.OneMinusSrcAlpha);
        m.SetFloat("_ZWrite", 0f);
        m.SetOverrideTag("RenderType", "Transparent");
        m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        m.DisableKeyword("_ALPHATEST_ON"); m.DisableKeyword("_ALPHAPREMULTIPLY_ON");
        m.SetShaderPassEnabled("DepthOnly", false); m.SetShaderPassEnabled("ShadowCaster", false);
        m.renderQueue = (int)RenderQueue.Transparent - 1;
        EditorUtility.SetDirty(m);
        return m;
    }

    /// World-space points of the gear submesh that uses mat (rigid on the head bone), or null.
    static Vector3[] HeadPoints(SkinnedMeshRenderer gear, Material mat, Transform head) {
        if (gear == null || gear.sharedMesh == null) return null;
        var mesh = gear.sharedMesh;
        int sub = Array.IndexOf(gear.sharedMaterials, mat);
        int bone = Array.IndexOf(gear.bones, head);
        if (sub < 0 || sub >= mesh.subMeshCount || bone < 0) return null;
        var toWorld = head.localToWorldMatrix * mesh.bindposes[bone];
        var verts = mesh.vertices;
        var pts = mesh.GetTriangles(sub).Distinct().Select(i => toWorld.MultiplyPoint3x4(verts[i])).ToArray();
        return pts.Length >= 12 ? pts : null;
    }

    /// The vertices skinned mostly to one bone, in world space (bind pose).
    static List<Vector3> BonePoints(SkinnedMeshRenderer smr, Transform bone) {
        var list = new List<Vector3>();
        var mesh = smr != null ? smr.sharedMesh : null;
        int b = mesh != null ? Array.IndexOf(smr.bones, bone) : -1;
        if (b < 0) return list;
        var toWorld = bone.localToWorldMatrix * mesh.bindposes[b];
        var verts = mesh.vertices; var bw = mesh.boneWeights;
        for (int i = 0; i < verts.Length && i < bw.Length; i++)
            if (bw[i].boneIndex0 == b && bw[i].weight0 > 0.5f) list.Add(toWorld.MultiplyPoint3x4(verts[i]));
        return list;
    }

    /// Two crossed quads (both faces), root at the origin, tip at +Z * TongueStretch, 1 wide: one painted tongue seen from any side.
    static Mesh FlameMesh() {
        string path = Dir + "/Fenrir_FlameMesh.asset";
        var m = AssetDatabase.LoadAssetAtPath<Mesh>(path);
        if (m == null) { m = new Mesh { name = "Fenrir_FlameMesh" }; AssetDatabase.CreateAsset(m, path); }
        m.Clear();
        var v = new List<Vector3>(); var uv = new List<Vector2>(); var tri = new List<int>();
        for (int k = 0; k < 2; k++) {
            var across = k == 0 ? Vector3.right : Vector3.up;
            int b = v.Count;
            v.Add(-across * 0.5f); v.Add(across * 0.5f);
            v.Add(across * 0.5f + Vector3.forward * TongueStretch); v.Add(-across * 0.5f + Vector3.forward * TongueStretch);
            uv.Add(new Vector2(0f, 0f)); uv.Add(new Vector2(1f, 0f)); uv.Add(new Vector2(1f, 1f)); uv.Add(new Vector2(0f, 1f));
            tri.AddRange(new[] { b, b + 1, b + 2, b, b + 2, b + 3, b, b + 2, b + 1, b, b + 3, b + 2 });
        }
        m.SetVertices(v); m.SetUVs(0, uv); m.SetTriangles(tri, 0);
        m.RecalculateNormals(); m.RecalculateBounds();
        EditorUtility.SetDirty(m);
        return m;
    }

    /// <summary>Painted flame tongues (crossed-quad mesh particles pointing along the emitter's +Z = dir), simulated in the
    /// emitter's space so the wolf wears its fire at any speed. width / length are of one tongue, in wolf metres.</summary>
    static Transform Flame(string name, Transform bone, Vector3 offset, Vector3 dir, Material mat, Mesh mesh,
                           float rate, float width, float length, float life, float speed, float radius, float rise, float angle) {
        var go = new GameObject(name);
        go.transform.position = bone.position + offset;
        go.transform.rotation = Quaternion.LookRotation(dir.normalized);
        go.transform.SetParent(bone, true);

        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = ps.main;
        main.duration = 1f;
        main.loop = true;
        main.playOnAwake = true;
        main.prewarm = false;
        main.startLifetime = new ParticleSystem.MinMaxCurve(life * 0.7f, life);
        main.startSpeed = new ParticleSystem.MinMaxCurve(speed * 0.6f, speed);
        main.startSize3D = true;
        main.startSizeX = new ParticleSystem.MinMaxCurve(width * 0.8f, width * 1.2f);
        main.startSizeY = new ParticleSystem.MinMaxCurve(width * 0.8f, width * 1.2f);
        main.startSizeZ = new ParticleSystem.MinMaxCurve(length / TongueStretch * 0.75f, length / TongueStretch * 1.2f);
        main.startRotation3D = true;                            // lean a little, any roll about the tongue's axis
        main.startRotationX = new ParticleSystem.MinMaxCurve(-0.16f, 0.16f);
        main.startRotationY = new ParticleSystem.MinMaxCurve(-0.16f, 0.16f);
        main.startRotationZ = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
        main.startColor = Color.white;
        main.simulationSpace = ParticleSystemSimulationSpace.Local;
        main.scalingMode = ParticleSystemScalingMode.Hierarchy;
        main.gravityModifier = 0f;
        main.maxParticles = 64;

        var em = ps.emission;
        em.enabled = true;
        em.rateOverTime = rate;

        var sh = ps.shape;
        sh.enabled = true;
        sh.shapeType = ParticleSystemShapeType.Cone;
        sh.angle = angle;
        sh.radius = radius;

        var flat = AnimationCurve.Constant(0f, 1f, 0f);
        var vel = ps.velocityOverLifetime;                      // the tongues drift upwards as they go
        vel.enabled = true;
        vel.space = ParticleSystemSimulationSpace.World;
        vel.x = new ParticleSystem.MinMaxCurve(1f, flat);
        vel.y = new ParticleSystem.MinMaxCurve(rise, new AnimationCurve(new Keyframe(0f, 0.15f), new Keyframe(1f, 1f)));
        vel.z = new ParticleSystem.MinMaxCurve(1f, flat);

        var col = ps.colorOverLifetime;                         // the colours are painted in the sheet: only cool down and vanish
        col.enabled = true;
        var g = new Gradient();
        g.SetKeys(
            new[] {
                new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 0.45f),
                new GradientColorKey(new Color(1f, 0.72f, 0.55f), 0.8f), new GradientColorKey(new Color(0.95f, 0.42f, 0.30f), 1f),
            },
            new[] {
                new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.07f),
                new GradientAlphaKey(1f, 0.78f), new GradientAlphaKey(0f, 1f),
            });
        col.color = new ParticleSystem.MinMaxGradient(g);

        var sol = ps.sizeOverLifetime;                          // grows out of the root, then shrinks to a point
        sol.enabled = true;
        sol.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(
            new Keyframe(0f, 0.30f), new Keyframe(0.20f, 1f), new Keyframe(0.55f, 0.85f), new Keyframe(1f, 0.15f)));

        var tsa = ps.textureSheetAnimation;                     // 4 painted frames of one wavering flame
        tsa.enabled = true;
        tsa.mode = ParticleSystemAnimationMode.Grid;
        tsa.numTilesX = 2; tsa.numTilesY = 2;
        tsa.animation = ParticleSystemAnimationType.WholeSheet;
        tsa.cycleCount = 1;
        tsa.frameOverTime = new ParticleSystem.MinMaxCurve(1f,
            new AnimationCurve(new Keyframe(0f, 0f), new Keyframe(1f, 0.62f)),
            new AnimationCurve(new Keyframe(0f, 0.38f), new Keyframe(1f, 0.999f)));

        var r = go.GetComponent<ParticleSystemRenderer>();
        r.sharedMaterial = mat;
        r.renderMode = ParticleSystemRenderMode.Mesh;
        r.mesh = mesh;
        r.alignment = ParticleSystemRenderSpace.Local;
        r.enableGPUInstancing = false;
        r.sortMode = ParticleSystemSortMode.YoungestInFront;
        r.shadowCastingMode = ShadowCastingMode.Off;
        r.receiveShadows = false;
        r.lightProbeUsage = LightProbeUsage.Off;
        r.reflectionProbeUsage = ReflectionProbeUsage.Off;
        return go.transform;
    }

    static Transform Fire(string name, Transform bone, Vector3 offset, Vector3 dir, Material mat,
                          float rate, float size, float life, float speed, float radius, float rise) {
        var go = new GameObject(name);
        go.transform.position = bone.position + offset;
        go.transform.rotation = Quaternion.LookRotation(dir.normalized);
        go.transform.SetParent(bone, true);

        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = ps.main;
        main.duration = 1f;
        main.loop = true;
        main.playOnAwake = true;
        main.prewarm = false;
        main.startLifetime = new ParticleSystem.MinMaxCurve(life * 0.6f, life);
        main.startSpeed = new ParticleSystem.MinMaxCurve(speed * 0.5f, speed);
        main.startSize = new ParticleSystem.MinMaxCurve(size * 0.9f, size * 1.5f);
        main.startRotation = new ParticleSystem.MinMaxCurve(-0.5f, 0.5f);
        main.startColor = Color.white;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.scalingMode = ParticleSystemScalingMode.Hierarchy;
        main.gravityModifier = 0f;
        main.maxParticles = 128;

        var em = ps.emission;
        em.enabled = true;
        em.rateOverTime = rate * 2.2f;

        var sh = ps.shape;
        sh.enabled = true;
        sh.shapeType = ParticleSystemShapeType.Cone;
        sh.angle = 14f;
        sh.radius = radius;

        var vel = ps.velocityOverLifetime;
        vel.enabled = true;
        vel.space = ParticleSystemSimulationSpace.World;
        vel.x = new ParticleSystem.MinMaxCurve(0f);
        vel.y = new ParticleSystem.MinMaxCurve(rise);
        vel.z = new ParticleSystem.MinMaxCurve(0f);

        var col = ps.colorOverLifetime;
        col.enabled = true;
        var g = new Gradient();
        g.SetKeys(
            new[] {
                new GradientColorKey(new Color(1f, 0.93f, 0.45f), 0f),
                new GradientColorKey(new Color(1f, 0.55f, 0.08f), 0.3f),
                new GradientColorKey(new Color(0.85f, 0.16f, 0.03f), 0.7f),
                new GradientColorKey(new Color(0.18f, 0.05f, 0.03f), 1f),
            },
            new[] {
                new GradientAlphaKey(0f, 0f), new GradientAlphaKey(0.95f, 0.12f),
                new GradientAlphaKey(0.8f, 0.6f), new GradientAlphaKey(0f, 1f),
            });
        col.color = new ParticleSystem.MinMaxGradient(g);

        var sol = ps.sizeOverLifetime;
        sol.enabled = true;
        sol.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(
            new Keyframe(0f, 0.55f), new Keyframe(0.25f, 1f), new Keyframe(1f, 0.2f)));

        var r = go.GetComponent<ParticleSystemRenderer>();
        r.sharedMaterial = mat;
        r.renderMode = ParticleSystemRenderMode.Billboard;
        r.shadowCastingMode = ShadowCastingMode.Off;
        r.receiveShadows = false;
        r.lightProbeUsage = LightProbeUsage.Off;
        r.reflectionProbeUsage = ReflectionProbeUsage.Off;
        return go.transform;
    }

    /// <summary>One-shot fireball of the ignition; the intro activates the object for a moment.</summary>
    static ParticleSystem Burst(string name, Transform bone, Material mat, Mesh mesh) {
        var t = Flame(name, bone, new Vector3(0f, 0.02f, 0f), Vector3.up, mat, mesh, rate: 0f, width: 0.11f, length: 0.26f, life: 0.6f, speed: 0.6f, radius: 0.12f, rise: 0.45f, angle: 12f);
        var ps = t.GetComponent<ParticleSystem>();
        var main = ps.main;
        main.loop = false;
        main.duration = 0.7f;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.3f, 0.6f);
        var em = ps.emission;
        em.rateOverTime = 0f;
        em.SetBursts(new[] { new ParticleSystem.Burst(0f, 30) });
        var sh = ps.shape;
        sh.shapeType = ParticleSystemShapeType.Hemisphere;      // +Z of the emitter = up
        sh.radius = 0.12f;
        main.startRotationX = new ParticleSystem.MinMaxCurve(-0.7f, 0.7f);
        main.startRotationY = new ParticleSystem.MinMaxCurve(-0.7f, 0.7f);
        t.gameObject.SetActive(false);
        return ps;
    }

    /// <summary>The three looks of the FX layer. Every clip keys every toggled object, so no state depends on defaults.</summary>
    static (AnimationClip bound, AnimationClip ignite, AnimationClip unleashed) FxClips(
            Transform model, Transform fire, Transform grey, Transform flash, List<Transform> fx, Transform burst,
            Transform hotGear, Transform coldGear, List<Transform> hotOnly, List<Transform> coldOnly) {
        AnimationClip Make(string path, string name, float length, bool loop, Action<Action<Transform, float[]>> fill) {
            var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(path);
            if (clip == null) { clip = new AnimationClip { name = name }; AssetDatabase.CreateAsset(clip, path); }
            clip.ClearCurves();
            clip.frameRate = 30f;
            fill((t, timeValue) => {
                if (t == null) return;
                var c = new AnimationCurve();
                for (int i = 0; i < timeValue.Length; i += 2)
                    c.AddKey(new Keyframe(timeValue[i], timeValue[i + 1], float.PositiveInfinity, float.PositiveInfinity));
                float last = timeValue[timeValue.Length - 2];
                if (last < length) c.AddKey(new Keyframe(length, timeValue[timeValue.Length - 1], float.PositiveInfinity, float.PositiveInfinity));
                clip.SetCurve(AnimationUtility.CalculateTransformPath(t, model), typeof(GameObject), "m_IsActive", c);
            });
            var st = AnimationUtility.GetAnimationClipSettings(clip);
            st.loopTime = loop;
            AnimationUtility.SetAnimationClipSettings(clip, st);
            EditorUtility.SetDirty(clip);
            return clip;
        }
        float[] K(params float[] v) => v;
        float t0 = HowlIgnite, t1 = HowlIgnite + IntroFlash;

        var bound = Make(Dir + "/Fenrir_Bound.anim", "Fenrir_Bound", 1f, true, set => {
            set(grey, K(0f, 1f)); set(coldGear, K(0f, 1f));
            set(flash, K(0f, 0f)); set(fire, K(0f, 0f)); set(burst, K(0f, 0f)); set(hotGear, K(0f, 0f));
            foreach (var f in fx) set(f, K(0f, 0f));
            foreach (var f in hotOnly) set(f, K(0f, 0f));
            foreach (var f in coldOnly) set(f, K(0f, 1f));
        });
        var ignite = Make(IntroPath, "Fenrir_Intro", IgniteLength, false, set => {
            set(grey, K(0f, 1f, t0, 0f)); set(coldGear, K(0f, 1f, t0, 0f));
            set(flash, K(0f, 0f, t0, 1f, t1, 0f));
            set(fire, K(0f, 0f, t1, 1f));
            set(burst, K(0f, 0f, t0, 1f, IgniteLength - 0.04f, 0f));
            set(hotGear, K(0f, 0f, t0, 1f));
            foreach (var f in fx) set(f, K(0f, 0f, t0, 1f));
            foreach (var f in hotOnly) set(f, K(0f, 0f, t0, 1f));
            foreach (var f in coldOnly) set(f, K(0f, 1f, t0, 0f));
        });
        var unleashed = Make(Dir + "/Fenrir_Unleashed.anim", "Fenrir_Unleashed", 1f, true, set => {
            set(fire, K(0f, 1f)); set(hotGear, K(0f, 1f));
            set(grey, K(0f, 0f)); set(coldGear, K(0f, 0f)); set(flash, K(0f, 0f)); set(burst, K(0f, 0f));
            foreach (var f in fx) set(f, K(0f, 1f));
            foreach (var f in hotOnly) set(f, K(0f, 1f));
            foreach (var f in coldOnly) set(f, K(0f, 0f));
        });
        return (bound, ignite, unleashed);
    }

    /// <summary>Layer mask of the howl / bite: only the spine chain up to the head (legs, hips and tail stay with idle / run).</summary>
    static AvatarMask UpperMask(Transform model) {
        string path = Dir + "/Fenrir_Upper.mask";
        var mask = AssetDatabase.LoadAssetAtPath<AvatarMask>(path);
        if (mask == null) { mask = new AvatarMask { name = "Fenrir_Upper" }; AssetDatabase.CreateAsset(mask, path); }
        var upper = new HashSet<string> { "spine", "chest", "neck", "head" };
        var all = model.GetComponentsInChildren<Transform>(true);
        mask.transformCount = all.Length;
        int on = 0;
        for (int i = 0; i < all.Length; i++) {
            mask.SetTransformPath(i, AnimationUtility.CalculateTransformPath(all[i], model));
            bool active = upper.Contains(all[i].name);
            mask.SetTransformActive(i, active);
            if (active) on++;
        }
        if (on != upper.Count) throw new Exception($"upper-body mask found {on} of {upper.Count} bones");
        EditorUtility.SetDirty(mask);
        return mask;
    }

    // ================================================================== ATTACH / REMOVE
    static void AttachAll() {
        Log(""); Log($"FenrirSkin attach — {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
        var skin = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
        if (skin == null) throw new Exception(PrefabPath + " missing — run '1. Build Fenrir skin prefab' first");
        var rules = AssetDatabase.LoadAssetAtPath<ValidationRules>(RulesPath);
        if (rules == null) throw new Exception("ValidationRules not found at " + RulesPath);
        int layer = LayerMask.NameToLayer(TournamentLayerName);

        float wolfLen;
        { var tmp = (GameObject)PrefabUtility.InstantiatePrefab(skin); wolfLen = MeshBounds(tmp).size.z; Object.DestroyImmediate(tmp); }

        foreach (var path in Robots) {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (prefab == null) { Log($"!! {path} missing"); continue; }
            Count(prefab, rules, out int e0, out int w0, out _);
            string backup = Backup(path);

            var root = PrefabUtility.LoadPrefabContents(path);
            try {
                Strip(root);
                var cb = Chassis(root, true);
                var go = (GameObject)PrefabUtility.InstantiatePrefab(skin, root.transform);
                go.name = SkinName;
                float s = cb.size.z * LengthFactor / wolfLen;
                go.transform.localRotation = Quaternion.identity;
                go.transform.localScale = Vector3.one * s;
                go.transform.localPosition = new Vector3(0f, Chassis(root).min.y + GroundLift, cb.center.z + ForwardShift);   // feet at wheel level
                foreach (var t in go.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = layer;
                Log($"  {path}: chassis centre {cb.center:F3} size {cb.size:F3} → skin scale {s:F3}, pos {go.transform.localPosition:F3}");
                PrefabUtility.SaveAsPrefabAsset(root, path);
            } finally {
                PrefabUtility.UnloadPrefabContents(root);
            }
            AssetDatabase.SaveAssets();
            AssetDatabase.ImportAsset(path);

            prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            Count(prefab, rules, out int e1, out int w1, out string report);
            Log(report);
            Log($"  => {prefab.name}: errors {e0} → {e1}, warnings {w0} → {w1}");
            if (e1 > e0 || w1 > w0) {
                File.Copy(backup, path, true);
                AssetDatabase.ImportAsset(path);
                Log($"  !! validation got worse — {path} restored from {backup}");
            }
        }
    }

    static void RemoveAll() {
        Log($"FenrirSkin remove — {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
        foreach (var path in Robots) {
            if (AssetDatabase.LoadAssetAtPath<GameObject>(path) == null) continue;
            Backup(path);
            var root = PrefabUtility.LoadPrefabContents(path);
            try {
                int n = Strip(root);
                int shown = SetBasicLook(root, true);
                if (n > 0 || shown > 0) PrefabUtility.SaveAsPrefabAsset(root, path);
                Log($"  {path}: removed {n}, basic-look renderers re-enabled {shown}");
            } finally { PrefabUtility.UnloadPrefabContents(root); }
        }
        AssetDatabase.SaveAssets();
    }

    // ---- basic look (ConstructionView MeshRenderers). Colliders, zones, sizes and the RobotView copies are not touched.
    static void BasicLookAll(bool visible) {
        Log($"FenrirSkin basic look {(visible ? "SHOW" : "HIDE")} — {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
        var rules = AssetDatabase.LoadAssetAtPath<ValidationRules>(RulesPath);
        if (rules == null) throw new Exception("ValidationRules not found at " + RulesPath);
        foreach (var path in Robots) {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (prefab == null) { Log($"!! {path} missing"); continue; }
            Count(prefab, rules, out int e0, out int w0, out _);
            string backup = Backup(path);
            var root = PrefabUtility.LoadPrefabContents(path);
            try {
                var sk = root.transform.Find(SkinName);
                if (!visible && sk == null) { Log($"  {path}: no {SkinName} attached — skipped"); continue; }
                int n = SetBasicLook(root, visible);
                PrefabUtility.SaveAsPrefabAsset(root, path);
                Log($"  {path}: {n} renderers {(visible ? "enabled" : "disabled")}");
                foreach (var r in root.GetComponentsInChildren<Renderer>(true))
                    if (r.enabled && r.gameObject.activeInHierarchy && r.gameObject.layer != 6 && (sk == null || !r.transform.IsChildOf(sk)))
                        Log($"    still visible to tournament cameras: {r.name} (layer {r.gameObject.layer})");
            } finally {
                PrefabUtility.UnloadPrefabContents(root);
            }
            AssetDatabase.SaveAssets();
            AssetDatabase.ImportAsset(path);
            prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            Count(prefab, rules, out int e1, out int w1, out string report);
            Log(report);
            Log($"  => {prefab.name}: errors {e0} → {e1}, warnings {w0} → {w1}");
            if (e1 > e0 || w1 > w0) {
                File.Copy(backup, path, true);
                AssetDatabase.ImportAsset(path);
                Log($"  !! validation got worse — {path} restored from {backup}");
            }
        }
    }

    static int SetBasicLook(GameObject root, bool visible) {
        int cv = LayerMask.NameToLayer("ConstructionView"), n = 0;
        foreach (var r in root.GetComponentsInChildren<MeshRenderer>(true)) {
            if (r.gameObject.layer != cv || r.enabled == visible) continue;
            r.enabled = visible; n++;
        }
        return n;
    }

    static int Strip(GameObject root) {
        var old = root.GetComponentsInChildren<Transform>(true).Where(t => t != null && t.name == SkinName && t.parent == root.transform).ToList();
        foreach (var t in old) Object.DestroyImmediate(t.gameObject);
        return old.Count;
    }

    static string Backup(string path) {
        string dir = Path.Combine(Directory.GetCurrentDirectory(), "Logs", "FenrirSkinBackup");
        Directory.CreateDirectory(dir);
        string dst = Path.Combine(dir, $"{Path.GetFileNameWithoutExtension(path)}_{DateTime.Now:yyyyMMdd_HHmmss}.prefab");
        File.Copy(path, dst, true);
        return dst;
    }

    static void Count(GameObject prefab, ValidationRules rules, out int errors, out int warnings, out string report) {
        var findings = Turnaj.TeamValidation.RobotCheck(prefab, rules);
        errors = findings.Count(f => f.Severity == Severity.Error);
        // the organizers allowed visual-only scripts (2026-11-28); the validator still lists ours for the human review
        int review = findings.Count(f => f.Severity == Severity.Warning && f.ToString().Contains(DriverName));
        warnings = findings.Count(f => f.Severity == Severity.Warning) - review;
        report = Findings.Report($"{prefab.name} RobotCheck", findings)
                 + (review > 0 ? $"\n  ({review} warning(s) above: the expected 'Custom script {DriverName} – review by hand'; other warnings: {warnings})" : "");
    }

    /// <summary>Root-local AABB of the body + wheel meshes (basic look), used only to size and place the skin.</summary>
    static Bounds Chassis(GameObject root, bool whole = false) {
        int cv = LayerMask.NameToLayer("ConstructionView");
        bool any = false; var b = new Bounds();
        var w2l = root.transform.worldToLocalMatrix;
        foreach (var mf in root.GetComponentsInChildren<MeshFilter>(true)) {
            if (mf.sharedMesh == null || mf.gameObject.layer != cv) continue;
            bool core = mf.name == "body_shape" || mf.name == "battery_shape" || mf.name == "wheels_shape";
            if (!core && !(whole && mf.name == "bumper_shape")) continue;
            var mb = mf.sharedMesh.bounds;
            var m = w2l * mf.transform.localToWorldMatrix;
            for (int i = 0; i < 8; i++) {
                var c = mb.center + Vector3.Scale(mb.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                var p = m.MultiplyPoint3x4(c);
                if (!any) { b = new Bounds(p, Vector3.zero); any = true; } else b.Encapsulate(p);
            }
        }
        if (!any) throw new Exception("robot has no body/wheel meshes on ConstructionView");
        return b;
    }

    // ================================================================== DEBUG (batch only)
    public static void BatchInspect() {
        R = new StringBuilder();
        foreach (var path in Robots.Take(1)) {
            var root = PrefabUtility.LoadPrefabContents(path);
            try {
                Log(path);
                foreach (var t in root.GetComponentsInChildren<Transform>(true)) {
                    int depth = 0; for (var p = t; p != root.transform && p != null; p = p.parent) depth++;
                    var comps = t.GetComponents<Component>().Where(c => c != null && !(c is Transform)).Select(c => c.GetType().Name);
                    var mf = t.GetComponent<MeshFilter>();
                    string mb = mf != null && mf.sharedMesh != null ? $" mesh {mf.sharedMesh.bounds.size:F3}" : "";
                    Log($"{new string(' ', depth * 2)}{t.name} [L{t.gameObject.layer} {t.tag}] p{t.localPosition:F3} r{t.localEulerAngles:F0} s{t.localScale:F2} lossy{t.lossyScale:F2}{mb} {{{string.Join(",", comps)}}}");
                }
                Log("chassis: " + Chassis(root).ToString("F3") + "  whole: " + Chassis(root, true).ToString("F3"));
            } finally { PrefabUtility.UnloadPrefabContents(root); }
        }
        Flush("FenrirSkin_inspect.txt");
    }

    /// <summary>Renders the first robot the way the tournament cameras see it (everything except RobotView).</summary>
    public static void BatchPreview() {
        R = new StringBuilder();
        string outDir = Path.Combine(Directory.GetCurrentDirectory(), "Logs", "FenrirPreview");
        Directory.CreateDirectory(outDir);
        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

        var lightGo = new GameObject("Sun");
        var light = lightGo.AddComponent<Light>();
        light.type = LightType.Directional; light.intensity = 1.2f; light.shadows = LightShadows.Soft;
        lightGo.transform.rotation = Quaternion.Euler(50f, -35f, 0f);
        RenderSettings.ambientMode = AmbientMode.Flat;
        RenderSettings.ambientLight = new Color(0.55f, 0.55f, 0.58f);

        var floor = GameObject.CreatePrimitive(PrimitiveType.Plane);
        floor.transform.localScale = Vector3.one * 2f;
        var fm = new Material(Shader.Find("Universal Render Pipeline/Lit"));
        fm.SetColor("_BaseColor", new Color(0.9f, 0.9f, 0.9f));
        floor.GetComponent<Renderer>().sharedMaterial = fm;

        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(Robots[0]);
        var bot = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
        var cb = Chassis(bot, true);
        bot.transform.position = new Vector3(0f, -Chassis(bot).min.y, 0f);
        var focus = new Vector3(0f, cb.size.z * 0.42f, cb.center.z);
        float d = cb.size.z * 4.2f;

        var camGo = new GameObject("Cam");
        var cam = camGo.AddComponent<Camera>();
        cam.fieldOfView = 35f; cam.nearClipPlane = 0.05f; cam.farClipPlane = 100f;
        cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = new Color(0.75f, 0.78f, 0.82f);
        var rt = new RenderTexture(1280, 800, 24, RenderTextureFormat.ARGB32);
        cam.targetTexture = rt;

        var clip = AssetDatabase.LoadAllAssetsAtPath(FbxPath).OfType<AnimationClip>().FirstOrDefault(c => c.name == "Run");
        var skin = bot.transform.Find(SkinName);
        var views = new (string name, Vector3 dir)[] {
            ("front34", new Vector3(0.75f, 0.45f, 1f)), ("side", new Vector3(1f, 0.18f, 0f)),
            ("back34", new Vector3(-0.7f, 0.5f, -1f)), ("top", new Vector3(0.02f, 1f, -0.25f)),
        };
        var masks = new (string name, int mask)[] { ("tournament", ~(1 << 6)), ("skinonly", (1 << 9) | 1) };
        float[] times = { 0f, 0.5f };
        foreach (float t in times) {
            if (skin != null && clip != null) {
                var anim = skin.GetComponentInChildren<Animator>(true);
                clip.SampleAnimation(anim.gameObject, t * clip.length);
                foreach (var ps in skin.GetComponentsInChildren<ParticleSystem>(true)) { ps.Simulate(1.5f, false, true); }
            }
            foreach (var m in masks) foreach (var v in views) {
                if (t > 0f && v.name != "side" && v.name != "front34") continue;
                cam.cullingMask = m.mask;
                cam.transform.position = focus + v.dir.normalized * d;
                cam.transform.LookAt(focus);
                cam.Render();
                RenderTexture.active = rt;
                var tex = new Texture2D(rt.width, rt.height, TextureFormat.RGB24, false);
                tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
                tex.Apply();
                RenderTexture.active = null;
                string file = Path.Combine(outDir, $"{m.name}_{v.name}_t{(int)(t * 100):D2}.png");
                File.WriteAllBytes(file, tex.EncodeToPNG());
                Object.DestroyImmediate(tex);
                Log("  wrote " + file);
            }
        }
        cam.targetTexture = null;
        Flush("FenrirSkin_preview.txt");
    }
}

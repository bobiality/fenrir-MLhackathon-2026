// Editor only (not shipped): builds the VISUAL set of our home arena (Assets/OurTeam/ArenaFX/Fenrir/FenrirArenaSkin.prefab)
// and attaches it to Assets/OurTeam/OurHomeArena.prefab.
//
// Everything in the set is on the TournamentView layer (robot cameras never see it) and has NO colliders. The arena's own
// colliders, spawn points, trap / bonus cubes and ArenaTacticalSystem are not touched. "Attach" only
//   * adds the set as a nested child of the arena root,
//   * switches off the MeshRenderers of the stock look (ArenaMain / ArenaMarking / ArenaPosts) and of the spectator cubes,
//   * sets ArenaViewAngle.Yaw so the tournament cameras look at the set from its front.
// "Detach" undoes all of it. OurTeamHomeArena.Build overwrites the arena prefab -> run "Attach" again after it.
//
//   Unity -batchmode -quit -projectPath <p> -executeMethod OurTeamFenrirArena.BatchBuildAttach -logFile <f>
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using AIJam.Validation;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

public static class OurTeamFenrirArena {
    const string Dir = "Assets/OurTeam/ArenaFX/Fenrir";
    public const string SkinPath = Dir + "/FenrirArenaSkin.prefab";
    const string MeshPath = Dir + "/FenrirArenaMeshes.asset";
    public const string HomePath = "Assets/OurTeam/OurHomeArena.prefab";
    const string RulesPath = "Assets/Validation/ValidationRules.asset";
    const string FlameMatPath = "Assets/OurTeam/Skin/Fenrir/Fenrir_Flame.mat";
    public const string SkinName = "FenrirArenaSkin";
    static readonly string[] BasicLook = { "ArenaMain", "ArenaMarking", "ArenaPosts" };
    const float SkinYaw = 90f, StockYaw = 120f;

    // ---- layout (metres, set space: +Z = far side seen from the main camera, +X = screen right)
    const float FloorY = 0.004f, FloorApothem = 2.38f, FloorSpan = 4.8f;
    // the ice walls stand exactly where the real walls are: inner face at the apothem of the arena, same height
    const float WallIn = 2.148f, WallT = 0.17f, WallH = 0.70f, MagmaH = 0.34f, Tan225 = 0.41421356f;
    const float FireBase = 0.27f, FireH = 1.58f;
    // rune pillars on the corners of the octagon
    const float StoneR = 2.48f, BandY = 0.70f, BandH = 0.07f, CutY = 0.835f, CutSx = 0.16f, CutSz = -0.08f;
    const float WaterY = -1.2f;
    const int ChainSegs = 4;
    const float ChainR = 2.66f, ChainY = BandY + BandH * 0.5f, AnchorR = 5.35f, AnchorY = WaterY + 0.42f, ChainSag = 0.24f;
    static readonly Vector2[] TrapXZ = { new Vector2(-1.12f, -1.12f), new Vector2(1.12f, 1.12f) };
    static readonly Vector2[] PadXZ = { new Vector2(0f, -1.10f), new Vector2(0f, 1.10f) };

    static readonly StringBuilder R = new StringBuilder();
    static void Log(string s) { R.AppendLine(s); Debug.Log("[FenrirArena] " + s); }
    static int layer;
    static System.Random rng = new System.Random(1);
    static float Rnd(float a, float b) => a + (float)rng.NextDouble() * (b - a);
    static float Smooth(float a, float b, float x) { float k = Mathf.Clamp01((x - a) / (b - a)); return k * k * (3f - 2f * k); }
    static Vector3 Polar(float deg, float r, float y = 0f) => new Vector3(Mathf.Sin(deg * Mathf.Deg2Rad) * r, y, Mathf.Cos(deg * Mathf.Deg2Rad) * r);

    // ------------------------------------------------------------------ menu / batch

    [MenuItem("AI Jam/OurTeam/Arena/1. Build Fenrir arena set")]
    public static void MenuBuild() => Run("build", () => Build());

    [MenuItem("AI Jam/OurTeam/Arena/2. Attach Fenrir set to OurHomeArena + validate")]
    public static void MenuAttach() => Run("attach", () => Attach() && Check());

    [MenuItem("AI Jam/OurTeam/Arena/3. Detach Fenrir set (stock look back)")]
    public static void MenuDetach() => Run("detach", () => Detach() && Check());

    [MenuItem("AI Jam/OurTeam/Arena/Validate OurHomeArena")]
    public static void MenuCheck() => Run("check", () => Check());

    public static void BatchBuildAttach() => Run("build_attach", () => Build() && Attach() && Check());
    public static void BatchBuild() => Run("build", () => Build());

    static void Run(string what, Func<bool> job) {
        R.Clear();
        bool ok = false;
        try { ok = job(); }
        catch (Exception e) { Log("!! crashed: " + e); Debug.LogException(e); }
        finally {
            Log(ok ? "FENRIR ARENA OK" : "FENRIR ARENA FAILED");
            Directory.CreateDirectory("Logs");
            File.WriteAllText($"Logs/FenrirArena_{what}.txt", R.ToString());
            if (Application.isBatchMode) EditorApplication.Exit(ok ? 0 : 1);
            else EditorUtility.DisplayDialog("Fenrir arena", (ok ? "OK\n\n" : "FAILED\n\n") + Tail(R.ToString(), 1500), "Close");
        }
    }
    static string Tail(string s, int n) => s.Length <= n ? s : "…" + s.Substring(s.Length - n);

    // ------------------------------------------------------------------ flat-shaded mesh builder

    sealed class MB {
        readonly List<Vector3> v = new List<Vector3>(), n = new List<Vector3>();
        readonly List<Color> c = new List<Color>();
        readonly List<Vector2> uv = new List<Vector2>();
        readonly List<int> t = new List<int>();
        public Matrix4x4 M = Matrix4x4.identity;
        public Func<Vector3, Vector3, Color> Shade = (p, nn) => Color.white;                                  // (position, face normal)
        public Func<Vector3, Vector3, Vector2> UV = (p, nn) => new Vector2(p.x + p.z * 0.7f, p.y + p.z * 0.3f);
        public int Count => v.Count;

        static float Facing(Vector3 a, Vector3 b, Vector3 cc, Vector3 inside) =>
            Vector3.Dot(Vector3.Cross(b - a, cc - a).normalized, (a + b + cc) / 3f - inside);

        void Raw(Vector3 a, Vector3 b, Vector3 cc, bool flip) {
            if (flip) { var s = b; b = cc; cc = s; }
            var nn = Vector3.Cross(b - a, cc - a);
            if (nn.sqrMagnitude < 1e-14f) return;
            nn.Normalize();
            int i = v.Count;
            v.Add(a); v.Add(b); v.Add(cc);
            n.Add(nn); n.Add(nn); n.Add(nn);
            c.Add(Shade(a, nn)); c.Add(Shade(b, nn)); c.Add(Shade(cc, nn));
            uv.Add(UV(a, nn)); uv.Add(UV(b, nn)); uv.Add(UV(cc, nn));
            t.Add(i); t.Add(i + 1); t.Add(i + 2);
        }

        Vector3 X(Vector3 p) => M.MultiplyPoint3x4(p);
        Vector3[] X(IList<Vector3> ring) { var o = new Vector3[ring.Count]; for (int i = 0; i < o.Length; i++) o[i] = X(ring[i]); return o; }

        /// <summary>Triangle facing away from the point 'inside'.</summary>
        public void Tri(Vector3 a, Vector3 b, Vector3 cc, Vector3 inside) {
            a = X(a); b = X(b); cc = X(cc); inside = X(inside);
            Raw(a, b, cc, Facing(a, b, cc, inside) < 0f);
        }
        public void Quad(Vector3 a, Vector3 b, Vector3 cc, Vector3 d, Vector3 inside) { Tri(a, b, cc, inside); Tri(a, cc, d, inside); }

        /// <summary>Band between two closed rings (same count, same order); one orientation for the whole band.</summary>
        public void Loft(IList<Vector3> ra, IList<Vector3> rb, Vector3 inside) {
            var a = X(ra); var b = X(rb); inside = X(inside);
            int m = a.Length; float best = -1f; bool flip = false;
            for (int i = 0; i < m; i++) {
                int j = (i + 1) % m;
                float d = ((a[i] + a[j] + b[j] + b[i]) / 4f - inside).sqrMagnitude;
                if (d > best && Vector3.Cross(a[j] - a[i], b[j] - a[i]).sqrMagnitude > 1e-12f) { best = d; flip = Facing(a[i], a[j], b[j], inside) < 0f; }
            }
            for (int i = 0; i < m; i++) {
                int j = (i + 1) % m;
                Raw(a[i], a[j], b[j], flip); Raw(a[i], b[j], b[i], flip);
            }
        }

        /// <summary>Cap: fan from 'centre' over a closed ring; one orientation for the whole cap.</summary>
        public void Fan(IList<Vector3> ring, Vector3 centre, Vector3 inside) {
            var a = X(ring); centre = X(centre); inside = X(inside);
            int m = a.Length; float sum = 0f;
            for (int i = 0; i < m; i++) sum += Facing(centre, a[i], a[(i + 1) % m], inside);
            for (int i = 0; i < m; i++) Raw(centre, a[i], a[(i + 1) % m], sum < 0f);
        }

        /// <summary>Textured quad with explicit UVs and colour; faces 'front' if given.</summary>
        public void QuadUV(Vector3 a, Vector3 b, Vector3 cc, Vector3 d, Vector2 ua, Vector2 ub, Vector2 uc, Vector2 ud, Color col, Vector3? front = null) {
            a = X(a); b = X(b); cc = X(cc); d = X(d);
            var nn = Vector3.Cross(b - a, cc - a).normalized;
            if (front.HasValue && Vector3.Dot(nn, M.MultiplyVector(front.Value)) < 0f) {
                var s = b; b = d; d = s; var su = ub; ub = ud; ud = su; nn = -nn;
            }
            int i = v.Count;
            v.Add(a); v.Add(b); v.Add(cc); v.Add(d);
            for (int k = 0; k < 4; k++) { n.Add(nn); c.Add(col); }
            uv.Add(ua); uv.Add(ub); uv.Add(uc); uv.Add(ud);
            t.Add(i); t.Add(i + 1); t.Add(i + 2); t.Add(i); t.Add(i + 2); t.Add(i + 3);
        }

        public Mesh Build(string name) {
            var m = new Mesh { name = name };
            if (v.Count > 65000) m.indexFormat = IndexFormat.UInt32;
            m.SetVertices(v); m.SetNormals(n); m.SetColors(c); m.SetUVs(0, uv); m.SetTriangles(t, 0);
            m.RecalculateBounds();
            return m;
        }
    }

    static Vector3[] Circle(int n, float rx, float rz, float y, float jit, float phase = 0f) {
        var p = new Vector3[n];
        for (int i = 0; i < n; i++) {
            float a = (i + phase) / n * Mathf.PI * 2f, k = 1f + Rnd(-jit, jit);
            p[i] = new Vector3(Mathf.Sin(a) * rx * k, y, Mathf.Cos(a) * rz * k);
        }
        return p;
    }
    static Vector3 Mid(IList<Vector3> ring) { var s = Vector3.zero; foreach (var p in ring) s += p; return s / ring.Count; }
    static Vector3[] Shift(Vector3[] ring, Vector3 d) => ring.Select(p => p + d).ToArray();

    // chamfered rectangle (stone cross-section); y = y0 + sx * x + sz * z
    static Vector3[] Rect8(float w, float d, float ch, float y0, float sx, float sz, float jit) {
        float hw = w * 0.5f, hd = d * 0.5f;
        var q = new[] {
            new Vector2(-hw + ch, -hd), new Vector2(hw - ch, -hd), new Vector2(hw, -hd + ch), new Vector2(hw, hd - ch),
            new Vector2(hw - ch, hd), new Vector2(-hw + ch, hd), new Vector2(-hw, hd - ch), new Vector2(-hw, -hd + ch) };
        return q.Select(p => { float x = p.x + Rnd(-jit, jit), z = p.y + Rnd(-jit, jit); return new Vector3(x, y0 + sx * x + sz * z, z); }).ToArray();
    }

    // boulder; flat = 0 pointed .. 1 chunky with a flat top
    static void Rock(MB mb, Vector3 at, float w, float d, float h, float yaw, int sides = 6, float flat = 0f) {
        var old = mb.M;
        mb.M = old * Matrix4x4.TRS(at, Quaternion.Euler(0f, yaw, 0f), Vector3.one);
        float top = Mathf.Lerp(0.30f, 0.43f, flat);
        var a = Circle(sides, w * 0.50f, d * 0.50f, 0f, 0.12f);
        var b = Circle(sides, w * 0.54f, d * 0.54f, h * Rnd(0.35f, 0.55f), 0.12f, 0.2f);
        var c = Circle(sides, w * top, d * top, h, 0.18f, 0.4f);
        for (int i = 0; i < c.Length; i++) c[i].y += Rnd(-0.14f, 0.05f) * h * (1f - 0.75f * flat);
        var inside = new Vector3(0f, h * 0.3f, 0f);
        mb.Loft(a, b, inside); mb.Loft(b, c, inside); mb.Fan(c, Mid(c) + Vector3.up * h * 0.04f, inside);
        mb.M = old;
    }

    // low-poly mountain
    static void Peak(MB mb, Vector3 at, float w, float d, float h, float yaw) {
        var old = mb.M;
        mb.M = old * Matrix4x4.TRS(at, Quaternion.Euler(0f, yaw, 0f), Vector3.one);
        const int n = 10;
        var r0 = Circle(n, w * 0.50f, d * 0.50f, 0f, 0.14f);
        var r1 = Circle(n, w * 0.40f, d * 0.40f, h * 0.22f, 0.18f, 0.3f);
        var r2 = Circle(n, w * 0.24f, d * 0.24f, h * 0.55f, 0.25f, 0.6f);
        var r3 = Circle(n, w * 0.10f, d * 0.10f, h * 0.85f, 0.30f, 0.9f);
        for (int i = 0; i < n; i++) { r1[i].y += Rnd(-0.05f, 0.05f) * h; r2[i].y += Rnd(-0.07f, 0.07f) * h; r3[i].y += Rnd(-0.06f, 0.06f) * h; }
        var inside = new Vector3(0f, h * 0.2f, 0f);
        mb.Loft(r0, r1, inside); mb.Loft(r1, r2, inside); mb.Loft(r2, r3, inside);
        mb.Fan(r3, new Vector3(Rnd(-0.04f, 0.04f) * w, h, Rnd(-0.04f, 0.04f) * w), inside);
        mb.M = old;
    }

    static void Plate(MB mb, Vector3 at, float w, float d, float h, float yaw, int sides = 6) {
        var old = mb.M;
        mb.M = old * Matrix4x4.TRS(at, Quaternion.Euler(0f, yaw, 0f), Vector3.one);
        var a = Circle(sides, w * 0.5f, d * 0.5f, 0f, 0.2f);
        var b = a.Select(p => new Vector3(p.x * 0.93f, h, p.z * 0.93f)).ToArray();
        var inside = new Vector3(0f, h * 0.5f, 0f);
        mb.Loft(a, b, inside); mb.Fan(b, Mid(b), inside);
        mb.M = old;
    }

    static void Box(MB mb, Vector3 c, Vector3 size, float jit) {
        var p = new Vector3[8];
        for (int i = 0; i < 8; i++) {
            bool top = (i & 2) != 0;
            p[i] = c + Vector3.Scale(size * 0.5f, new Vector3((i & 1) == 0 ? -1f : 1f, top ? 1f : -1f, (i & 4) == 0 ? -1f : 1f))
                     + new Vector3(Rnd(-jit, jit), top ? Rnd(-jit, jit) : 0f, Rnd(-jit, jit));
        }
        mb.Quad(p[0], p[1], p[3], p[2], c); mb.Quad(p[4], p[5], p[7], p[6], c);
        mb.Quad(p[0], p[2], p[6], p[4], c); mb.Quad(p[1], p[3], p[7], p[5], c);
        mb.Quad(p[2], p[3], p[7], p[6], c); mb.Quad(p[0], p[1], p[5], p[4], c);
    }

    // spike from a base ring to a tip
    static void Cone(MB mb, Vector3 baseC, Vector3 tip, float radius, int sides) {
        var axis = (tip - baseC).normalized;
        var u = Vector3.Cross(axis, Mathf.Abs(axis.y) < 0.9f ? Vector3.up : Vector3.right).normalized;
        var w = Vector3.Cross(axis, u);
        var ring = new Vector3[sides];
        float ph = Rnd(0f, 6.28f);
        for (int i = 0; i < sides; i++) {
            float a = ph + i * Mathf.PI * 2f / sides, k = radius * Rnd(0.8f, 1.15f);
            ring[i] = baseC + (u * Mathf.Cos(a) + w * Mathf.Sin(a)) * k;
        }
        var inside = Vector3.Lerp(baseC, tip, 0.25f);
        mb.Fan(ring, tip, inside);
        mb.Fan(ring, baseC, inside);
    }

    // ------------------------------------------------------------------ assets

    static Texture2D Tex(string file, bool srgb, TextureWrapMode wrapU, TextureWrapMode wrapV, bool alpha = false, int size = 2048,
                         int aniso = 1, bool coverage = false, bool hq = false) {
        string path = Dir + "/" + file;
        var ti = AssetImporter.GetAtPath(path) as TextureImporter;
        if (ti == null) throw new Exception(path + " missing");
        ti.textureType = TextureImporterType.Default;
        ti.sRGBTexture = srgb;
        ti.alphaSource = alpha ? TextureImporterAlphaSource.FromInput : TextureImporterAlphaSource.None;
        ti.alphaIsTransparency = alpha && srgb;
        ti.mipmapEnabled = true;
        ti.maxTextureSize = size;
        ti.wrapModeU = wrapU; ti.wrapModeV = wrapV;
        ti.anisoLevel = aniso;
        ti.filterMode = FilterMode.Trilinear;
        ti.npotScale = TextureImporterNPOTScale.None;
        ti.mipMapsPreserveCoverage = coverage;
        if (coverage) ti.alphaTestReferenceValue = 0.5f;
        ti.textureCompression = hq ? TextureImporterCompression.CompressedHQ : TextureImporterCompression.Compressed;
        ti.SaveAndReimport();
        return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
    }

    static Material Mat(string name, string shader) {
        string path = Dir + "/" + name + ".mat";
        var sh = Shader.Find(shader);
        if (sh == null) throw new Exception("shader not found: " + shader);
        var m = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (m == null) { m = new Material(sh); AssetDatabase.CreateAsset(m, path); }
        else m.shader = sh;
        EditorUtility.SetDirty(m);
        return m;
    }

    static Material ParticleMat(string name, Texture2D tex, bool additive) {
        var m = Mat(name, "Universal Render Pipeline/Particles/Unlit");
        m.SetTexture("_BaseMap", tex);
        m.SetColor("_BaseColor", Color.white);
        m.SetFloat("_Surface", 1f); m.SetFloat("_Blend", additive ? 2f : 0f);
        m.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha); m.SetFloat("_DstBlend", (float)(additive ? BlendMode.One : BlendMode.OneMinusSrcAlpha));
        if (m.HasProperty("_SrcBlendAlpha")) m.SetFloat("_SrcBlendAlpha", (float)BlendMode.One);
        if (m.HasProperty("_DstBlendAlpha")) m.SetFloat("_DstBlendAlpha", (float)(additive ? BlendMode.One : BlendMode.OneMinusSrcAlpha));
        m.SetFloat("_ZWrite", 0f);
        m.SetOverrideTag("RenderType", "Transparent");
        m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        m.DisableKeyword("_ALPHATEST_ON");
        m.renderQueue = (int)RenderQueue.Transparent + (additive ? 20 : 15);
        EditorUtility.SetDirty(m);
        return m;
    }

    static GameObject Node(string name, Transform parent, Vector3 pos, Quaternion rot) {
        var go = new GameObject(name) { layer = layer };
        go.transform.SetParent(parent, false);
        go.transform.localPosition = pos; go.transform.localRotation = rot;
        return go;
    }

    static MeshRenderer Part(string name, Transform parent, Mesh mesh, Material mat, Vector3 pos = default, Quaternion? rot = null) {
        var go = Node(name, parent, pos, rot ?? Quaternion.identity);
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        var r = go.AddComponent<MeshRenderer>();
        r.sharedMaterial = mat;
        r.shadowCastingMode = ShadowCastingMode.Off; r.receiveShadows = false;
        r.lightProbeUsage = LightProbeUsage.Off; r.reflectionProbeUsage = ReflectionProbeUsage.Off;
        return r;
    }

    static ParticleSystem Particles(string name, Transform parent, Vector3 pos, Material mat, int max) {
        var go = Node(name, parent, pos, Quaternion.identity);
        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = ps.main;
        main.duration = 5f; main.loop = true; main.playOnAwake = true; main.prewarm = false;
        main.simulationSpace = ParticleSystemSimulationSpace.Local;
        main.scalingMode = ParticleSystemScalingMode.Hierarchy;
        main.maxParticles = max;
        main.startSpeed = 0f; main.startColor = Color.white; main.gravityModifier = 0f;
        var em = ps.emission; em.enabled = false; em.rateOverTime = 0f;
        var sh = ps.shape; sh.enabled = false;
        var r = go.GetComponent<ParticleSystemRenderer>();
        r.sharedMaterial = mat;
        r.shadowCastingMode = ShadowCastingMode.Off; r.receiveShadows = false;
        r.lightProbeUsage = LightProbeUsage.Off; r.reflectionProbeUsage = ReflectionProbeUsage.Off;
        return ps;
    }

    static Gradient Grad(params (float t, Color c)[] keys) {
        var g = new Gradient();
        g.SetKeys(keys.Select(k => new GradientColorKey(k.c, k.t)).ToArray(), keys.Select(k => new GradientAlphaKey(k.c.a, k.t)).ToArray());
        return g;
    }

    // ------------------------------------------------------------------ meshes

    static Mesh FloorMesh() {
        var mb = new MB { UV = (p, nn) => new Vector2(0.5f + p.x / FloorSpan, 0.5f + p.z / FloorSpan) };
        float rc = FloorApothem / Mathf.Cos(22.5f * Mathf.Deg2Rad);
        for (int k = 0; k < 8; k++)
            mb.Tri(new Vector3(0f, FloorY, 0f), Polar(22.5f + 45f * k, rc, FloorY), Polar(67.5f + 45f * k, rc, FloorY), new Vector3(0f, -1f, 0f));
        return mb.Build("Floor");
    }

    static float Oct(float az) => 1f / Mathf.Cos(Mathf.DeltaAngle(Mathf.Round(az / 45f) * 45f, az) * Mathf.Deg2Rad);
    static float RimR(float az) => 3.0f + 0.10f * Mathf.Sin(3f * az * Mathf.Deg2Rad + 1f) + 0.06f * Mathf.Sin(7f * az * Mathf.Deg2Rad + 2f);
    static bool NearChain(float az, float deg) => Mathf.Abs(Mathf.DeltaAngle(Mathf.Round((az - 22.5f) / 45f) * 45f + 22.5f, az)) < deg;

    // compact rock pedestal of stacked boulders (snow on everything that faces up), anchor rocks, floes, sea stacks, mountains
    static Mesh SetMesh() {
        rng = new System.Random(7);
        float veins = 0.7f; bool mountain = false;
        var mb = new MB();
        mb.Shade = (p, nn) => new Color(mountain ? Smooth(0.2f, 2.4f, p.y - WaterY - 0.9f) : Smooth(0.45f, 0.75f, nn.y),
                                        0.66f + 0.34f * Mathf.Clamp01(nn.y * 0.5f + 0.5f), 0f, veins);

        const int N = 48;
        Vector3[] inner = new Vector3[N], bank = new Vector3[N], apron = new Vector3[N], rim = new Vector3[N], c1 = new Vector3[N], c2 = new Vector3[N], foot = new Vector3[N];
        for (int i = 0; i < N; i++) {
            float az = i * 360f / N, oct = Oct(az), rr = RimR(az);
            inner[i] = Polar(az, 2.30f * oct, -0.012f);
            bank[i] = Polar(az, (WallIn + WallT + 0.02f) * oct, 0.085f + Rnd(-0.02f, 0.045f));          // snow bank against the wall
            apron[i] = Polar(az, 2.56f * oct + Rnd(-0.03f, 0.03f), Rnd(-0.015f, 0.02f));
            rim[i] = Polar(az + Rnd(-1.5f, 1.5f), rr + Rnd(-0.04f, 0.04f), -0.07f + Rnd(-0.03f, 0.02f));
            c1[i] = Polar(az + Rnd(-2f, 2f), rr * Rnd(1.00f, 1.05f), Rnd(-0.52f, -0.36f));
            c2[i] = Polar(az + Rnd(-2f, 2f), rr * Rnd(1.05f, 1.12f), Rnd(-0.95f, -0.78f));
            foot[i] = Polar(az + Rnd(-2f, 2f), rr * Rnd(1.14f, 1.24f), WaterY - 0.2f);
        }
        mb.Loft(inner, bank, new Vector3(0f, -3f, 0f));
        mb.Loft(bank, apron, new Vector3(0f, -3f, 0f));
        mb.Loft(apron, rim, new Vector3(0f, -3f, 0f));
        mb.Loft(rim, c1, new Vector3(0f, -0.4f, 0f));
        mb.Loft(c1, c2, new Vector3(0f, -0.7f, 0f));
        mb.Loft(c2, foot, new Vector3(0f, -0.9f, 0f));

        // three tiers of chunky flat-topped boulders stacked around the rock
        for (int i = 0; i < 22; i++) {
            float az = i * 360f / 22f + Rnd(-5f, 5f), w = Rnd(0.55f, 0.85f);
            Rock(mb, Polar(az, RimR(az) + Rnd(0.02f, 0.12f), -0.56f), w, w * Rnd(0.75f, 1f), Rnd(0.50f, 0.60f), Rnd(0f, 360f), 6 + i % 2, 0.9f);
        }
        for (int i = 0; i < 18; i++) {
            float az = i * 360f / 18f + Rnd(-7f, 7f), w = Rnd(0.70f, 1.00f);
            Rock(mb, Polar(az, RimR(az) + Rnd(0.36f, 0.52f), -1.02f), w, w * Rnd(0.75f, 1f), Rnd(0.45f, 0.60f), Rnd(0f, 360f), 6 + i % 2, 0.85f);
        }
        for (int i = 0; i < 16; i++) {
            float az = i * 360f / 16f + Rnd(-8f, 8f), w = Rnd(0.70f, 1.10f);
            Rock(mb, Polar(az, RimR(az) + Rnd(0.72f, 0.98f), WaterY - 0.25f), w, w * Rnd(0.7f, 1f), Rnd(0.40f, 0.62f), Rnd(0f, 360f), 6 + i % 2, 0.8f);
        }
        // small stones on the ledge around the walls (clear of the pillars and chains)
        for (int i = 0; i < 16; i++) {
            float az = Rnd(0f, 360f);
            if (NearChain(az, 8f)) { i--; continue; }
            float w = Rnd(0.12f, 0.26f);
            Rock(mb, Polar(az, Rnd(2.74f, 2.94f), -0.05f), w, w * Rnd(0.7f, 1.1f), Mathf.Min(0.20f, w * Rnd(0.6f, 0.95f)), Rnd(0f, 360f), 6, 0.4f);
        }
        // anchor rocks of the chains
        for (int k = 0; k < 8; k++)
            Rock(mb, Polar(22.5f + 45f * k, AnchorR + 0.06f, WaterY - 0.25f), Rnd(0.80f, 1.0f), Rnd(0.65f, 0.85f), Rnd(0.70f, 0.78f), Rnd(0f, 360f), 7, 0.25f);
        // sea stacks further out
        for (int i = 0; i < 9; i++) {
            float w = Rnd(1.6f, 4.2f);
            Rock(mb, Polar(Rnd(0f, 360f), Rnd(13f, 34f), WaterY - 0.2f), w, w * Rnd(0.6f, 1f), Rnd(0.9f, 2.6f), Rnd(0f, 360f), 7);
        }
        // fjord mountains around the horizon (the orbit cameras see their feet)
        veins = 0.10f; mountain = true;
        for (int i = 0; i < 16; i++) {
            float w = Rnd(20f, 32f);
            Peak(mb, Polar(i * 22.5f + Rnd(-7f, 7f), Rnd(46f, 64f), WaterY - 0.4f), w, w * Rnd(0.7f, 1f), Rnd(8f, 16f), Rnd(0f, 360f));
        }
        mountain = false;
        // ice floes (snow on top; when the sea turns to lava they become dark crust plates)
        veins = 0.25f;
        for (int i = 0; i < 26; i++) {
            float az = Rnd(0f, 360f), r = Rnd(4.6f, 16f);
            if (r < 6.2f && NearChain(az, 9f)) { i--; continue; }
            float w = Rnd(0.5f, 1.5f) * (1f + r * 0.05f);
            Plate(mb, Polar(az, r, WaterY - 0.03f), w, w * Rnd(0.6f, 1f), Rnd(0.07f, 0.12f), Rnd(0f, 360f), 5 + i % 3);
        }
        return mb.Build("Set");
    }

    // ice crystals growing on the rock (they melt at the change of phase)
    static Mesh IceDecoMesh() {
        rng = new System.Random(17);
        var mb = new MB { Shade = (p, nn) => new Color(0f, 1f, 0f, 0f) };
        void Cluster(Vector3 at, float az, int n, float hmax) {
            Vector3 outward = Polar(az, 1f);
            for (int i = 0; i < n; i++) {
                float h = i == 0 ? hmax : hmax * Rnd(0.35f, 0.75f);
                Vector3 b = at + (i == 0 ? Vector3.zero : new Vector3(Rnd(-1f, 1f), 0f, Rnd(-1f, 1f)) * hmax * 0.30f);
                Vector3 dir = (Vector3.up + outward * Rnd(-0.05f, 0.40f) + new Vector3(Rnd(-0.3f, 0.3f), 0f, Rnd(-0.3f, 0.3f)) * (i == 0 ? 0.4f : 1f)).normalized;
                Cone(mb, b, b + dir * h, h * Rnd(0.15f, 0.20f), 5);
            }
        }
        for (int i = 0; i < 14; i++) {
            float az = 45f * (i % 8) + Rnd(-13f, 13f);
            Cluster(Polar(az, Rnd(2.74f, 2.93f), -0.04f), az, 3 + i % 3, Rnd(0.16f, 0.34f));
        }
        for (int i = 0; i < 10; i++) {
            float az = 45f * (i % 8) + Rnd(-14f, 14f);
            Cluster(Polar(az, RimR(az) + Rnd(0.36f, 0.50f), -0.56f), az, 3 + i % 3, Rnd(0.30f, 0.55f));
        }
        return mb.Build("IceDeco");
    }

    // ---- rune pillars: three designs, same layout (iron band with the chain ring right above the wall top, runes above it)
    sealed class StoneKit {
        public Mesh baseM, topM, bandM, capM, icM, crackM;
        public float w, d, g1, capY;
        public Quaternion capRot;
    }
    const float StoneCh = 0.045f, GlyphTopY = 1.09f;

    static StoneKit StoneKitOf(int variant) {
        rng = new System.Random(11 + variant * 7);
        float w = variant == 0 ? 0.34f : variant == 1 ? 0.37f : 0.31f;
        float d = variant == 0 ? 0.28f : variant == 1 ? 0.31f : 0.27f;
        const float ch = StoneCh;
        var kit = new StoneKit { w = w, d = d, g1 = variant == 2 ? 0.88f : 0.93f };
        float yOff = 0f, hot = 0f; bool mound = false;
        Func<Vector3, Vector3, Color> shade = (p, nn) => new Color(
            mound ? 1f : hot > 0f ? 0f : Smooth(0.50f, 0.80f, nn.y),                 // snow on everything that faces up
            Mathf.Lerp(0.58f, 1f, Mathf.Clamp01((p.y + yOff) / 1.2f)), hot, 0.6f);

        // lower part: plinth, shaft up to the slanted break
        var mb = new MB { Shade = shade };
        var p0 = Rect8(w + 0.07f, d + 0.07f, ch, -0.06f, 0f, 0f, 0.010f);
        var p1 = Rect8(w + 0.06f, d + 0.06f, ch, 0.10f, 0f, 0f, 0.008f);
        var p2 = Rect8(w + 0.005f, d + 0.005f, ch, 0.135f, 0f, 0f, 0.006f);
        var p3 = Rect8(w * 0.97f, d * 0.97f, ch, BandY - 0.03f, 0f, 0f, 0.008f);
        var cut = Rect8(w * 0.95f, d * 0.95f, ch * 0.9f, CutY, CutSx, CutSz, 0.004f);
        var inside = new Vector3(0f, 0.4f, 0f);
        mb.Loft(p0, p1, inside); mb.Loft(p1, p2, inside); mb.Loft(p2, p3, inside); mb.Loft(p3, cut, inside);
        hot = 1f; mb.Fan(cut, Mid(cut), inside); hot = 0f;
        // snow drift at the foot, pushed outwards so it stays out of the arena
        mound = true;
        var m0 = Shift(Circle(9, w * 0.5f + 0.17f, d * 0.5f + 0.15f, -0.03f, 0.10f), new Vector3(0f, 0f, 0.13f));
        var m1 = Shift(Circle(9, w * 0.5f + 0.07f, d * 0.5f + 0.06f, 0.075f, 0.10f, 0.3f), new Vector3(0f, 0f, 0.09f));
        mb.Loft(m0, m1, new Vector3(0f, -0.2f, 0.1f)); mb.Fan(m1, new Vector3(0f, 0.11f, 0.08f), new Vector3(0f, -0.2f, 0.1f));
        mound = false;
        kit.baseM = mb.Build("StoneBase_" + variant);

        // upper part (pivot = the break)
        var rings = new List<Vector3[]> { cut };
        float capRx, capRz, capH, capSx, capSz;
        if (variant == 0) {                 // rune slab with a slanted head
            rings.Add(Rect8(w * 0.93f, d * 0.93f, ch * 0.9f, GlyphTopY, 0f, 0f, 0.004f));
            rings.Add(Rect8(w * 0.86f, d * 0.86f, ch * 0.85f, 1.125f, 0.10f, 0.02f, 0.008f));
            rings.Add(Rect8(w * 0.60f, d * 0.60f, ch * 0.6f, 1.175f, 0.20f, 0.05f, 0.010f));
            kit.capY = 1.135f; capRx = 0.155f; capRz = 0.130f; capH = 0.085f; capSx = 0.14f; capSz = 0.03f;
        } else if (variant == 1) {          // stout pillar with an overhanging capital
            rings.Add(Rect8(w * 0.93f, d * 0.93f, ch * 0.9f, GlyphTopY, 0f, 0f, 0.004f));
            rings.Add(Rect8(w * 1.10f, d * 1.10f, ch, 1.115f, 0f, 0f, 0.006f));
            rings.Add(Rect8(w * 1.12f, d * 1.12f, ch, 1.195f, 0.03f, 0f, 0.008f));
            rings.Add(Rect8(w * 0.80f, d * 0.80f, ch * 0.8f, 1.24f, 0.04f, 0.02f, 0.008f));
            kit.capY = 1.200f; capRx = 0.215f; capRz = 0.185f; capH = 0.100f; capSx = 0.03f; capSz = 0f;
        } else {                            // tall obelisk with a broken tip
            rings.Add(Rect8(w * 0.88f, d * 0.88f, ch * 0.85f, GlyphTopY, 0f, 0f, 0.004f));
            rings.Add(Rect8(w * 0.80f, d * 0.80f, ch * 0.8f, 1.27f, 0.50f, -0.15f, 0.010f));
            kit.capY = 1.262f; capRx = 0.125f; capRz = 0.105f; capH = 0.075f; capSx = 0.34f; capSz = -0.10f;
        }
        kit.capRot = Quaternion.Euler(-Mathf.Atan(capSz) * Mathf.Rad2Deg, 0f, Mathf.Atan(capSx) * Mathf.Rad2Deg);
        mb = new MB { Shade = shade };
        yOff = CutY;
        var down = new Vector3(0f, -CutY, 0f);
        var rl = rings.Select(r => Shift(r, down)).ToList();
        inside = new Vector3(0f, 0.15f, 0f);
        for (int i = 0; i + 1 < rl.Count; i++) mb.Loft(rl[i], rl[i + 1], inside);
        var last = rl[rl.Count - 1];
        mb.Fan(last, Mid(last) + Vector3.up * 0.015f, inside);
        hot = 1f; mb.Fan(rl[0], Mid(rl[0]), inside); hot = 0f;
        kit.topM = mb.Build("StoneTop_" + variant);
        yOff = 0f;

        // iron band with the chain ring on the outer face
        mb = new MB { Shade = (p, nn) => new Color(Smooth(0.6f, 0.9f, nn.y) * 0.9f, 0.75f + 0.25f * Mathf.Clamp01(nn.y + 0.6f), 0.05f, 0f) };
        var b0 = Rect8(w * 0.97f + 0.035f, d * 0.97f + 0.035f, ch, BandY, 0f, 0f, 0f);
        var b1 = Shift(b0, new Vector3(0f, BandH, 0f));
        inside = new Vector3(0f, BandY + BandH * 0.5f, 0f);
        mb.Loft(b0, b1, inside); mb.Fan(b1, Mid(b1), inside); mb.Fan(b0, Mid(b0), inside);
        Box(mb, new Vector3(0f, BandY + BandH * 0.5f, d * 0.5f + 0.03f), new Vector3(0.06f, 0.06f, 0.045f), 0.004f);
        foreach (float side in new[] { -1f, 1f })
            Box(mb, new Vector3(side * w * 0.27f, BandY + BandH * 0.5f, -(d * 0.485f + 0.02f)), new Vector3(0.03f, 0.03f, 0.012f), 0.002f);
        kit.bandM = mb.Build("StoneBand_" + variant);

        // snow cap (pivot = where it sits on the stone)
        mb = new MB { Shade = (p, nn) => new Color(1f, 0.86f + 0.14f * Mathf.Clamp01(nn.y), 0f, 0f) };
        var c0 = Circle(9, capRx * 1.04f, capRz * 1.04f, -0.02f, 0.10f);
        for (int i = 0; i < c0.Length; i++) c0[i].y -= Rnd(0f, 0.03f);
        var c1 = Circle(9, capRx, capRz, capH * 0.45f, 0.07f, 0.3f);
        var c2 = Circle(9, capRx * 0.55f, capRz * 0.55f, capH * 0.88f, 0.10f, 0.6f);
        inside = new Vector3(0f, 0.01f, 0f);
        mb.Loft(c0, c1, inside); mb.Loft(c1, c2, inside); mb.Fan(c2, new Vector3(0.01f, capH, 0f), inside); mb.Fan(c0, Mid(c0), inside);
        kit.capM = mb.Build("StoneSnowCap_" + variant);

        // icicles hanging from the band (pivot = band bottom); only where the walls leave room
        mb = new MB { Shade = (p, nn) => new Color(0f, 1f, 0f, 0f) };
        float fzo = d * 0.485f + 0.02f, fxo = w * 0.485f + 0.02f;
        var spots = new[] { new Vector3(-0.11f, 0f, fzo), new Vector3(-0.04f, 0f, fzo), new Vector3(0.03f, 0f, fzo), new Vector3(0.10f, 0f, fzo),
                            new Vector3(-fxo, 0f, 0.03f), new Vector3(-fxo, 0f, 0.10f), new Vector3(fxo, 0f, 0.04f), new Vector3(fxo, 0f, 0.11f) };
        foreach (var s in spots) Cone(mb, s, s + new Vector3(Rnd(-0.008f, 0.008f), -Rnd(0.05f, 0.16f), Rnd(-0.008f, 0.008f)), Rnd(0.013f, 0.022f), 5);
        kit.icM = mb.Build("StoneIcicles_" + variant);

        // crack decal around the break (4 faces)
        mb = new MB();
        const float dh = 0.05f;
        float Yc(float x, float z) => CutY + CutSx * x + CutSz * z;
        void Face(Vector3 a, Vector3 b, Vector3 front) {
            mb.QuadUV(a + Vector3.down * dh, a + Vector3.up * dh, b + Vector3.up * dh, b + Vector3.down * dh,
                      new Vector2(0f, 0.25f), new Vector2(0f, 0.85f), new Vector2(1f, 0.85f), new Vector2(1f, 0.25f), Color.white, front);
        }
        float fx = w * 0.475f + 0.004f, fz = d * 0.475f + 0.004f, wx = fx - ch, wz = fz - ch;
        Face(new Vector3(-wx, Yc(-wx, -fz), -fz), new Vector3(wx, Yc(wx, -fz), -fz), Vector3.back);
        Face(new Vector3(wx, Yc(wx, fz), fz), new Vector3(-wx, Yc(-wx, fz), fz), Vector3.forward);
        Face(new Vector3(-fx, Yc(-fx, wz), wz), new Vector3(-fx, Yc(-fx, -wz), -wz), Vector3.left);
        Face(new Vector3(fx, Yc(fx, -wz), -wz), new Vector3(fx, Yc(fx, wz), wz), Vector3.right);
        kit.crackM = mb.Build("StoneCrack_" + variant);
        return kit;
    }

    // rune glyph on the inner + outer face of the upper part: atlas cell k (4 x 2, row 0 = top of the image)
    static Mesh GlyphMesh(StoneKit kit, int k) {
        var mb = new MB();
        float u0 = (k % 4) / 4f, u1 = u0 + 0.25f, v1 = 1f - (k / 4) * 0.5f, v0 = v1 - 0.5f;
        float gw = Mathf.Min(0.092f, kit.w * kit.g1 * 0.5f - StoneCh - 0.002f);
        const float ya = 0.885f, yb = 1.07f;
        float Z(float y) => Mathf.Lerp(kit.d * 0.475f, kit.d * kit.g1 * 0.5f, (y - CutY) / (GlyphTopY - CutY)) + 0.006f;
        float gy0 = ya - CutY, gy1 = yb - CutY, z0 = Z(ya), z1 = Z(yb);
        mb.QuadUV(new Vector3(-gw, gy0, -z0), new Vector3(-gw, gy1, -z1), new Vector3(gw, gy1, -z1), new Vector3(gw, gy0, -z0),
                  new Vector2(u0, v0), new Vector2(u0, v1), new Vector2(u1, v1), new Vector2(u1, v0), Color.white, Vector3.back);
        mb.QuadUV(new Vector3(gw, gy0, z0), new Vector3(gw, gy1, z1), new Vector3(-gw, gy1, z1), new Vector3(-gw, gy0, z0),
                  new Vector2(u0, v0), new Vector2(u0, v1), new Vector2(u1, v1), new Vector2(u1, v0), Color.white, Vector3.forward);
        return mb.Build("Glyph_" + k);
    }

    // one continuous hewn slab per side of the octagon: inner face on the real wall face (z = 0), mitred ends, rounded top.
    // molten = the low glowing slab that stands there in phase 2.
    static Mesh WallMesh(int seed, bool molten) {
        rng = new System.Random(seed);
        float H = molten ? MagmaH : WallH;
        Vector2[] prof = molten
            ? new[] { new Vector2(0.006f, 0f), new Vector2(0.004f, 0.62f), new Vector2(0.030f, 0.90f), new Vector2(0.075f, 1f), new Vector2(0.120f, 0.96f),
                      new Vector2(0.158f, 0.74f), new Vector2(WallT + 0.01f, 0.40f), new Vector2(WallT + 0.03f, 0f) }
            : new[] { new Vector2(0.004f, 0f), new Vector2(0f, 0.80f), new Vector2(0.022f, 0.93f), new Vector2(0.060f, 1f), new Vector2(0.115f, 1f),
                      new Vector2(0.150f, 0.92f), new Vector2(WallT, 0.76f), new Vector2(WallT + 0.012f, 0f) };
        const int N = 8; int m = prof.Length;
        var pts = new Vector3[N + 1, m];
        var ts = new float[N + 1];
        for (int i = 0; i <= N; i++) {
            bool end = i == 0 || i == N;
            float t = ts[i] = Mathf.Lerp(-1f, 1f, i / (float)N) + (end ? 0f : Rnd(-0.035f, 0.035f));
            float hk = 1f + (end ? 0f : Rnd(-0.035f, 0.035f) * (molten ? 2.4f : 1f));
            for (int p = 0; p < m; p++) {
                float z = prof[p].x, y = prof[p].y * H;
                if (!end && p > 0 && p < m - 1) {
                    y *= hk;
                    if (p >= 2) z += Rnd(-0.007f, 0.007f); else z += Rnd(0f, 0.005f);       // the inner face never leans into the arena
                }
                pts[i, p] = new Vector3(t * (WallIn + z) * Tan225, y, z);
            }
        }
        bool drift = false;
        var mb = new MB();
        mb.Shade = (p, nn) => {
            if (molten) return new Color(Mathf.Clamp01(0.20f + 0.65f * Smooth(0.2f, 0.9f, nn.y) + (p.z > 0.1f ? 0.20f : 0f)), 0.7f + 0.3f * Mathf.Clamp01(p.y / H), 0f, 0f);
            if (drift) return new Color(1f, 0.62f + 0.38f * Mathf.Clamp01(nn.y), 0f, 0f);
            return new Color(p.y > H * 0.7f ? Smooth(0.35f, 0.80f, nn.y) : 0f, 0.74f + 0.26f * Mathf.Clamp01(p.y / H), 0f, 0f);
        };
        for (int i = 0; i < N; i++) {
            var inside = new Vector3((pts[i, 0].x + pts[i + 1, 0].x) * 0.5f, H * 0.35f, WallT * 0.5f);
            for (int p = 0; p < m - 1; p++) mb.Quad(pts[i, p], pts[i + 1, p], pts[i + 1, p + 1], pts[i, p + 1], inside);
        }
        foreach (int i in new[] { 0, N }) {         // end faces (inside the pillars)
            var ring = Enumerable.Range(0, m).Select(p => pts[i, p]).ToArray();
            mb.Fan(ring, Mid(ring), new Vector3(0f, H * 0.4f, WallT * 0.5f));
        }
        if (!molten) {
            // frozen drips on the outer face
            for (int i = 0; i < 11; i++) {
                float x = Rnd(-0.80f, 0.80f), len = Rnd(0.06f, 0.20f);
                var b = new Vector3(x, H * Rnd(0.74f, 0.80f), WallT + 0.004f);
                Cone(mb, b, b + new Vector3(Rnd(-0.006f, 0.006f), -len, 0.006f), Rnd(0.012f, 0.022f), 5);
            }
            // (no snow on the inner foot: nothing of the wall may stand on the drivable floor)
        }
        return mb.Build((molten ? "MagmaWall_" : "IceWall_") + seed);
    }

    // two sheets of flames standing on the molten slab (vertex colour R = sheet index)
    static Mesh FireMesh() {
        var mb = new MB();
        float h = FireH - FireBase;
        int sheet = 0;
        foreach (float z in new[] { 0.045f, 0.125f }) {
            float hw = (WallIn + z) * Tan225;
            mb.QuadUV(new Vector3(-hw, 0f, z), new Vector3(-hw, h, z), new Vector3(hw, h, z), new Vector3(hw, 0f, z),
                      new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(2f * hw, 1f), new Vector2(2f * hw, 0f), new Color(sheet, 1f, 1f, 1f));
            sheet++;
        }
        return mb.Build("FireWall");
    }

    // chain from the ring on the pillar (s = 0) down to its anchor rock in the sea (s = 1), in the radial plane (y, z = radius)
    static Vector3 ChainPoint(float s) => new Vector3(0f, ChainY + (AnchorY - ChainY) * s - 4f * ChainSag * s * (1f - s), ChainR + (AnchorR - ChainR) * s);

    // rigid piece 'seg' of the chain; pivot = its upper end
    static Mesh ChainMesh(int seg, ref float arc) {
        rng = new System.Random(30 + seg);
        var mb = new MB();
        const int n = 8; const float w = 0.032f, tile = 0.26f;
        float s0 = seg / (float)ChainSegs, s1 = (seg + 1f) / ChainSegs;
        Vector3 origin = ChainPoint(s0);
        var pts = new Vector3[n + 1];
        for (int i = 0; i <= n; i++) pts[i] = ChainPoint(Mathf.Lerp(s0, s1, i / (float)n)) - origin;
        for (int i = 0; i < n; i++) {
            Vector3 a = pts[i], b = pts[i + 1];
            Vector3 ta = (pts[Mathf.Min(i + 1, n)] - pts[Mathf.Max(i - 1, 0)]).normalized, tb = (pts[Mathf.Min(i + 2, n)] - pts[i]).normalized;
            Vector3 ua = Vector3.Cross(ta, Vector3.right).normalized * w, ub = Vector3.Cross(tb, Vector3.right).normalized * w, side = Vector3.right * w;
            float u0 = arc / tile, u1 = (arc + (b - a).magnitude) / tile;
            float hot = Rnd(0.45f, 1f);
            mb.QuadUV(a - ua, a + ua, b + ub, b - ub, new Vector2(u0, 0f), new Vector2(u0, 1f), new Vector2(u1, 1f), new Vector2(u1, 0f), new Color(0f, 1f, hot, 1f));
            mb.QuadUV(a - side, a + side, b + side, b - side, new Vector2(u0 + 0.5f, 0f), new Vector2(u0 + 0.5f, 1f), new Vector2(u1 + 0.5f, 1f), new Vector2(u1 + 0.5f, 0f), new Color(0f, 0.78f, hot, 1f));
            arc += (b - a).magnitude;
        }
        return mb.Build("Chain_" + seg);
    }

    static Mesh SkyMesh() {
        var mb = new MB();
        const int U = 32, V = 16; const float r = 90f;
        Vector3 P(int u, int v) {
            float az = u * Mathf.PI * 2f / U, el = (v / (float)V - 0.5f) * Mathf.PI;
            return new Vector3(Mathf.Sin(az) * Mathf.Cos(el), Mathf.Sin(el), Mathf.Cos(az) * Mathf.Cos(el)) * r;
        }
        for (int v = 0; v < V; v++)
            for (int u = 0; u < U; u++)
                mb.Quad(P(u, v), P(u + 1, v), P(u + 1, v + 1), P(u, v + 1), Vector3.zero);
        return mb.Build("Sky");
    }

    static Mesh WaterMesh() {
        var mb = new MB { UV = (p, nn) => new Vector2(p.x, p.z) };
        const int n = 48; const float r = 82f;
        for (int i = 0; i < n; i++)
            mb.Tri(new Vector3(0f, WaterY, 0f), Polar(i * 360f / n, r, WaterY), Polar((i + 1) * 360f / n, r, WaterY), new Vector3(0f, -10f, 0f));
        return mb.Build("Water");
    }

    // heat shimmer: a funnel over the sea and a tall shell behind it; every camera sits inside. UV.y: 0 inner edge .. 1 top
    static Mesh HazeMesh() {
        const float r0 = 3.3f, r1 = 7.5f, y0 = WaterY + 0.15f, y1 = WaterY + 0.85f, yTop = 4.6f;
        var mb = new MB();
        mb.UV = (p, nn) => {
            float r = new Vector2(p.x, p.z).magnitude;
            float v = r < r1 - 0.01f ? 0.30f * Mathf.InverseLerp(r0, r1, r) : 0.30f + 0.70f * Mathf.InverseLerp(y1, yTop, p.y);
            return new Vector2(Mathf.Atan2(p.x, p.z) / (Mathf.PI * 2f) + 0.5f, v);
        };
        const int n = 40;
        float[] rr = { r0, 5.2f, r1, r1, r1 }, yy = { y0, Mathf.Lerp(y0, y1, 0.45f), y1, 1.6f, yTop };
        for (int i = 0; i < n; i++) {
            float a = i * 360f / n, b = (i + 1) * 360f / n;
            for (int j = 0; j + 1 < rr.Length; j++)
                mb.Quad(Polar(a, rr[j], yy[j]), Polar(b, rr[j], yy[j]), Polar(b, rr[j + 1], yy[j + 1]), Polar(a, rr[j + 1], yy[j + 1]), new Vector3(0f, 30f, 0f));
        }
        return mb.Build("Haze");
    }

    // trap, phase 1: a cluster of icicles growing out of a small snow mound
    static Mesh TrapIcicleMesh() {
        rng = new System.Random(21);
        float snow = 1f;
        var mb = new MB { Shade = (p, nn) => new Color(snow, 0.85f + 0.15f * Mathf.Clamp01(p.y / 0.25f), 0f, 0f) };
        var m0 = Circle(8, 0.135f, 0.135f, 0f, 0.12f);
        var m1 = Circle(8, 0.085f, 0.085f, 0.028f, 0.12f, 0.4f);
        var inside = new Vector3(0f, -0.05f, 0f);
        mb.Loft(m0, m1, inside); mb.Fan(m1, new Vector3(0f, 0.036f, 0f), inside);
        snow = 0f;
        Cone(mb, new Vector3(0.005f, 0.01f, 0f), new Vector3(0.012f, 0.285f, -0.008f), 0.042f, 5);
        for (int i = 0; i < 7; i++) {
            float a = i * 51.4f + Rnd(-12f, 12f), r = Rnd(0.050f, 0.085f), h = Rnd(0.11f, 0.20f);
            Vector3 b = Polar(a, r, 0.008f), tip = Polar(a, r + h * Rnd(0.10f, 0.32f), h);
            Cone(mb, b, tip, Rnd(0.022f, 0.034f), 5);
        }
        return mb.Build("TrapIcicles");
    }

    // trap, phase 2: a small volcano with a glowing crater and lava running down its sides
    static Mesh VolcanoMesh() {
        rng = new System.Random(22);
        float hot = 0f;
        var mb = new MB { Shade = (p, nn) => {
            float streak = Mathf.Pow(Mathf.Max(0f, Mathf.Sin(Mathf.Atan2(p.x, p.z) * 3f + 1f)), 5f) * Smooth(0.01f, 0.15f, p.y) * 0.85f;
            return new Color(0f, 0.62f + 0.38f * Mathf.Clamp01(p.y / 0.16f), Mathf.Max(hot, Mathf.Max(streak, Smooth(0.12f, 0.17f, p.y) * 0.5f)), 1f);
        } };
        var r0 = Circle(10, 0.150f, 0.150f, 0f, 0.10f);
        var r1 = Circle(10, 0.116f, 0.116f, 0.050f, 0.12f, 0.3f);
        var r2 = Circle(10, 0.078f, 0.078f, 0.115f, 0.12f, 0.6f);
        var r3 = Circle(10, 0.050f, 0.050f, 0.170f, 0.10f, 0.9f);
        var r4 = Circle(10, 0.030f, 0.030f, 0.132f, 0.05f, 0.9f);
        var inside = new Vector3(0f, 0.02f, 0f);
        mb.Loft(r0, r1, inside); mb.Loft(r1, r2, inside); mb.Loft(r2, r3, inside);
        hot = 1f;
        var below = new Vector3(0f, -0.25f, 0f);
        mb.Loft(r3, r4, below); mb.Fan(r4, new Vector3(0f, 0.122f, 0f), below);
        return mb.Build("TrapVolcano");
    }

    // bonus: heart (upright in the XY plane, centred on its own origin). Vertex R = frost on the upper lobes, B = smoulder at the tip
    static Mesh HeartMesh() {
        const int n = 22; const float size = 0.15f;
        var o = new Vector3[n];
        for (int i = 0; i < n; i++) {
            float t = i * Mathf.PI * 2f / n;
            float x = 16f * Mathf.Pow(Mathf.Sin(t), 3f);
            float y = 13f * Mathf.Cos(t) - 5f * Mathf.Cos(2f * t) - 2f * Mathf.Cos(3f * t) - Mathf.Cos(4f * t);
            o[i] = new Vector3(x / 32f, (y + 2.5f) / 32f, 0f) * size;
        }
        Vector3[] Layer(float k, float z) => o.Select(p => new Vector3(p.x * k, p.y * k + (1f - k) * 0.006f, z)).ToArray();
        float Jit(Vector3 p) { float s = Mathf.Sin(p.x * 931f + p.y * 517f + p.z * 713f) * 43758.5453f; return s - Mathf.Floor(s); }
        var mb = new MB { Shade = (p, nn) => {
            float py = p.y / size;
            float frost = Mathf.Clamp01(Smooth(-0.05f, 0.45f, py) * 0.20f + (Jit(p) - 0.5f) * 0.10f + Mathf.Max(0f, nn.y) * 0.06f - 0.02f);
            return new Color(frost, 0.68f + 0.32f * Smooth(-0.45f, 0.30f, py), Smooth(-0.12f, -0.42f, py), 0f);
        } };
        var inside = new Vector3(0f, -0.012f, 0f);
        var L = new[] { Layer(0.50f, -0.040f), Layer(0.84f, -0.026f), Layer(1f, 0f), Layer(0.84f, 0.026f), Layer(0.50f, 0.040f) };
        for (int i = 0; i + 1 < L.Length; i++) mb.Loft(L[i], L[i + 1], inside);
        mb.Fan(L[4], new Vector3(0f, 0.004f, 0.047f), inside); mb.Fan(L[0], new Vector3(0f, 0.004f, -0.047f), inside);
        return mb.Build("Heart");
    }

    // hewn block of clear ice around the frozen heart, snow on top
    static Mesh IceBlockMesh() {
        rng = new System.Random(23);
        var mb = new MB { Shade = (p, nn) => new Color(0f, 0.8f + 0.2f * Mathf.Clamp01(p.y / 0.2f), 0f, 0f) };
        var a = Rect8(0.205f, 0.165f, 0.030f, 0f, 0f, 0f, 0.006f);
        var b = Rect8(0.215f, 0.172f, 0.034f, 0.055f, 0f, 0f, 0.008f);
        var c = Rect8(0.200f, 0.160f, 0.036f, 0.215f, 0.06f, 0.03f, 0.008f);
        var e = Rect8(0.140f, 0.110f, 0.030f, 0.250f, 0.10f, 0.04f, 0.008f);
        var inside = new Vector3(0f, 0.1f, 0f);
        mb.Loft(a, b, inside); mb.Loft(b, c, inside); mb.Loft(c, e, inside); mb.Fan(e, Mid(e) + Vector3.up * 0.006f, inside);
        return mb.Build("HeartIce");
    }

    static Mesh ShardMesh() {
        var mb = new MB { Shade = (p, nn) => Color.white };
        Vector3 a = new Vector3(-0.5f, -0.3f, -0.3f), b = new Vector3(0.5f, -0.3f, -0.2f), c = new Vector3(0f, -0.3f, 0.45f), d = new Vector3(0.05f, 0.45f, 0f);
        mb.Tri(a, b, c, Vector3.zero); mb.Tri(a, b, d, Vector3.zero); mb.Tri(b, c, d, Vector3.zero); mb.Tri(c, a, d, Vector3.zero);
        return mb.Build("Shard");
    }

    // ------------------------------------------------------------------ build the set prefab

    public static bool Build() {
        layer = LayerMask.NameToLayer("TournamentView");
        if (layer < 0) throw new Exception("layer TournamentView not found");
        var rep = TextureWrapMode.Repeat; var cl = TextureWrapMode.Clamp;
        var tIce = Tex("Floor_Ice.png", true, cl, cl, aniso: 8, hq: true);
        var tLava = Tex("Floor_Lava.png", true, cl, cl, aniso: 8, hq: true);
        var tData = Tex("Floor_Data.png", false, cl, cl, aniso: 4, hq: true);
        var tNoise = Tex("Noise.png", false, rep, rep, size: 512, hq: true);
        var tRunes = Tex("Runes.png", false, cl, cl, size: 1024, hq: true);
        var tCrack = Tex("Crack.png", false, cl, cl, size: 256, hq: true);
        var tChain = Tex("Chain.png", true, rep, cl, alpha: true, size: 256, aniso: 4, coverage: true);
        var tMount = Tex("Mountains.png", true, rep, cl, alpha: true, size: 4096, hq: true);
        var tDot = Tex("Dot.png", true, cl, cl, alpha: true, size: 64);

        // ---- materials
        var nearStone = new Vector4(1.10f, 1.45f, 0f, 0f);       // pillars dissolve when a rotating camera flies right past them
        var mFloor = Mat("Arena_Floor", "Fenrir/ArenaFloor");
        mFloor.SetTexture("_IceTex", tIce); mFloor.SetTexture("_LavaTex", tLava); mFloor.SetTexture("_DataTex", tData); mFloor.SetTexture("_NoiseTex", tNoise);
        var mRock = Mat("Arena_Rock", "Fenrir/ArenaProp"); mRock.SetTexture("_NoiseTex", tNoise);
        var mStone = Mat("Arena_Stone", "Fenrir/ArenaProp"); mStone.SetTexture("_NoiseTex", tNoise); mStone.SetVector("_Near", nearStone);
        mStone.SetColor("_RockA", new Color(0.47f, 0.52f, 0.60f)); mStone.SetColor("_RockB", new Color(0.15f, 0.19f, 0.27f));
        var mIron = Mat("Arena_Iron", "Fenrir/ArenaProp"); mIron.SetTexture("_NoiseTex", tNoise); mIron.SetVector("_Near", nearStone);
        mIron.SetColor("_RockA", new Color(0.40f, 0.25f, 0.17f)); mIron.SetColor("_RockB", new Color(0.13f, 0.08f, 0.07f));
        mIron.SetColor("_CharA", new Color(0.22f, 0.11f, 0.07f)); mIron.SetColor("_CharB", new Color(0.05f, 0.025f, 0.02f));
        // heart: frozen = pale icy red under white frost; burning = pure red, smouldering only at the tip
        var mHeart = Mat("Arena_Heart", "Fenrir/ArenaProp"); mHeart.SetTexture("_NoiseTex", tNoise);
        mHeart.SetColor("_RockA", new Color(0.86f, 0.40f, 0.50f)); mHeart.SetColor("_RockB", new Color(0.46f, 0.24f, 0.46f));
        mHeart.SetColor("_SnowA", new Color(0.88f, 0.95f, 1.00f)); mHeart.SetColor("_SnowB", new Color(0.56f, 0.74f, 0.94f));
        mHeart.SetColor("_CharA", new Color(1.00f, 0.07f, 0.05f)); mHeart.SetColor("_CharB", new Color(0.50f, 0.00f, 0.03f));
        mHeart.SetColor("_HotCol", new Color(1.0f, 0.32f, 0.03f));
        mHeart.SetColor("_RimCold", new Color(0.55f, 0.78f, 1.00f)); mHeart.SetColor("_RimHot", new Color(0.90f, 0.12f, 0.05f));
        var mIce = Mat("Arena_Ice", "Fenrir/ArenaIce"); mIce.SetTexture("_NoiseTex", tNoise); mIce.SetVector("_Near", new Vector4(0.9f, 1.3f, 0f, 0f));
        var mIceWall = Mat("Arena_IceWall", "Fenrir/ArenaIce"); mIceWall.SetTexture("_NoiseTex", tNoise);
        mIceWall.SetColor("_Deep", new Color(0.26f, 0.58f, 0.84f)); mIceWall.SetColor("_Light", new Color(0.80f, 0.95f, 1.00f));
        mIceWall.SetFloat("_Alpha", 0.42f); mIceWall.SetFloat("_ViewFade", 0.50f); mIceWall.SetVector("_Near", new Vector4(0.8f, 1.7f, 0f, 0f));
        var mIceClear = Mat("Arena_IceClear", "Fenrir/ArenaIce"); mIceClear.SetTexture("_NoiseTex", tNoise); mIceClear.SetFloat("_Alpha", 0.26f);
        var mMagma = Mat("Arena_Magma", "Fenrir/ArenaMagma"); mMagma.SetTexture("_NoiseTex", tNoise);
        var mFire = Mat("Arena_Fire", "Fenrir/ArenaFire"); mFire.SetTexture("_NoiseTex", tNoise); mFire.SetFloat("_Width", 2f * WallIn * Tan225);
        mFire.SetFloat("_ViewFade", 0.12f); mFire.SetFloat("_Tall", 1.45f); mFire.SetVector("_Near", new Vector4(0.9f, 1.9f, 0f, 0f));
        mFire.SetColor("_ColA", new Color(1.0f, 0.90f, 0.46f)); mFire.SetColor("_ColB", new Color(1.0f, 0.47f, 0.05f)); mFire.SetColor("_ColC", new Color(0.78f, 0.10f, 0.02f));
        var mGlyph = Mat("Arena_Glyph", "Fenrir/ArenaGlow"); mGlyph.SetTexture("_MainTex", tRunes); mGlyph.SetVector("_Near", nearStone);
        var mCrack = Mat("Arena_Crack", "Fenrir/ArenaGlow"); mCrack.SetTexture("_MainTex", tCrack); mCrack.SetFloat("_Dark", 0.9f); mCrack.SetVector("_Near", nearStone);
        var mChain = Mat("Arena_Chain", "Fenrir/ArenaChain"); mChain.SetTexture("_MainTex", tChain);
        var mSky = Mat("Arena_Sky", "Fenrir/ArenaSky"); mSky.SetTexture("_NoiseTex", tNoise); mSky.SetTexture("_MountTex", tMount);
        var mWater = Mat("Arena_Water", "Fenrir/ArenaWater"); mWater.SetTexture("_NoiseTex", tNoise); mWater.SetFloat("_Far", 60f);
        var mHaze = Mat("Arena_Haze", "Fenrir/ArenaHaze"); mHaze.SetTexture("_NoiseTex", tNoise);
        var mFlake = ParticleMat("Arena_Snowflake", tDot, false);
        var mPuff = ParticleMat("Arena_Puff", tDot, false);
        var mEmber = ParticleMat("Arena_Ember", tDot, true);
        var mShard = ParticleMat("Arena_Shard", null, false);
        var mFlame = AssetDatabase.LoadAssetAtPath<Material>(FlameMatPath) ?? mEmber;

        // ---- meshes (sub-assets of one file)
        var meshes = new List<Mesh>();
        Mesh Keep(Mesh m) { meshes.Add(m); return m; }
        var floorM = Keep(FloorMesh());
        var setM = Keep(SetMesh());
        var decoM = Keep(IceDecoMesh());
        var kits = new StoneKit[3];
        for (int v = 0; v < 3; v++) {
            var kit = kits[v] = StoneKitOf(v);
            Keep(kit.baseM); Keep(kit.topM); Keep(kit.bandM); Keep(kit.capM); Keep(kit.icM); Keep(kit.crackM);
        }
        var glyphM = new Mesh[8];
        for (int k = 0; k < 8; k++) glyphM[k] = Keep(GlyphMesh(kits[k % 3], k));
        var wallM = new[] { Keep(WallMesh(41, false)), Keep(WallMesh(42, false)), Keep(WallMesh(43, false)) };
        var magmaM = new[] { Keep(WallMesh(51, true)), Keep(WallMesh(52, true)), Keep(WallMesh(53, true)) };
        var fireM = Keep(FireMesh());
        var chainM = new Mesh[ChainSegs];
        float arc = 0f;
        for (int s = 0; s < ChainSegs; s++) chainM[s] = Keep(ChainMesh(s, ref arc));
        var skyM = Keep(SkyMesh());
        var waterM = Keep(WaterMesh());
        var hazeM = Keep(HazeMesh());
        var trapIceM = Keep(TrapIcicleMesh());
        var volcanoM = Keep(VolcanoMesh());
        var heartM = Keep(HeartMesh());
        var iceBlockM = Keep(IceBlockMesh());
        var shardM = Keep(ShardMesh());
        AssetDatabase.DeleteAsset(MeshPath);
        AssetDatabase.CreateAsset(meshes[0], MeshPath);
        for (int i = 1; i < meshes.Count; i++) AssetDatabase.AddObjectToAsset(meshes[i], MeshPath);
        AssetDatabase.SaveAssets();

        // ---- hierarchy
        rng = new System.Random(5);
        var root = new GameObject(SkinName) { layer = layer };
        try {
            var tr = root.transform;
            var d = root.AddComponent<FenrirArenaDriver>();
            d.sky = Part("Sky", tr, skyM, mSky);
            d.water = Part("Water", tr, waterM, mWater);
            d.floor = Part("Floor", tr, floorM, mFloor);
            d.heatProps = new Renderer[] { Part("Island", tr, setM, mRock) };
            d.iceDeco = new Renderer[] { Part("IceDeco", tr, decoM, mIce) };
            d.haze = Part("Haze", tr, hazeM, mHaze);
            d.haze.enabled = false;
            d.waterY = WaterY; d.chainSegs = ChainSegs;

            d.stoneProps = new Renderer[24]; d.stoneTops = new Transform[8]; d.snowCaps = new Transform[8]; d.icicles = new Transform[8];
            d.glyphs = new Renderer[8]; d.cracks = new Renderer[8]; d.chainParts = new Transform[8 * ChainSegs]; d.chains = new Renderer[8 * ChainSegs];
            for (int k = 0; k < 8; k++) {
                float az = 22.5f + 45f * k;
                var kit = kits[k % 3];
                var stone = Node("Stone_" + k, tr, Polar(az, StoneR), Quaternion.Euler(0f, az + Rnd(-3f, 3f), 0f)).transform;
                d.stoneProps[k * 3] = Part("Base", stone, kit.baseM, mStone);
                d.stoneProps[k * 3 + 2] = Part("Band", stone, kit.bandM, mIron);
                d.icicles[k] = Part("Icicles", stone, kit.icM, mIce, new Vector3(0f, BandY, 0f)).transform;
                d.cracks[k] = Part("Crack", stone, kit.crackM, mCrack);
                d.cracks[k].enabled = false;
                var pivot = Node("TopPivot", stone, new Vector3(0f, CutY, 0f), Quaternion.identity).transform;
                var top = Part("Top", pivot, kit.topM, mStone);
                d.stoneProps[k * 3 + 1] = top;
                d.stoneTops[k] = top.transform;
                d.snowCaps[k] = Part("SnowCap", top.transform, kit.capM, mStone, new Vector3(0f, kit.capY - CutY, 0f), kit.capRot * Quaternion.Euler(0f, 180f * (k % 2), 0f)).transform;
                d.glyphs[k] = Part("Glyph", top.transform, glyphM[k], mGlyph);

                for (int s = 0; s < ChainSegs; s++) {
                    Vector3 o = ChainPoint(s / (float)ChainSegs);
                    var seg = Node($"Chain_{k}_{s}", tr, Polar(az, o.z, o.y), Quaternion.Euler(0f, az, 0f)).transform;
                    var link = Part("Swing", seg, chainM[s], mChain);
                    d.chainParts[k * ChainSegs + s] = link.transform; d.chains[k * ChainSegs + s] = link;
                }
            }

            d.iceWalls = new Renderer[8]; d.fireWalls = new Renderer[8]; d.magmaWalls = new Renderer[8]; d.fireScale = new float[8];
            for (int j = 0; j < 8; j++) {
                float az = 45f * j;
                bool nearCam = j >= 3 && j <= 5;        // between the main cameras and the fight
                d.iceWalls[j] = Part("IceWall_" + j, tr, wallM[j % 3], mIceWall, Polar(az, WallIn, 0.004f), Quaternion.Euler(0f, az, 0f));
                var magma = Part("MagmaWall_" + j, tr, magmaM[j % 3], mMagma, Polar(az, WallIn, 0.004f), Quaternion.Euler(0f, az, 0f));
                magma.enabled = false;
                d.magmaWalls[j] = magma;
                var fire = Part("FireWall_" + j, tr, fireM, mFire, Polar(az, WallIn, FireBase), Quaternion.Euler(0f, az, 0f));
                fire.transform.localScale = new Vector3(1f, nearCam ? 0.85f : 1f, 1f);
                fire.enabled = false;
                d.fireWalls[j] = fire; d.fireScale[j] = 1f;       // the shader fades walls that stand in front of the camera
            }

            // ---- particles (all at the set origin, local simulation space)
            d.snow = Particles("Snow", tr, Vector3.zero, mFlake, 1800);
            {
                var main = d.snow.main;
                main.prewarm = true;
                main.startLifetime = new ParticleSystem.MinMaxCurve(4.5f, 6f);
                main.startSize = new ParticleSystem.MinMaxCurve(0.020f, 0.055f);
                main.startColor = new Color(1f, 1f, 1f, 0.9f);
                var em = d.snow.emission; em.enabled = true; em.rateOverTime = 210f;
                var sh = d.snow.shape; sh.enabled = true; sh.shapeType = ParticleSystemShapeType.Box; sh.position = new Vector3(0f, 3.4f, 0f); sh.scale = new Vector3(9f, 0.1f, 9f);
                var vel = d.snow.velocityOverLifetime; vel.enabled = true; vel.space = ParticleSystemSimulationSpace.Local;
                vel.x = new ParticleSystem.MinMaxCurve(0.05f, 0.30f); vel.y = new ParticleSystem.MinMaxCurve(-0.80f, -0.55f); vel.z = new ParticleSystem.MinMaxCurve(-0.10f, 0.10f);
                var col = d.snow.colorOverLifetime; col.enabled = true;
                col.color = Grad((0f, new Color(1f, 1f, 1f, 0f)), (0.1f, Color.white), (0.85f, Color.white), (1f, new Color(1f, 1f, 1f, 0f)));
            }
            d.embers = Particles("Embers", tr, Vector3.zero, mEmber, 900);
            {
                var main = d.embers.main;
                main.startLifetime = new ParticleSystem.MinMaxCurve(2f, 4f);
                main.startSize = new ParticleSystem.MinMaxCurve(0.02f, 0.05f);
                main.startColor = new ParticleSystem.MinMaxGradient(new Color(1f, 0.75f, 0.2f, 1f), new Color(1f, 0.35f, 0.08f, 1f));
                var em = d.embers.emission; em.enabled = false; em.rateOverTime = 60f;
                var sh = d.embers.shape; sh.enabled = true; sh.shapeType = ParticleSystemShapeType.Circle; sh.radius = 4.9f; sh.radiusThickness = 0.28f;      // over the lava sea
                sh.rotation = new Vector3(-90f, 0f, 0f); sh.position = new Vector3(0f, WaterY + 0.2f, 0f);
                var vel = d.embers.velocityOverLifetime; vel.enabled = true; vel.space = ParticleSystemSimulationSpace.Local;
                vel.x = new ParticleSystem.MinMaxCurve(-0.15f, 0.15f); vel.y = new ParticleSystem.MinMaxCurve(0.55f, 1.30f); vel.z = new ParticleSystem.MinMaxCurve(-0.15f, 0.15f);
                var col = d.embers.colorOverLifetime; col.enabled = true;
                col.color = Grad((0f, Color.white), (0.6f, new Color(1f, 0.6f, 0.4f, 0.9f)), (1f, new Color(0.6f, 0.1f, 0.05f, 0f)));
            }
            d.debris = Particles("Debris", tr, Vector3.zero, mShard, 700);
            {
                var main = d.debris.main;
                main.startRotation3D = true; main.gravityModifier = 1.5f;
                var pr = d.debris.GetComponent<ParticleSystemRenderer>();
                pr.renderMode = ParticleSystemRenderMode.Mesh; pr.mesh = shardM; pr.alignment = ParticleSystemRenderSpace.Local;
                var sol = d.debris.sizeOverLifetime; sol.enabled = true;
                sol.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, 1f), new Keyframe(0.75f, 1f), new Keyframe(1f, 0f)));
            }
            d.puff = Particles("Puff", tr, Vector3.zero, mPuff, 400);
            {
                var main = d.puff.main; main.gravityModifier = -0.03f;
                var sol = d.puff.sizeOverLifetime; sol.enabled = true;
                sol.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, 0.5f), new Keyframe(1f, 1.9f)));
                var col = d.puff.colorOverLifetime; col.enabled = true;
                col.color = Grad((0f, new Color(1f, 1f, 1f, 0f)), (0.12f, Color.white), (1f, new Color(1f, 1f, 1f, 0f)));
                var lim = d.puff.limitVelocityOverLifetime; lim.enabled = true; lim.dampen = 0.08f; lim.limit = 0.15f;
            }

            // ---- trap looks (icicles -> volcano) and bonus looks (frozen heart -> burning heart)
            int nt = TrapXZ.Length, np = PadXZ.Length;
            d.trapFx = new Transform[nt]; d.trapIcicles = new Transform[nt]; d.trapVolcano = new Transform[nt]; d.trapVolcanoR = new Renderer[nt];
            d.trapErupt = new ParticleSystem[nt]; d.trapSmoke = new ParticleSystem[nt];
            for (int i = 0; i < nt; i++) {
                var t = Node("TrapLook_" + i, tr, new Vector3(TrapXZ[i].x, FloorY, TrapXZ[i].y), Quaternion.Euler(0f, 40f + 150f * i, 0f)).transform;
                d.trapFx[i] = t;
                d.trapIcicles[i] = Part("Icicles", t, trapIceM, mIce).transform;
                var vol = Part("Volcano", t, volcanoM, mRock);
                d.trapVolcano[i] = vol.transform; d.trapVolcanoR[i] = vol;
                // lava blobs thrown out of the crater: stretched along their flight, arcing back down
                var ps = Particles("Erupt", t, new Vector3(0f, 0.15f, 0f), mEmber, 140);
                {
                    var main = ps.main;
                    main.startLifetime = new ParticleSystem.MinMaxCurve(0.55f, 1.0f);
                    main.startSpeed = new ParticleSystem.MinMaxCurve(1.3f, 2.5f);
                    main.startSize = new ParticleSystem.MinMaxCurve(0.030f, 0.070f);
                    main.startColor = new ParticleSystem.MinMaxGradient(new Color(1f, 0.92f, 0.45f, 1f), new Color(1f, 0.50f, 0.10f, 1f));
                    main.gravityModifier = 0.55f;
                    var em = ps.emission; em.rateOverTime = 46f;
                    var sh = ps.shape; sh.enabled = true; sh.shapeType = ParticleSystemShapeType.Cone; sh.angle = 23f; sh.radius = 0.02f; sh.rotation = new Vector3(-90f, 0f, 0f);
                    var col = ps.colorOverLifetime; col.enabled = true;
                    col.color = Grad((0f, Color.white), (0.45f, new Color(1f, 0.62f, 0.25f, 1f)), (0.8f, new Color(0.9f, 0.22f, 0.06f, 0.9f)), (1f, new Color(0.4f, 0.05f, 0.02f, 0f)));
                    var sol = ps.sizeOverLifetime; sol.enabled = true;
                    sol.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, 1f), new Keyframe(0.6f, 0.85f), new Keyframe(1f, 0.35f)));
                    var pr = ps.GetComponent<ParticleSystemRenderer>();
                    pr.renderMode = ParticleSystemRenderMode.Stretch; pr.velocityScale = 0.055f; pr.lengthScale = 1.4f;
                }
                d.trapErupt[i] = ps;
                var smoke = Particles("Smoke", t, new Vector3(0f, 0.17f, 0f), mPuff, 50);
                {
                    var main = smoke.main;
                    main.startLifetime = new ParticleSystem.MinMaxCurve(1.0f, 1.6f);
                    main.startSpeed = new ParticleSystem.MinMaxCurve(0.35f, 0.60f);
                    main.startSize = new ParticleSystem.MinMaxCurve(0.09f, 0.17f);
                    main.startColor = new ParticleSystem.MinMaxGradient(new Color(0.13f, 0.09f, 0.08f, 0.55f), new Color(0.24f, 0.13f, 0.10f, 0.45f));
                    main.startRotation = new ParticleSystem.MinMaxCurve(0f, 6.28f);
                    var em = smoke.emission; em.rateOverTime = 10f;
                    var sh = smoke.shape; sh.enabled = true; sh.shapeType = ParticleSystemShapeType.Cone; sh.angle = 12f; sh.radius = 0.02f; sh.rotation = new Vector3(-90f, 0f, 0f);
                    var col = smoke.colorOverLifetime; col.enabled = true;
                    col.color = Grad((0f, new Color(1f, 0.6f, 0.3f, 0f)), (0.15f, Color.white), (1f, new Color(1f, 1f, 1f, 0f)));
                    var sol = smoke.sizeOverLifetime; sol.enabled = true;
                    sol.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, 0.5f), new Keyframe(1f, 2.3f)));
                }
                d.trapSmoke[i] = smoke;
            }
            d.padFx = new Transform[np]; d.padHeart = new Transform[np]; d.padHeartR = new Renderer[np]; d.padIceR = new Renderer[np]; d.padFlame = new ParticleSystem[np];
            for (int i = 0; i < np; i++) {
                var t = Node("BonusLook_" + i, tr, new Vector3(PadXZ[i].x, FloorY, PadXZ[i].y), Quaternion.identity).transform;
                d.padFx[i] = t;
                var tilt = Node("HeartTilt", t, new Vector3(0f, 0.125f, 0f), Quaternion.Euler(16f, 0f, 0f)).transform;
                var heart = Part("Heart", tilt, heartM, mHeart);
                d.padHeart[i] = heart.transform; d.padHeartR[i] = heart;
                d.padIceR[i] = Part("Ice", t, iceBlockM, mIceClear, Vector3.zero, Quaternion.Euler(0f, 8f - 16f * i, 0f));
                // a few small flames around the tip: the heart itself has to stay red and readable
                var ps = Particles("Flame", t, new Vector3(0f, 0.035f, 0f), mFlame, 40);
                var main = ps.main;
                main.startLifetime = new ParticleSystem.MinMaxCurve(0.30f, 0.48f);
                main.startSpeed = new ParticleSystem.MinMaxCurve(0.22f, 0.40f);
                main.startSize = new ParticleSystem.MinMaxCurve(0.045f, 0.080f);
                main.startRotation = new ParticleSystem.MinMaxCurve(-0.4f, 0.4f);
                var em = ps.emission; em.rateOverTime = 13f;
                var sh = ps.shape; sh.enabled = true; sh.shapeType = ParticleSystemShapeType.Cone; sh.angle = 4f; sh.radius = 0.055f; sh.radiusThickness = 0.25f; sh.rotation = new Vector3(-90f, 0f, 0f);
                var col = ps.colorOverLifetime; col.enabled = true;
                col.color = Grad((0f, new Color(1f, 0.80f, 0.40f, 0f)), (0.15f, new Color(1f, 0.70f, 0.30f, 0.75f)), (0.6f, new Color(1f, 0.30f, 0.06f, 0.5f)), (1f, new Color(0.4f, 0.04f, 0f, 0f)));
                var sol = ps.sizeOverLifetime; sol.enabled = true;
                sol.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, 0.6f), new Keyframe(0.3f, 1f), new Keyframe(1f, 0.3f)));
                d.padFlame[i] = ps;
            }

            d.Preview(-1f);     // saved in its phase-1 pose
            foreach (var c in root.GetComponentsInChildren<Collider>(true)) Object.DestroyImmediate(c);
            foreach (var t in root.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = layer;
            PrefabUtility.SaveAsPrefabAsset(root, SkinPath, out bool ok);
            int rend = root.GetComponentsInChildren<Renderer>(true).Length;
            int tris = meshes.Sum(m => m.triangles.Length / 3);
            Log($"saved {SkinPath}: {ok}; {rend} renderers, {meshes.Count} meshes ({tris} triangles as assets), scripts: {string.Join(", ", root.GetComponentsInChildren<MonoBehaviour>(true).Select(m => m.GetType().Name).Distinct())}");
            return ok;
        } finally {
            Object.DestroyImmediate(root);
            AssetDatabase.SaveAssets();
        }
    }

    // ------------------------------------------------------------------ attach / detach / check

    static void Backup() {
        string dir = "Logs/FenrirArenaBackup";
        Directory.CreateDirectory(dir);
        string to = $"{dir}/OurHomeArena_{DateTime.Now:yyyyMMdd_HHmmss}.prefab";
        File.Copy(HomePath, to, true);
        Log("backup: " + to);
    }

    static void SetYaw(GameObject root, float yaw) {
        var view = root.GetComponent("ArenaViewAngle");
        if (view == null) { Log("!! ArenaViewAngle not found on the arena root"); return; }
        var so = new SerializedObject(view);
        var p = so.FindProperty("Yaw");
        if (p == null) { Log("!! ArenaViewAngle.Yaw not found"); return; }
        Log($"ArenaViewAngle.Yaw {p.floatValue} -> {yaw}");
        p.floatValue = yaw;
        so.ApplyModifiedPropertiesWithoutUndo();
    }

    static int StockLook(GameObject root, Transform skin, bool visible) {
        int n = 0;
        foreach (var r in root.GetComponentsInChildren<MeshRenderer>(true)) {
            if (skin != null && r.transform.IsChildOf(skin)) continue;
            if (!BasicLook.Contains(r.name) && r.name != "SpectatorView") continue;
            r.enabled = visible; n++;
        }
        return n;
    }

    public static bool Attach() {
        var skin = AssetDatabase.LoadAssetAtPath<GameObject>(SkinPath);
        if (skin == null) throw new Exception(SkinPath + " missing — run '1. Build Fenrir arena set' first");
        if (AssetDatabase.LoadAssetAtPath<GameObject>(HomePath) == null) throw new Exception(HomePath + " missing");
        Backup();
        var root = PrefabUtility.LoadPrefabContents(HomePath);
        try {
            var old = root.transform.Find(SkinName);
            if (old != null) Object.DestroyImmediate(old.gameObject);
            var inst = (GameObject)PrefabUtility.InstantiatePrefab(skin, root.transform);
            inst.name = SkinName;
            inst.transform.localPosition = Vector3.zero;
            inst.transform.localRotation = Quaternion.Euler(0f, SkinYaw, 0f);
            inst.transform.localScale = Vector3.one;
            int hidden = StockLook(root, inst.transform, false);
            SetYaw(root, SkinYaw);
            PrefabUtility.SaveAsPrefabAsset(root, HomePath, out bool ok);
            Log($"attached {SkinName} to {HomePath}: {ok}; stock renderers switched off: {hidden}");
            return ok;
        } finally { PrefabUtility.UnloadPrefabContents(root); }
    }

    public static bool Detach() {
        if (AssetDatabase.LoadAssetAtPath<GameObject>(HomePath) == null) throw new Exception(HomePath + " missing");
        Backup();
        var root = PrefabUtility.LoadPrefabContents(HomePath);
        try {
            var old = root.transform.Find(SkinName);
            if (old != null) Object.DestroyImmediate(old.gameObject);
            int shown = StockLook(root, null, true);
            SetYaw(root, StockYaw);
            PrefabUtility.SaveAsPrefabAsset(root, HomePath, out bool ok);
            Log($"detached: {ok}; stock renderers switched on: {shown}");
            return ok;
        } finally { PrefabUtility.UnloadPrefabContents(root); }
    }

    public static bool Check() {
        var rules = AssetDatabase.LoadAssetAtPath<ValidationRules>(RulesPath);
        AssetDatabase.ImportAsset(HomePath, ImportAssetOptions.ForceSynchronousImport);
        var arena = AssetDatabase.LoadAssetAtPath<GameObject>(HomePath);
        var f = Turnaj.TeamValidation.ArenaCheck(arena, rules);
        int err = f.Count(x => x.Severity == Severity.Error), warn = f.Count(x => x.Severity == Severity.Warning);
        Log($"ArenaCheck {HomePath}: {err} errors, {warn} warnings");
        foreach (var x in f.Where(x => x.Severity != Severity.Info)) Log($"  {x.Severity} {x.Rule}: {x.Message} [{x.Path}]");
        var light = Turnaj.TeamValidation.CheckArena(arena, "OurTeam");
        Log($"CheckArena (tournament spawn check): {light.Count} problems {string.Join("; ", light)}");
        var skin = arena.transform.Find(SkinName);
        if (skin != null) {
            int cols = skin.GetComponentsInChildren<Collider>(true).Length;
            int wrong = skin.GetComponentsInChildren<Transform>(true).Count(t => t.gameObject.layer != LayerMask.NameToLayer("TournamentView"));
            Log($"set: {cols} colliders, {wrong} objects off the TournamentView layer, {skin.GetComponentsInChildren<Renderer>(true).Length} renderers");
            if (cols > 0 || wrong > 0) return false;
        }
        return err == 0 && light.Count == 0;
    }
}

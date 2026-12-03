// FenrirArenaDriver — VISUAL ONLY (README: "Add looks, music, sounds, effects or NPCs as you like"; fancy models on the
// TournamentView layer are free as long as they have no colliders).
//
// Sits on the decorative set of our home arena (layer TournamentView: never seen by the robot cameras, no colliders) and
// plays the change of scenery that matches the Fenrir skin:
//
//   phase 1 "Bound"     : frozen fjord, ice walls, rune stones glowing cold, chains taut
//   our HP bar <= 70 %  : the runes flare up one after another, the stones crack, the chains snap and fall into the sea,
//                         lava runs through the carved channels of the floor, the ice walls burst and molten walls with
//                         flames rise in their place
//   phase 2 "Unleashed" : burning sky, lava sea, fire walls, heat shimmer — until the round ends
//   new round (OnRoundBegin) or HP back to full -> phase 1 again
//
// It also dresses the trap and bonus cubes (the cubes themselves, their triggers, damage and healing belong to
// ArenaTacticalSystem and are not touched): a trap looks like a cluster of icicles (phase 1) / a small erupting volcano
// (phase 2), a bonus like a heart frozen in a block of ice (phase 1) / a burning heart (phase 2).
//
//   READS  : RobotAgent.weightedAverageHealth and Rigidbody.isKinematic of the robots standing in this arena (read only),
//            TournamentManager events OnRoundBegin / OnFightStarted (works without a manager too),
//            ArenaTacticalSystem events TrapFired / BonusTaken and the position of the trap / bonus cubes (read only).
//   WRITES : material properties (MaterialPropertyBlock), particle systems and transforms of ITS OWN decorative children.
//
// It never touches physics, HP, rewards, observations, colliders, robots, traps or bonuses, and it never creates a
// GameObject at run time.

using UnityEngine;

[DisallowMultipleComponent]
public sealed class FenrirArenaDriver : MonoBehaviour {
    [Header("Wiring (filled in by the builder)")]
    public Renderer floor;
    public Renderer water, sky;
    public Renderer[] heatProps;        // cliffs, boulders, anchor rocks, floes
    public Renderer[] iceWalls;         // 8
    public Renderer[] fireWalls;        // 8
    public float[] fireScale;           // 8, brightness of each fire wall (walls between the cameras and the fight are dimmer)
    public Renderer[] stoneProps;       // 3 per stone: base, top, iron band
    public Transform[] stoneTops;       // 8, rest pose = identity
    public Transform[] snowCaps;        // 8
    public Transform[] icicles;         // 8
    public Renderer[] glyphs;           // 8
    public Renderer[] cracks;           // 8
    public Transform[] chainParts;      // chainSegs per stone, from the stone outwards; rest pose = identity, local +Z = outwards
    public Renderer[] chains;           // chainSegs per stone
    public int chainSegs = 4;
    public float waterY = -1.2f;        // local height of the sea: the broken chains sink below it
    public Renderer[] magmaWalls;       // 8, molten wall under each wall of fire (rest scale = 1)
    public Renderer[] iceDeco;          // ice that melts away at the change (crystals, icicles on the rock)
    public Renderer haze;               // heat shimmer shell; needs the URP opaque texture, stays off without it
    public ParticleSystem snow, embers, debris, puff;

    [Header("Trap / bonus looks (own children; the real cubes are found by name under the arena root)")]
    public string[] trapNames = { "Trap_Gate_A", "Trap_Gate_B" };
    public string[] padNames = { "Bonus_Left", "Bonus_Right" };
    public Transform[] trapFx;          // root of the look of trap i
    public Transform[] trapIcicles;     // rest pose = identity
    public Transform[] trapVolcano;     // rest pose = identity
    public Renderer[] trapVolcanoR;
    public ParticleSystem[] trapErupt;
    public ParticleSystem[] trapSmoke;
    public Transform[] padFx;           // root of the look of bonus i
    public Transform[] padHeart;        // rest pose = identity
    public Renderer[] padHeartR;
    public Renderer[] padIceR;
    public ParticleSystem[] padFlame;

    [Header("Trigger (HP as shown on the bar: 0 = dead, 1 = full)")]
    [Range(0f, 1f)] public float unleashAtHp = 0.70f;
    [Range(0f, 1f)] public float rebindAtHp = 0.90f;
    public float deathHealth = 0.2f;
    public float robotSearchRadius = 5f;
    public string skinName = "FenrirSkin";      // the robot carrying a child with this name is "ours"

    [Header("Colours")]
    [ColorUsage(false, true)] public Color coldGlow = new Color(0.35f, 0.80f, 1.00f);
    [ColorUsage(false, true)] public Color hotGlow = new Color(1.00f, 0.42f, 0.06f);

    // ---- timeline (seconds after the trigger)
    const float FlareStep = 0.08f;                       // rune k flares at FlareStep * k
    const float BreakStart = 0.55f, BreakStep = 0.085f;  // stone k cracks
    const float SnapDelay = 0.10f;                       // its chain snaps
    const float SegStep = 0.05f, FallG = 4.2f, FallV = 0.3f;   // chain segment s lets go SegStep * s later and falls
    const float DecoMelt = 1.00f;                        // ice crystals on the rock melt
    const float LavaStart = 0.55f, LavaTime = 1.90f;     // floor channels fill with lava
    const float WallStart = 1.15f, WallStep = 0.09f;     // ice wall j bursts
    const float FireDelay = 0.08f, FireRise = 0.60f;     // its fire wall rises
    const float HeatStart = 0.90f, HeatEnd = 3.10f;      // sky, sea and cliffs
    const float SnowStop = 0.90f, EmberStart = 1.30f;
    const float TrapMelt = 1.25f, TrapRise = 1.45f;      // icicles melt, the volcano grows
    const float PadBurst = 1.55f;                        // the ice around the heart bursts

    static readonly int ProgressId = Shader.PropertyToID("_Progress");
    static readonly int GlowId = Shader.PropertyToID("_Glow");
    static readonly int HeatId = Shader.PropertyToID("_Heat");
    static readonly int FlashId = Shader.PropertyToID("_Flash");
    static readonly int FadeId = Shader.PropertyToID("_Fade");
    static readonly int RiseId = Shader.PropertyToID("_Rise");
    static readonly int IntensityId = Shader.PropertyToID("_Intensity");
    static readonly int ColorId = Shader.PropertyToID("_Color");

    MaterialPropertyBlock block;
    Turnaj.TournamentManager manager;
    RobotAgent ours;
    Rigidbody oursBody;
    bool anyRobot;
    float tau = -1f, prevTau = -1f;     // < 0 = phase 1
    float pulse, nextSearch;
    ArenaTacticalSystem tactics;
    Transform[] trapCubes, padCubes;
    float[] trapHitAt, padTakenAt, padShown;
    const float Never = -1000f;

    /// <summary>Seconds since the scenery started to change; negative in phase 1.</summary>
    public float PhaseTime => tau;

    void OnEnable() {
        manager = FindAnyObjectByType<Turnaj.TournamentManager>();
        if (manager != null) {
            manager.OnRoundBegin.AddListener(ResetArena);
            manager.OnFightStarted.AddListener(Pulse);
        }
        BindCubes();
        ResetArena();
    }

    // The real trap / bonus cubes: looked up by name next to us, read only. Our looks are moved onto them once.
    void BindCubes() {
        Transform arena = transform.parent != null ? transform.parent : transform;
        trapCubes = Find(arena, trapNames, trapFx);
        padCubes = Find(arena, padNames, padFx);
        trapHitAt = Fill(trapFx != null ? trapFx.Length : 0, Never);
        padTakenAt = Fill(padFx != null ? padFx.Length : 0, Never);
        padShown = Fill(padFx != null ? padFx.Length : 0, 1f);
        tactics = arena.GetComponentInParent<ArenaTacticalSystem>();
        if (tactics != null) { tactics.TrapFired += OnTrapFired; tactics.BonusTaken += OnBonusTaken; }
    }

    static float[] Fill(int n, float v) { var a = new float[n]; for (int i = 0; i < n; i++) a[i] = v; return a; }

    Transform[] Find(Transform arena, string[] names, Transform[] looks) {
        int n = looks != null ? looks.Length : 0;
        var found = new Transform[n];
        for (int i = 0; i < n; i++) {
            if (names == null || i >= names.Length || looks[i] == null) continue;
            found[i] = arena.Find(names[i]);
            if (found[i] == null) continue;
            Vector3 p = transform.InverseTransformPoint(found[i].position);
            looks[i].localPosition = new Vector3(p.x, looks[i].localPosition.y, p.z);
        }
        return found;
    }

    static int IndexOf(string[] names, string name) {
        if (names != null) for (int i = 0; i < names.Length; i++) if (names[i] == name) return i;
        return -1;
    }

    void OnTrapFired(RobotAgent robot, string trap, float damage) {
        int i = IndexOf(trapNames, trap);
        if (i < 0 || trapHitAt == null || i >= trapHitAt.Length || trapFx[i] == null) return;
        trapHitAt[i] = Time.time;
        TrapFx(Local(trapFx[i].position), tau >= TrapRise);
    }

    void OnBonusTaken(RobotAgent robot, string pad, float gained) {
        int i = IndexOf(padNames, pad);
        if (i < 0 || padTakenAt == null || i >= padTakenAt.Length || padFx[i] == null) return;
        padTakenAt[i] = Time.time;
        PadFx(Local(padFx[i].position), tau >= PadBurst);
    }

    void OnDisable() {
        if (manager != null) {
            manager.OnRoundBegin.RemoveListener(ResetArena);
            manager.OnFightStarted.RemoveListener(Pulse);
        }
        if (tactics != null) { tactics.TrapFired -= OnTrapFired; tactics.BonusTaken -= OnBonusTaken; tactics = null; }
    }

    /// <summary>Back to phase 1 (new round).</summary>
    public void ResetArena() {
        tau = prevTau = -1f;
        pulse = 0f;
        if (trapHitAt != null) for (int i = 0; i < trapHitAt.Length; i++) trapHitAt[i] = Never;
        if (padTakenAt != null) for (int i = 0; i < padTakenAt.Length; i++) padTakenAt[i] = Never;
        if (trapErupt != null) foreach (var ps in trapErupt) Emission(ps, false);
        if (trapSmoke != null) foreach (var ps in trapSmoke) Emission(ps, false);
        if (padFlame != null) foreach (var ps in padFlame) Emission(ps, false);
        Emission(snow, true);
        Emission(embers, false);
        if (Application.isPlaying) {
            if (embers != null) embers.Clear();
            if (snow != null && !snow.isPlaying) snow.Play();
        }
        Apply(tau, Application.isPlaying ? Time.time : 0f);
    }

    /// <summary>Cold flash of the runes and channels when the fight starts.</summary>
    public void Pulse() { if (tau < 0f) pulse = 1f; }

    /// <summary>Start the change of scenery now.</summary>
    public void Unleash() { if (tau < 0f) { tau = 0f; prevTau = -1f; } }

    /// <summary>Editor / preview: show the set as it looks t seconds after the trigger (t &lt; 0 = phase 1). No particles.</summary>
    public void Preview(float t) { tau = prevTau = t; Apply(t, Mathf.Max(t, 0f)); }

    void Update() {
        float dt = Time.deltaTime;
        if (dt <= 0f) return;
        float now = Time.time;
        if (now >= nextSearch) { nextSearch = now + 0.5f; FindRobot(); }

        if (anyRobot) {
            float hp = BarHp();
            if (tau < 0f) { if (!Frozen() && hp <= unleashAtHp) Unleash(); }
            else if (hp >= rebindAtHp) ResetArena();
        }

        if (tau >= 0f) tau += dt;
        pulse = Mathf.MoveTowards(pulse, 0f, dt / 1.2f);
        // a bonus look follows its cube: gone while the cube is taken / parked below the floor
        if (padShown != null)
            for (int i = 0; i < padShown.Length; i++) {
                bool there = padCubes == null || padCubes[i] == null || padCubes[i].localPosition.y > -1f;
                bool taken = now - padTakenAt[i] < 0.3f;
                padShown[i] = Mathf.MoveTowards(padShown[i], there && !taken ? 1f : 0f, dt / 0.22f);
            }
        Apply(tau, now);
        if (tau >= 0f) Events(prevTau, tau);
        prevTau = tau;
    }

    // ------------------------------------------------------------------ robots (read only)

    void FindRobot() {
        ours = null; oursBody = null; anyRobot = false;
        RobotAgent fallback = null;
        float best = float.MaxValue;
        foreach (var a in FindObjectsByType<RobotAgent>(FindObjectsSortMode.None)) {
            if (a == null || !a.isActiveAndEnabled) continue;
            if ((a.transform.position - transform.position).sqrMagnitude > robotSearchRadius * robotSearchRadius) continue;
            anyRobot = true;
            if (HasSkin(a.transform)) { ours = a; break; }
            if (a.weightedAverageHealth < best) { best = a.weightedAverageHealth; fallback = a; }   // no skin anywhere: the weaker robot
        }
        if (ours == null) ours = fallback;
        if (ours != null) oursBody = ours.GetComponent<Rigidbody>();
    }

    bool HasSkin(Transform root) {
        foreach (var t in root.GetComponentsInChildren<Transform>(true))
            if (t.name == skinName) return true;
        return false;
    }

    float BarHp() {
        if (ours == null) return 1f;
        return Mathf.Clamp01((ours.weightedAverageHealth - deathHealth) / Mathf.Max(0.01f, 1f - deathHealth));
    }

    bool Frozen() => oursBody == null || oursBody.isKinematic;

    // ------------------------------------------------------------------ the look at time t (stateless)

    static float S(float a, float b, float x) { float k = Mathf.Clamp01((x - a) / (b - a)); return k * k * (3f - 2f * k); }
    static float Hash(int i) { float s = Mathf.Sin(i * 12.9898f + 4.137f) * 43758.5453f; return s - Mathf.Floor(s); }

    // no lambdas here: this runs for ~60 renderers every frame and must not allocate
    MaterialPropertyBlock Begin() {
        if (block == null) block = new MaterialPropertyBlock();
        block.Clear();
        return block;
    }

    void SetFloat(Renderer r, int id, float value) {
        if (r == null) return;
        var b = Begin(); b.SetFloat(id, value); r.SetPropertyBlock(b);
    }

    void SetFloats(Renderer r, int idA, float a, int idB, float bValue) {
        if (r == null) return;
        var b = Begin(); b.SetFloat(idA, a); b.SetFloat(idB, bValue); r.SetPropertyBlock(b);
    }

    void SetFloatColor(Renderer r, int idF, float f, int idC, Color c) {
        if (r == null) return;
        var b = Begin(); b.SetFloat(idF, f); b.SetColor(idC, c); r.SetPropertyBlock(b);
    }

    void Apply(float t, float now) {
        bool bound = t < 0f;
        float tt = Mathf.Max(t, 0f);

        // ---- floor
        float progress = bound ? 0f : Mathf.Clamp01((tt - LavaStart) / LavaTime);
        float flare = bound ? 0f : 0.6f * S(0f, 0.5f, tt) * (1f - S(0.6f, 1.4f, tt));
        SetFloats(floor, ProgressId, progress, GlowId, flare + 0.5f * pulse);

        // ---- surroundings
        float heat = bound ? 0f : S(HeatStart, HeatEnd, tt);
        SetFloat(sky, HeatId, heat);
        SetFloat(water, HeatId, heat);
        if (heatProps != null)
            foreach (var r in heatProps) SetFloatColor(r, HeatId, heat, FlashId, Color.clear);

        // ---- rune stones and chains
        int n = stoneTops != null ? stoneTops.Length : 0;
        for (int k = 0; k < n; k++) {
            float tb = BreakStart + BreakStep * k;
            float u = bound ? -1f : tt - tb;
            bool broken = u >= 0f;
            float stoneHeat = broken ? S(0f, 1.4f, u) : 0f;
            Color flash = broken
                ? new Color(1.0f, 0.70f, 0.40f) * (0.9f * Mathf.Exp(-u * 9f))
                : (bound ? Color.clear : new Color(0.12f, 0.32f, 0.48f) * (0.6f * S(tb - 0.45f, tb, tt)));
            for (int i = 0; i < 3; i++) {
                int idx = k * 3 + i;
                if (stoneProps != null && idx < stoneProps.Length)
                    SetFloatColor(stoneProps[idx], HeatId, stoneHeat, FlashId, flash);
            }

            var top = stoneTops[k];
            if (top != null) {
                float hop = 0f, tilt = 0f;
                if (broken) {
                    if (u < 0.32f) hop = Mathf.Sin(Mathf.PI * u / 0.32f);
                    else if (u < 0.50f) hop = 0.22f * Mathf.Sin(Mathf.PI * (u - 0.32f) / 0.18f);
                    tilt = S(0f, 0.30f, u);
                }
                float ax = (Hash(k * 5 + 1) - 0.5f) * 11f, az = (Hash(k * 5 + 2) - 0.5f) * 11f, ay = (Hash(k * 5 + 3) - 0.5f) * 16f;
                top.localRotation = Quaternion.Euler(ax * tilt, ay * tilt, az * tilt);
                top.localPosition = new Vector3((Hash(k * 5 + 4) - 0.5f) * 0.03f * tilt, 0.075f * hop + 0.014f * tilt, (Hash(k * 5 + 5) - 0.5f) * 0.03f * tilt);
            }
            if (snowCaps != null && k < snowCaps.Length && snowCaps[k] != null)
                snowCaps[k].localScale = Vector3.one * Mathf.Max(0.0001f, broken ? 1f - S(0f, 0.22f, u) : 1f);
            if (icicles != null && k < icicles.Length && icicles[k] != null)
                icicles[k].localScale = new Vector3(1f, Mathf.Max(0.0001f, broken ? 1f - S(0.05f, 0.55f, u) : 1f), 1f);

            if (glyphs != null && k < glyphs.Length) {
                float intensity; Color c;
                if (!broken) {
                    c = coldGlow;
                    intensity = 1.0f + 0.22f * Mathf.Sin(now * 1.7f + k * 0.9f) + 1.5f * pulse;
                    if (!bound) intensity += 3.0f * S(FlareStep * k, FlareStep * k + 0.25f, tt);
                } else {
                    c = hotGlow;
                    float on = S(0.12f, 0.55f, u);
                    intensity = on * (1.35f + 0.25f * Mathf.Sin(now * 9f + k * 1.7f)) + 2.2f * on * Mathf.Exp(-Mathf.Max(u - 0.3f, 0f) * 4f);
                }
                SetFloatColor(glyphs[k], IntensityId, intensity, ColorId, c);
            }
            if (cracks != null && k < cracks.Length && cracks[k] != null) {
                cracks[k].enabled = broken;
                float ci = broken ? S(0f, 0.2f, u) * (0.62f + 0.14f * Mathf.Sin(now * 7f + k * 2.3f)) : 0f;
                SetFloatColor(cracks[k], IntensityId, ci, ColorId, hotGlow);
            }

            // the chain glows up, snaps at the stone and falls into the sea segment by segment
            float v = bound ? -1f : tt - tb - SnapDelay;
            float chainHeat = bound ? 0f : S(tb + SnapDelay - 0.50f, tb + SnapDelay + 0.05f, tt);
            for (int sIdx = 0; sIdx < chainSegs; sIdx++) {
                int idx = k * chainSegs + sIdx;
                if (chainParts == null || idx >= chainParts.Length || chainParts[idx] == null) continue;
                var part = chainParts[idx];
                float fu = v - SegStep * sIdx;
                bool show = true;
                if (fu <= 0f) { part.localPosition = Vector3.zero; part.localRotation = Quaternion.identity; }
                else {
                    float drop = FallG * fu * fu + FallV * fu;
                    float whip = Mathf.Max(0.12f, 1.15f - 0.38f * sIdx);                    // the tension pulls the loose end outwards
                    part.localPosition = new Vector3((Hash(idx * 7 + 1) - 0.5f) * 0.30f * fu, -drop, whip * fu);
                    part.localRotation = Quaternion.Euler((0.25f + Hash(idx * 7 + 2)) * 95f * fu, (Hash(idx * 7 + 3) - 0.5f) * 80f * fu, (Hash(idx * 7 + 4) - 0.5f) * 110f * fu);
                    show = drop < SinkDepth(part) + 0.9f;
                }
                if (chains != null && idx < chains.Length && chains[idx] != null) {
                    if (chains[idx].enabled != show) chains[idx].enabled = show;
                    SetFloat(chains[idx], HeatId, chainHeat);
                }
            }
        }

        // ---- walls: ice bursts, fire rises
        int walls = iceWalls != null ? iceWalls.Length : 0;
        for (int j = 0; j < walls; j++) {
            float tw = WallStart + WallStep * j;
            float w = bound ? -1f : tt - tw;
            var ice = iceWalls[j];
            if (ice != null) {
                float fade = w < 0f ? 1f : 1f - S(0f, 0.14f, w);
                Color glow = (bound || w >= 0f) ? Color.clear : new Color(1.0f, 0.45f, 0.12f) * (0.55f * S(tw - 0.5f, tw, tt));
                ice.enabled = fade > 0.002f;
                SetFloatColor(ice, FadeId, fade, FlashId, glow);
            }
            if (fireWalls != null && j < fireWalls.Length && fireWalls[j] != null) {
                float f = w - FireDelay;
                var fire = fireWalls[j];
                fire.enabled = f > 0f;
                if (f > 0f) {
                    float rise = 1f - Mathf.Pow(1f - Mathf.Clamp01(f / FireRise), 2f);
                    float scale = (fireScale != null && j < fireScale.Length) ? fireScale[j] : 1f;
                    float intensity = scale * (1f + 1.2f * Mathf.Exp(-f * 2.5f));
                    SetFloats(fire, RiseId, Mathf.Max(rise, 0.02f), IntensityId, intensity);
                }
            }
            if (magmaWalls != null && j < magmaWalls.Length && magmaWalls[j] != null) {
                float f = w - FireDelay;
                var magma = magmaWalls[j];
                if (magma.enabled != (f > 0f)) magma.enabled = f > 0f;
                if (f > 0f) {
                    float up = 1f - Mathf.Pow(1f - Mathf.Clamp01(f / 0.45f), 3f);
                    magma.transform.localScale = new Vector3(1f, Mathf.Max(up, 0.02f), 1f);
                    SetFloatColor(magma, FadeId, S(0f, 0.18f, f), FlashId, new Color(1.0f, 0.62f, 0.25f) * (0.9f * Mathf.Exp(-f * 3.5f)));
                }
            }
        }

        // ---- ice on the rock melts; heat shimmer of the background
        if (iceDeco != null) {
            float left = bound ? 1f : 1f - S(DecoMelt, DecoMelt + 0.9f, tt);
            foreach (var r in iceDeco) {
                if (r == null) continue;
                if (r.enabled != (left > 0.002f)) r.enabled = left > 0.002f;
                SetFloatColor(r, FadeId, left, FlashId, Color.clear);
            }
        }
        if (haze != null) {
            bool on = heat > 0.01f && OpaqueTextureThere();
            if (haze.enabled != on) haze.enabled = on;
            if (on) SetFloat(haze, HeatId, heat);
        }

        ApplyProps(bound, tt, now);
    }

    // depth a chain segment has to fall to reach the sea
    float SinkDepth(Transform part) => (part.parent != null ? part.parent.localPosition.y : 0f) - waterY;

    // the shimmer copies the camera's opaque texture; without it (URP asset option off) it would draw grey, so it stays off
    static bool OpaqueTextureThere() {
        var rp = UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline as UnityEngine.Rendering.Universal.UniversalRenderPipelineAsset;
        return rp != null && rp.supportsCameraOpaqueTexture;
    }

    // trap looks (icicles / volcano) and bonus looks (frozen heart / burning heart)
    void ApplyProps(bool bound, float tt, float now) {
        int traps = trapFx != null ? trapFx.Length : 0;
        for (int i = 0; i < traps; i++) {
            float since = trapHitAt != null && i < trapHitAt.Length ? now - trapHitAt[i] : 1000f;
            float regrow = S(0.5f, 1.4f, since);                                  // after a hit the look is gone, then comes back
            float cold = bound ? 1f : 1f - S(TrapMelt, TrapMelt + 0.2f, tt);
            float hot = bound ? 0f : S(TrapRise + 0.06f * i, TrapRise + 0.06f * i + 0.5f, tt);
            if (trapIcicles != null && i < trapIcicles.Length && trapIcicles[i] != null) {
                float g = cold * regrow;
                trapIcicles[i].gameObject.SetActive(g > 0.01f);
                trapIcicles[i].localScale = new Vector3(0.55f + 0.45f * g, Mathf.Max(g, 0.02f), 0.55f + 0.45f * g);
            }
            if (trapVolcano != null && i < trapVolcano.Length && trapVolcano[i] != null) {
                float pop = hot * (1f + 0.25f * Mathf.Sin(hot * Mathf.PI));        // slight overshoot while it grows
                float squash = 1f - 0.35f * Mathf.Exp(-since * 3.5f);              // slumps when it has just gone off
                trapVolcano[i].gameObject.SetActive(hot > 0.01f);
                trapVolcano[i].localScale = new Vector3(0.6f + 0.4f * hot, Mathf.Max(pop * squash, 0.02f), 0.6f + 0.4f * hot);
            }
            if (trapVolcanoR != null && i < trapVolcanoR.Length)
                SetFloatColor(trapVolcanoR[i], HeatId, 0.55f + 0.45f * regrow, FlashId, new Color(1f, 0.55f, 0.2f) * (0.8f * Mathf.Exp(-since * 6f)));
            if (Application.isPlaying && trapErupt != null && i < trapErupt.Length && trapErupt[i] != null) {
                bool erupt = hot > 0.9f && since > 1.1f;
                var em = trapErupt[i].emission;
                if (em.enabled != erupt) { em.enabled = erupt; if (erupt && !trapErupt[i].isPlaying) trapErupt[i].Play(); }
                if (trapSmoke != null && i < trapSmoke.Length && trapSmoke[i] != null) {
                    var sm = trapSmoke[i].emission;
                    if (sm.enabled != erupt) { sm.enabled = erupt; if (erupt && !trapSmoke[i].isPlaying) trapSmoke[i].Play(); }
                }
            }
        }

        int pads = padFx != null ? padFx.Length : 0;
        for (int i = 0; i < pads; i++) {
            float shown = padShown != null && i < padShown.Length ? padShown[i] : 1f;
            float hot = bound ? 0f : S(PadBurst, PadBurst + 0.5f, tt);
            if (padFx[i] != null) {
                padFx[i].gameObject.SetActive(shown > 0.01f);
                padFx[i].localScale = Vector3.one * Mathf.Max(shown, 0.02f);
            }
            if (padIceR != null && i < padIceR.Length && padIceR[i] != null) {
                float fade = bound ? 1f : 1f - S(PadBurst, PadBurst + 0.12f, tt);
                padIceR[i].enabled = fade > 0.002f;
                SetFloatColor(padIceR[i], FadeId, fade, FlashId, Color.clear);
            }
            if (padHeartR != null && i < padHeartR.Length) SetFloatColor(padHeartR[i], HeatId, hot, FlashId, Color.clear);
            if (padHeart != null && i < padHeart.Length && padHeart[i] != null) {
                // frozen: still; burning: floats, turns and beats
                float beat = Mathf.Pow(Mathf.Max(0f, Mathf.Sin(now * 5.2f + i * 1.3f)), 6f) + 0.5f * Mathf.Pow(Mathf.Max(0f, Mathf.Sin(now * 5.2f + i * 1.3f - 0.9f)), 6f);
                padHeart[i].localScale = Vector3.one * (1f + 0.10f * beat * hot);
                padHeart[i].localPosition = new Vector3(0f, hot * (0.03f + 0.015f * Mathf.Sin(now * 2.1f + i)), 0f);
                padHeart[i].localRotation = Quaternion.Euler(0f, hot * now * 55f, 0f);
            }
            if (Application.isPlaying && padFlame != null && i < padFlame.Length && padFlame[i] != null) {
                bool burn = hot > 0.3f && shown > 0.8f;
                var em = padFlame[i].emission;
                if (em.enabled != burn) { em.enabled = burn; if (burn && !padFlame[i].isPlaying) padFlame[i].Play(); }
            }
        }
    }

    // ------------------------------------------------------------------ one-shot particle bursts (play mode)

    static bool Crossed(float prev, float cur, float at) => prev < at && cur >= at;

    static void Emission(ParticleSystem ps, bool on) {
        if (ps == null) return;
        var em = ps.emission;
        em.enabled = on;
    }

    void Events(float prev, float cur) {
        if (Crossed(prev, cur, SnowStop)) Emission(snow, false);
        if (Crossed(prev, cur, EmberStart)) { Emission(embers, true); if (embers != null && !embers.isPlaying) embers.Play(); }
        int n = stoneTops != null ? stoneTops.Length : 0;
        for (int k = 0; k < n; k++)
            if (stoneTops[k] != null && Crossed(prev, cur, BreakStart + BreakStep * k)) BreakFx(stoneTops[k]);
        if (chainParts != null)
            for (int idx = 0; idx < chainParts.Length; idx++) {
                var part = chainParts[idx];
                if (part == null || chainSegs <= 0) continue;
                float h = Mathf.Max(SinkDepth(part), 0.05f);
                float fall = (-FallV + Mathf.Sqrt(FallV * FallV + 4f * FallG * h)) / (2f * FallG);
                float at = BreakStart + BreakStep * (idx / chainSegs) + SnapDelay + SegStep * (idx % chainSegs) + fall;
                if (Crossed(prev, cur, at)) SplashFx(part, S(HeatStart, HeatEnd, cur));
            }
        int walls = iceWalls != null ? iceWalls.Length : 0;
        for (int j = 0; j < walls; j++)
            if (iceWalls[j] != null && Crossed(prev, cur, WallStart + WallStep * j)) ShatterFx(iceWalls[j].transform);
        if (trapFx != null && Crossed(prev, cur, TrapMelt))
            foreach (var t in trapFx) if (t != null) TrapFx(Local(t.position), false);
        if (padFx != null && Crossed(prev, cur, PadBurst))
            for (int i = 0; i < padFx.Length; i++)
                if (padFx[i] != null && (padShown == null || padShown[i] > 0.5f)) PadFx(Local(padFx[i].position), false);
    }

    // a trap goes off: icicles burst into shards (phase 1) / the volcano blows its top (phase 2)
    void TrapFx(Vector3 p, bool hot) {
        if (!hot) {
            for (int i = 0; i < 22; i++) {
                Vector3 d = Random.onUnitSphere; d.y = Mathf.Abs(d.y) + 0.35f;
                Emit(debris, p + new Vector3(d.x * 0.07f, Random.Range(0.03f, 0.22f), d.z * 0.07f), d * Random.Range(0.8f, 2.6f),
                     Color.Lerp(new Color(0.50f, 0.78f, 0.95f, 0.9f), new Color(0.90f, 0.98f, 1f, 0.9f), Random.value), Random.Range(0.025f, 0.08f), Random.Range(0.5f, 1.0f), true);
            }
            for (int i = 0; i < 6; i++)
                Emit(puff, p + Vector3.up * 0.12f, Random.insideUnitSphere * 0.5f + Vector3.up * 0.3f, new Color(0.85f, 0.95f, 1f, 0.55f), Random.Range(0.18f, 0.32f), Random.Range(0.4f, 0.8f));
        } else {
            for (int i = 0; i < 40; i++) {
                Vector3 d = Random.onUnitSphere; d.y = Mathf.Abs(d.y) * 1.6f + 0.6f;
                Emit(embers, p + Vector3.up * 0.13f, d * Random.Range(0.9f, 2.4f), new Color(1f, Random.Range(0.40f, 0.85f), 0.12f, 1f), Random.Range(0.025f, 0.07f), Random.Range(0.6f, 1.3f));
            }
            for (int i = 0; i < 8; i++) {
                Vector3 d = Random.onUnitSphere; d.y = Mathf.Abs(d.y) + 0.3f;
                Emit(debris, p + Vector3.up * 0.10f, d * Random.Range(0.8f, 2.0f), new Color(0.10f, 0.07f, 0.07f, 1f), Random.Range(0.025f, 0.06f), Random.Range(0.6f, 1.0f), true);
            }
            for (int i = 0; i < 7; i++)
                Emit(puff, p + Vector3.up * 0.18f, Random.insideUnitSphere * 0.4f + Vector3.up * 0.7f, new Color(0.16f, 0.10f, 0.09f, 0.6f), Random.Range(0.22f, 0.40f), Random.Range(0.7f, 1.2f));
        }
    }

    // a bonus is picked up / its ice bursts at the change of phase
    void PadFx(Vector3 p, bool hot) {
        if (!hot) {
            for (int i = 0; i < 20; i++) {
                Vector3 d = Random.onUnitSphere; d.y = Mathf.Abs(d.y) + 0.2f;
                Emit(debris, p + Vector3.up * 0.10f + d * 0.06f, d * Random.Range(0.7f, 2.2f),
                     Color.Lerp(new Color(0.55f, 0.82f, 0.96f, 0.9f), new Color(0.92f, 0.98f, 1f, 0.9f), Random.value), Random.Range(0.025f, 0.07f), Random.Range(0.5f, 0.9f), true);
            }
            for (int i = 0; i < 6; i++)
                Emit(puff, p + Vector3.up * 0.12f, Random.insideUnitSphere * 0.4f + Vector3.up * 0.3f, new Color(0.88f, 0.96f, 1f, 0.5f), Random.Range(0.16f, 0.30f), Random.Range(0.4f, 0.8f));
        } else {
            for (int i = 0; i < 26; i++) {
                Vector3 d = Random.onUnitSphere; d.y = Mathf.Abs(d.y) + 0.4f;
                Emit(embers, p + Vector3.up * 0.12f, d * Random.Range(0.6f, 1.8f), new Color(1f, Random.Range(0.35f, 0.75f), 0.15f, 1f), Random.Range(0.02f, 0.05f), Random.Range(0.5f, 1.0f));
            }
        }
    }

    Vector3 Local(Vector3 world) => transform.InverseTransformPoint(world);
    Vector3 LocalDir(Vector3 world) => transform.InverseTransformDirection(world);

    static void Emit(ParticleSystem ps, Vector3 pos, Vector3 vel, Color c, float size, float life, bool tumble = false) {
        if (ps == null) return;
        var ep = new ParticleSystem.EmitParams { position = pos, velocity = vel, startColor = c, startSize = size, startLifetime = life };
        if (tumble) {
            ep.rotation3D = new Vector3(Random.Range(0f, 360f), Random.Range(0f, 360f), Random.Range(0f, 360f));
            ep.angularVelocity3D = new Vector3(Random.Range(-500f, 500f), Random.Range(-500f, 500f), Random.Range(-500f, 500f));
        }
        ps.Emit(ep, 1);
    }

    // the stone cracks: rock chips, a puff of snow from the cap, sparks out of the crack
    void BreakFx(Transform top) {
        Vector3 p = Local(top.parent != null ? top.parent.position : top.position);
        for (int i = 0; i < 12; i++) {
            Vector3 d = Random.onUnitSphere; d.y = Mathf.Abs(d.y) * 0.8f + 0.3f;
            Emit(debris, p + d * 0.10f, d * Random.Range(0.9f, 2.4f), Color.Lerp(new Color(0.20f, 0.21f, 0.25f), new Color(0.42f, 0.44f, 0.50f), Random.value),
                 Random.Range(0.025f, 0.07f), Random.Range(0.6f, 1.1f), true);
        }
        for (int i = 0; i < 14; i++) {
            Vector3 d = Random.onUnitSphere; d.y = Mathf.Abs(d.y) * 0.5f;
            Emit(puff, p + new Vector3(0f, 0.36f, 0f) + d * 0.10f, d * Random.Range(0.25f, 0.9f), new Color(0.92f, 0.96f, 1f, 0.75f),
                 Random.Range(0.14f, 0.30f), Random.Range(0.5f, 1.0f));
        }
        for (int i = 0; i < 16; i++) {
            Vector3 d = Random.onUnitSphere; d.y = Mathf.Abs(d.y) + 0.2f;
            Emit(embers, p + d * 0.08f, d * Random.Range(0.8f, 2.6f), new Color(1f, Random.Range(0.45f, 0.8f), 0.15f, 1f),
                 Random.Range(0.018f, 0.045f), Random.Range(0.5f, 1.2f));
        }
    }

    // a chain segment hits the sea
    void SplashFx(Transform part, float heat) {
        Vector3 p = Local(part.TransformPoint(new Vector3(0f, 0f, 0.3f)));
        p.y = waterY + 0.04f;
        Color mist = Color.Lerp(new Color(0.86f, 0.95f, 1f, 0.75f), new Color(1f, 0.55f, 0.18f, 0.75f), heat);
        for (int i = 0; i < 9; i++) {
            Vector3 d = Random.insideUnitSphere; d.y = Mathf.Abs(d.y) + 0.6f;
            Emit(puff, p + new Vector3(d.x, 0f, d.z) * 0.25f, new Vector3(d.x * 0.7f, d.y * 1.5f, d.z * 0.7f), mist, Random.Range(0.25f, 0.5f), Random.Range(0.5f, 1.0f));
        }
        Color drop = Color.Lerp(new Color(0.75f, 0.90f, 1f, 0.9f), new Color(1f, 0.6f, 0.15f, 1f), heat);
        for (int i = 0; i < 10; i++) {
            Vector3 d = Random.onUnitSphere; d.y = Mathf.Abs(d.y) * 1.5f + 0.7f;
            Emit(heat > 0.35f ? embers : debris, p, d * Random.Range(0.8f, 2.2f), drop, Random.Range(0.03f, 0.07f), Random.Range(0.5f, 1.0f), heat <= 0.35f);
        }
    }

    // the ice wall bursts outwards: shards, cold mist, sparks along its foot
    void ShatterFx(Transform wall) {
        Vector3 c = Local(wall.position), along = LocalDir(wall.right), outward = LocalDir(wall.forward);
        for (int i = 0; i < 50; i++) {
            Vector3 p = c + along * Random.Range(-0.86f, 0.86f) + outward * 0.08f + Vector3.up * Random.Range(0.04f, 0.68f);
            Vector3 vel = outward * Random.Range(-0.6f, 2.2f) + along * Random.Range(-0.8f, 0.8f) + Vector3.up * Random.Range(0.8f, 2.8f);
            Emit(debris, p, vel, Color.Lerp(new Color(0.50f, 0.78f, 0.95f, 0.9f), new Color(0.88f, 0.97f, 1f, 0.9f), Random.value),
                 Random.Range(0.035f, 0.12f), Random.Range(0.6f, 1.2f), true);
        }
        for (int i = 0; i < 12; i++) {
            Vector3 p = c + along * Random.Range(-0.8f, 0.8f) + Vector3.up * Random.Range(0.1f, 0.6f);
            Emit(puff, p, outward * Random.Range(0f, 0.6f) + Vector3.up * Random.Range(0.2f, 0.7f), new Color(0.80f, 0.92f, 1f, 0.55f),
                 Random.Range(0.25f, 0.45f), Random.Range(0.6f, 1.1f));
        }
        for (int i = 0; i < 22; i++) {
            Vector3 p = c + along * Random.Range(-0.8f, 0.8f) + Vector3.up * 0.03f;
            Emit(embers, p, Vector3.up * Random.Range(0.8f, 2.6f) + along * Random.Range(-0.4f, 0.4f) + outward * Random.Range(-0.3f, 0.5f),
                 new Color(1f, Random.Range(0.45f, 0.8f), 0.15f, 1f), Random.Range(0.018f, 0.05f), Random.Range(0.6f, 1.4f));
        }
    }
}

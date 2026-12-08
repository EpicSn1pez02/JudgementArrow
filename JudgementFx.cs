using System.Collections.Generic;
using UnityEngine;

namespace JudgementArrow
{
    /// <summary>
    /// Draws one storm (client), following <see cref="Timeline"/>:
    ///   0 s     the archer's aim outline goes away; rumbling starts; the sky starts to darken around you
    ///   0.2-3.2 storm clouds pile in: a wide lower deck and a tall, thick mass above it; then rain falls
    ///   3.4-6.0 a giant hand (your character's own hand when it can be found) reaches down out of the upper mass
    ///   5.0-7.0 it turns palm-down; the lower deck is pushed apart and blurs out around it
    ///   6.2-7.6 the great glyph draws itself under the palm, stroke by stroke; the hand turns to point down
    ///   7.8-... lightning leaps from the fingertip onto the ground under the glyph (each bolt sent by the server);
    ///           dust blows outward across the ground
    ///   then    the final verdict: the hand clenches into a fist, the glyph charges white, one huge pillar of
    ///           lightning strikes the middle, a shockwave rolls out and a burnt glyph is left on the ground
    ///   then    the hand withdraws up into the clouds and is gone (2.6 s); only then do the clouds drift apart
    /// Everything lives under one world-space object that is removed when the storm ends or the mark goes away.
    /// </summary>
    public sealed class JudgementFx : MonoBehaviour
    {
        private sealed class Puff
        {
            public Transform T;
            public MeshRenderer R;
            public bool Upper;
            public float Angle, Radius, Y, Size, Delay, Roll, Shade;
        }

        private sealed class BoltFx
        {
            public GameObject Go;
            public LineRenderer[] Lines;
            public Vector3 From, To;
            public uint Seed;
            public float Born, Life = 0.42f;
            public bool Reshaped;
        }

        private static readonly Color StormGrey = new Color(0.30f, 0.32f, 0.38f);
        private static readonly Color HolyGold = new Color(1f, 0.82f, 0.45f);
        private static readonly Color BoltBlue = new Color(0.72f, 0.85f, 1f);

        private GameObject root;
        private Vector3 xPoint, sky, ground;
        private float startTime, stormSeconds, radius, cloudR, glyphR;
        private bool rumbled;

        private readonly List<Puff> puffs = new List<Puff>();
        private readonly List<Material> owned = new List<Material>();
        private MaterialPropertyBlock block;
        private IGodHand hand;
        private Vector3 awayFromViewer;
        private Transform handHalo;
        private Material handHaloMat;
        private Light handLight, handFill;
        private Transform glyph, glyphInner, glyphHalo;
        private Material glyphMat, glyphInnerMat, glyphHaloMat;
        private Light flash;
        private Transform impactFlash;
        private Material impactFlashMat;
        private bool choirPlayed, chimePlayed, rainPlayed;
        private GlyphInk ink;
        private bool inkDone;
        private float spin, lastTick = -1f;
        private float pointing, claw;
        private bool shattered;
        private sealed class Shard { public Transform T; public Vector3 Vel, Spin; }
        private readonly List<Shard> shards = new List<Shard>();
        private readonly List<Mesh> shardMeshes = new List<Mesh>();
        private Material shardMat;
        private float shatterTime;
        private Vector3 verdictFrom;
        private float glyphSize = 16f;
        private Vector3 tipAt, tipVel;
        private bool tipStarted;
        private Transform tipGlow;
        private Material tipGlowMat;
        private Light tipLight;
        private ParticleSystem rain, dust;
        private Transform pillar, shock, shock2;
        private Material pillarMat, shockMat, shock2Mat;
        private float verdictTime = -10f;
        private Vector3 verdictAt;
        private readonly List<BoltFx> bolts = new List<BoltFx>();
        private float lastBolt = -10f;
        private int boltCount;

        private float T => Time.time - startTime;

        // =====================================================================================
        //  Start / stop
        // =====================================================================================

        public void Begin(Vector3 xAt, Vector3 skyCentre, Vector3 groundPoint, int archer, float elapsed, float storm, float strikeRadius)
        {
            Stop();
            xPoint = xAt;
            sky = skyCentre;
            ground = groundPoint;
            startTime = Time.time - elapsed;
            stormSeconds = storm;
            radius = strikeRadius;
            cloudR = Mathf.Max(17f, radius * 2.6f);
            glyphR = Mathf.Max(8f, radius * 1.35f);
            int me = Player.Current?.UserInfo?.Identifier ?? -1;
            bool mine = archer != 0 && archer == me;
            choirPlayed = elapsed > Timeline.HandStart + 0.5f;
            chimePlayed = elapsed > Timeline.GlyphStart + 0.5f;
            rainPlayed = elapsed > Timeline.CloudsFull + 1f;
            inkDone = elapsed > Timeline.GlyphFull;
            shattered = elapsed > Timeline.ShatterAt;   // joined late: the glyph is already in pieces
            verdictTime = -10f;
            lastTick = -1f;
            try
            {
                Build();
                if (mine) AimX.StormStarted();   // the X goes away once the storm starts
                rumbled = elapsed > Timeline.CloudsStart + 1f;
                if (Core.Verbose.Value) Core.Log.Msg($"Drawing a Judgement storm {Vector3.Distance(Cam.Position, sky):0} m away, hand: {(hand is GameHand ? "the game's" : "built-in")}.");
            }
            catch (System.Exception e)
            {
                Core.Log.Error("Couldn't draw the storm: " + e);
                Stop();
            }
        }

        public void Stop()
        {
            if (root != null) Destroy(root);
            root = null;
            puffs.Clear();
            bolts.Clear();
            ink?.Destroy();
            ink = null;
            shards.Clear();
            foreach (Mesh m in shardMeshes) if (m != null) Destroy(m);
            shardMeshes.Clear();
            (hand as GameHand)?.Dispose();
            hand = null;
            foreach (Material m in owned) if (m != null) Destroy(m);
            owned.Clear();
        }

        private void OnDisable() => Stop();
        private void OnDestroy() => Stop();

        private Material Own(Material m) { owned.Add(m); return m; }

        private void Build()
        {
            root = new GameObject("Judgement Storm");
            block = new MaterialPropertyBlock();
            Vector3 cam = Cam.Position;
            awayFromViewer = new Vector3(sky.x - cam.x, 0f, sky.z - cam.z);
            if (awayFromViewer.sqrMagnitude < 1f) awayFromViewer = Vector3.forward;
            awayFromViewer.Normalize();

            // ---- clouds: a wide lower deck (the hand parts it) and a tall thick mass above (the arm disappears into it) ----
            var rng = new System.Random((int)(sky.x * 13f + sky.z * 7f));
            Material[] cloudMats = { Own(FxAssets.Unlit(Color.white, FxAssets.Puff(0))), Own(FxAssets.Unlit(Color.white, FxAssets.Puff(1))), Own(FxAssets.Unlit(Color.white, FxAssets.Puff(2))) };
            int n = 0;
            for (int i = 0; i < 95; i++, n++)
            {
                float u = (float)rng.NextDouble();
                var p = new Puff
                {
                    Angle = (float)rng.NextDouble() * Mathf.PI * 2f,
                    Radius = cloudR * Mathf.Sqrt(i < 14 ? u * 0.12f : u),   // some right in the middle, for the hand to part
                    Y = ((float)rng.NextDouble() - 0.6f) * 3.5f,
                    Size = 10f + (float)rng.NextDouble() * 7f,
                    Delay = (float)rng.NextDouble() * 1.2f,
                    Roll = (float)rng.NextDouble() * 360f,
                    Shade = 0.85f + (float)rng.NextDouble() * 0.25f,
                };
                p.Y -= p.Radius / cloudR * 1.5f;   // a shallow dome: the middle sits higher
                puffs.Add(MakePuff(p, cloudMats[n % 3]));
            }
            for (int i = 0; i < 85; i++, n++)
            {
                float u = (float)rng.NextDouble();
                float h = Mathf.Pow((float)rng.NextDouble(), 0.8f);
                var p = new Puff
                {
                    Upper = true,
                    Angle = (float)rng.NextDouble() * Mathf.PI * 2f,
                    // a dense column over the middle (where the arm is), the rest spread wide
                    Radius = cloudR * (i < 22 ? 0.3f * Mathf.Sqrt(u) : 1.05f * Mathf.Sqrt(u)),
                    Y = 2.5f + h * 20f,
                    Size = 13f + (float)rng.NextDouble() * 9f,
                    Delay = (float)rng.NextDouble() * 1.4f,
                    Roll = (float)rng.NextDouble() * 360f,
                    Shade = 0.7f + (float)rng.NextDouble() * 0.2f + h * 0.15f,
                };
                // the column leans the way the arm does (up and away from you)
                if (i < 22)
                {
                    Vector3 lean = awayFromViewer * (p.Y * 0.45f);
                    float r = p.Radius;
                    Vector2 off = new Vector2(Mathf.Cos(p.Angle) * r + lean.x, Mathf.Sin(p.Angle) * r + lean.z);
                    p.Radius = off.magnitude;
                    p.Angle = Mathf.Atan2(off.y, off.x);
                }
                puffs.Add(MakePuff(p, cloudMats[n % 3]));
            }

            // ---- the hand ----
            hand = GameHand.Create(root.transform) ?? (IGodHand)new HandRig(root.transform);
            hand.SetAlpha(0f);
            handHaloMat = Own(FxAssets.Unlit(new Color(HolyGold.r, HolyGold.g, HolyGold.b, 0f), FxAssets.Halo()));
            handHalo = FxAssets.QuadObject("Hand Glow", root.transform, handHaloMat).transform;
            handLight = MakeLight("Hand Light", HolyGold, 55f);
            handFill = MakeLight("Hand Fill", new Color(1f, 0.95f, 0.85f), 40f);
            tipGlowMat = Own(FxAssets.Unlit(new Color(1f, 0.93f, 0.75f, 0f), FxAssets.Halo(), 3103));
            tipGlow = FxAssets.QuadObject("Fingertip Glow", root.transform, tipGlowMat).transform;
            tipLight = MakeLight("Fingertip Light", new Color(1f, 0.9f, 0.7f), 30f);

            // ---- glyphs ----
            glyphMat = Own(FxAssets.Unlit(new Color(HolyGold.r, HolyGold.g, HolyGold.b, 0f), FxAssets.Glyph()));
            glyph = FxAssets.QuadObject("Glyph", root.transform, glyphMat).transform;
            glyphInnerMat = Own(FxAssets.Unlit(new Color(1f, 0.95f, 0.8f, 0f), FxAssets.Glyph()));
            glyphInner = FxAssets.QuadObject("Glyph Inner", root.transform, glyphInnerMat).transform;
            glyphHaloMat = Own(FxAssets.Unlit(new Color(HolyGold.r, HolyGold.g, HolyGold.b, 0f), FxAssets.Halo()));
            glyphHalo = FxAssets.QuadObject("Glyph Glow", root.transform, glyphHaloMat).transform;

            // ---- lightning flash ----
            flash = MakeLight("Bolt Light", BoltBlue, 45f);
            impactFlashMat = Own(FxAssets.Unlit(new Color(BoltBlue.r, BoltBlue.g, BoltBlue.b, 0f), FxAssets.Halo()));
            impactFlash = FxAssets.QuadObject("Bolt Impact", root.transform, impactFlashMat).transform;

            // ---- the final verdict: the pillar of light and the shockwave rings ----
            pillarMat = Own(FxAssets.Unlit(new Color(0.85f, 0.92f, 1f, 0f), FxAssets.Halo(), 3102));
            pillar = FxAssets.QuadObject("Verdict Pillar", root.transform, pillarMat).transform;
            shockMat = Own(FxAssets.Unlit(new Color(1f, 0.9f, 0.7f, 0f), FxAssets.Ring(), 3050));
            shock = FxAssets.QuadObject("Shockwave", root.transform, shockMat).transform;
            shock2Mat = Own(FxAssets.Unlit(new Color(0.8f, 0.9f, 1f, 0f), FxAssets.Ring(), 3050));
            shock2 = FxAssets.QuadObject("Shockwave 2", root.transform, shock2Mat).transform;
            pillar.gameObject.SetActive(false);
            shock.gameObject.SetActive(false);
            shock2.gameObject.SetActive(false);

            // ---- rain from the cloud base, and dust blown across the ground ----
            try
            {
                rain = MakeRain();
                dust = MakeDust();
            }
            catch (System.Exception e)
            {
                Core.Log.Warning("No rain or dust (particles unavailable): " + e.Message);
            }

            Tick();
        }

        private Puff MakePuff(Puff p, Material mat)
        {
            var go = FxAssets.QuadObject(p.Upper ? "Cloud (upper)" : "Cloud", root.transform, mat);
            p.T = go.transform;
            p.R = go.GetComponent<MeshRenderer>();
            p.R.enabled = false;
            return p;
        }

        private ParticleSystem MakeRain()
        {
            var go = new GameObject("Rain");
            go.transform.SetParent(root.transform, false);
            go.transform.position = sky - Vector3.up * 1.5f;
            go.transform.rotation = Quaternion.Euler(90f, 0f, 0f);   // the cone's +Z points down
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.loop = true;
            main.playOnAwake = false;
            main.duration = 5f;
            float fall = Mathf.Max(5f, sky.y - 1.5f - ground.y);
            main.startSpeed = 32f;
            main.startLifetime = fall / 32f;
            main.startSize = 0.08f;
            main.startColor = new Color(0.78f, 0.85f, 0.97f, 0.45f);
            main.maxParticles = 4000;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            var em = ps.emission;
            em.rateOverTime = 0f;
            var sh = ps.shape;
            sh.shapeType = ParticleSystemShapeType.Cone;
            sh.angle = 3f;
            sh.radius = cloudR * 0.55f;
            sh.radiusThickness = 1f;
            var r = go.GetComponent<ParticleSystemRenderer>();
            r.renderMode = ParticleSystemRenderMode.Stretch;
            r.velocityScale = 0.045f;
            r.lengthScale = 2f;
            r.sharedMaterial = Own(FxAssets.Unlit(Color.white, FxAssets.Streak(), 3040));
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            ps.Play();
            return ps;
        }

        private ParticleSystem MakeDust()
        {
            var go = new GameObject("Dust");
            go.transform.SetParent(root.transform, false);
            go.transform.position = ground + Vector3.up * 0.8f;
            go.transform.rotation = Quaternion.Euler(90f, 0f, 0f);   // the circle lies flat; particles leave it outward
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.loop = true;
            main.playOnAwake = false;
            main.duration = 5f;
            main.startSpeed = new ParticleSystem.MinMaxCurve(2f, 6f);
            main.startLifetime = new ParticleSystem.MinMaxCurve(2.5f, 4f);
            main.startSize = new ParticleSystem.MinMaxCurve(3f, 7f);
            main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            main.startColor = new Color(0.58f, 0.52f, 0.46f, 0.3f);
            main.gravityModifier = -0.03f;
            main.maxParticles = 600;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            var em = ps.emission;
            em.rateOverTime = 0f;
            var sh = ps.shape;
            sh.shapeType = ParticleSystemShapeType.Circle;
            sh.radius = radius + 2f;
            sh.radiusThickness = 1f;
            var col = ps.colorOverLifetime;
            col.enabled = true;
            var g = new Gradient();
            g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                      new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.2f), new GradientAlphaKey(0f, 1f) });
            col.color = g;
            var size = ps.sizeOverLifetime;
            size.enabled = true;
            size.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, 0.6f), new Keyframe(1f, 1.6f)));
            var r = go.GetComponent<ParticleSystemRenderer>();
            r.renderMode = ParticleSystemRenderMode.Billboard;
            r.sharedMaterial = Own(FxAssets.Unlit(Color.white, FxAssets.Puff(1), 3001));
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            ps.Play();
            return ps;
        }

        private static void SetRate(ParticleSystem ps, float rate)
        {
            if (ps == null) return;
            var em = ps.emission;
            em.rateOverTime = Mathf.Max(0f, rate);
        }

        private Light MakeLight(string name, Color color, float range)
        {
            var l = new GameObject(name).AddComponent<Light>();
            l.transform.SetParent(root.transform, false);
            l.type = LightType.Point;
            l.color = color;
            l.range = range;
            l.intensity = 0f;
            l.shadows = LightShadows.None;
            return l;
        }

        // =====================================================================================
        //  Every frame
        // =====================================================================================

        private void LateUpdate()
        {
            if (root == null) return;
            if (T > Timeline.End(stormSeconds)) { Stop(); return; }
            try { Tick(); }
            catch (System.Exception e)
            {
                Core.Log.Error("Storm drawing failed: " + e);
                Stop();
            }
        }

        private void Tick()
        {
            float t = T;
            Vector3 cam = Cam.Position;
            float dt = lastTick < 0f ? 0f : Mathf.Max(0f, Time.time - lastTick);
            lastTick = Time.time;
            float stormEnd = Timeline.StormEnd(stormSeconds);
            float verdict = Timeline.VerdictAt(stormSeconds);
            float finale = Timeline.Finale(stormSeconds);
            float outro = Mathf.Clamp01((t - finale) / Timeline.Outro);
            float flashGlow = Mathf.Clamp01(1f - (Time.time - lastBolt) / 0.25f);

            float after = Mathf.Max(0f, t - finale);                                  // seconds since the verdict's shockwave
            float leave = Smooth(0f, Timeline.HandGone, after);                       // the hand going back up
            float clear = Smooth(Timeline.HandGone + 0.6f, Timeline.CloudsClear, after);   // the clouds, only once it's gone
            float glyphGlow = Smooth(Timeline.GlyphStart, Timeline.GlyphStart + 0.2f, t) * (1f - Smooth(0f, 1.5f, after));
            float charge = 0f;   // (the glyph is gone before the verdict now)
            if (t >= Timeline.ShatterAt) glyphGlow *= 1f - Smooth(Timeline.ShatterAt, Timeline.ShatterAt + 1.2f, t);   // only its pieces' glow lingers
            UpdateClouds(t, cam, clear, glyphGlow, flashGlow);
            UpdateGlyphs(t, dt, outro, glyphGlow, flashGlow, charge);
            UpdateHand(t, dt, cam, leave, stormEnd, verdict, finale, flashGlow);
            if (!shattered && t >= Timeline.ShatterAt && t < Timeline.ShatterAt + 2f) Shatter();
            UpdateShards(dt);

            // the sky darkens around you while the storm is up (only your view)
            float flat = new Vector2(cam.x - sky.x, cam.z - sky.z).magnitude;
            float near = 1f - Smooth(cloudR * 2f + 40f, cloudR * 2f + 220f, flat);
            SkyDim.Want(Smooth(Timeline.CloudsStart, Timeline.CloudsFull + 1f, t) * (1f - clear) * near);

            // rain once the clouds are thick, until the hand has gone; dust blows outward while the bolts fall
            SetRate(rain, 1300f * Smooth(Timeline.CloudsFull - 0.5f, Timeline.CloudsFull + 1.5f, t) * (1f - Smooth(Timeline.HandGone - 0.5f, Timeline.HandGone + 1.5f, after)));
            SetRate(dust, 28f * Smooth(Timeline.StormStart - 1f, Timeline.StormStart, t) * (1f - Smooth(0f, 1.5f, after)));
            if (!rainPlayed && t >= Timeline.CloudsFull)
            {
                rainPlayed = true;
                ModAudio.Play(FxAssets.Rain, ground + Vector3.up * 2f, 0.75f, 1f, 5f);
            }
            UpdateVerdict(cam);
            // the clouds rolling in: a deep rolling rumble made in code (no game sounds)
            if (!rumbled && t >= Timeline.CloudsStart) { rumbled = true; ModAudio.Play(FxAssets.CloudRumble, sky, 1.35f, 1f, 6f); }
            UpdateBolts(cam, flashGlow);

            // sound
            if (!choirPlayed && t >= Timeline.HandStart + 0.3f)
            {
                choirPlayed = true;
                // the god grumbles, then shouts (no ding: that was the game's SkillOrbAcquire)
                ModAudio.Play(FxAssets.GodGrunt, sky, 1.4f, 1f, 6f);
            }
            if (!chimePlayed && t >= Timeline.GlyphFull)
            {
                chimePlayed = true;
                // a deep gong as the glyph forms (no game "skill" or "correct" jingles)
                ModAudio.Play(FxAssets.Gong, sky - Vector3.up * 4f, 1.1f, 1f, 6f);
            }
        }

        private void UpdateClouds(float t, Vector3 cam, float outro, float glyphGlow, float flashGlow)
        {
            float span = Timeline.CloudsFull - Timeline.CloudsStart - 1.3f;
            float part = Smooth(Timeline.PartStart, Timeline.PartEnd, t);
            foreach (Puff p in puffs)
            {
                float g = Smooth(0f, 1f, (t - Timeline.CloudsStart - p.Delay) / span);
                if (g <= 0f || outro >= 1f) { p.R.enabled = false; continue; }
                p.R.enabled = true;
                float inner = 1f - Mathf.Clamp01(p.Radius / cloudR);             // 1 in the middle .. 0 at the edge
                float swirl = t * (p.Upper ? 0.03f : 0.08f) * (0.5f + inner);
                float r, y, size, alpha;
                if (p.Upper)
                {
                    // rolls in from above and stays put: the arm comes out of it
                    r = Mathf.Lerp(p.Radius * 1.3f + 6f, p.Radius, g) + outro * cloudR * 0.3f;
                    y = p.Y + (1f - g) * 12f + outro * 6f;
                    size = p.Size * (0.6f + 0.4f * g) * (1f + 0.3f * outro);
                    alpha = g * (1f - outro);
                }
                else
                {
                    r = Mathf.Lerp(p.Radius * 1.8f + cloudR * 0.8f, p.Radius, g);
                    r += part * cloudR * 0.75f * (0.2f + inner);                // the hand pushes them apart
                    r += outro * cloudR * 0.5f;
                    y = p.Y + (1f - g) * 7f;
                    size = p.Size * (0.6f + 0.4f * g) * (1f + 0.8f * part * inner + 0.5f * outro);   // ...and they blur out
                    alpha = g * (1f - 0.6f * part * inner) * (1f - outro);
                }
                float a = p.Angle + swirl;
                Vector3 pos = sky + new Vector3(Mathf.Cos(a) * r, y, Mathf.Sin(a) * r);
                p.T.position = pos;
                p.T.localScale = Vector3.one * size;
                p.T.rotation = Quaternion.LookRotation(pos - cam, Vector3.up) * Quaternion.Euler(0f, 0f, p.Roll + t * 3f);

                float lit = glyphGlow * Mathf.Clamp01(1.3f - r / (cloudR * 1.6f)) * (p.Upper ? 0.5f : 1f);
                Color c = StormGrey * p.Shade;
                c = Color.Lerp(c, HolyGold, lit * 0.7f);
                c = Color.Lerp(c, Color.white, flashGlow * (p.Upper ? 0.35f : 0.55f));
                c.a = alpha;
                block.SetColor("_Color", c);
                p.R.SetPropertyBlock(block);
            }
        }

        /// <summary>Where the glyph's pen is in the world at <paramref name="drawn"/> (0..1), on the glyph's plane.</summary>
        private Vector3 PenWorld(float drawn)
        {
            Vector2 pen = FxAssets.GlyphPen(drawn);
            return GlyphCentre + Quaternion.Euler(90f, spin, 0f) * new Vector3(pen.x * 0.5f * glyphSize, pen.y * 0.5f * glyphSize, 0f);
        }

        private Vector3 GlyphCentre => sky - Vector3.up * 4f;
        private const float Hover = 0.5f;          // fingertip above the glyph while drawing
        private const float PalmAbove = 2f, PalmBelow = 2.5f;   // the palm before and after pushing through the glyph

        /// <summary>
        /// The hand, as an anchor point (fingertip while pointing, palm centre while palm-down) that follows a target:
        /// down out of the clouds; looping over the glyph to fill it in; palm-down over the middle and through it; held
        /// there while the bolts leap from it; then up, pointing, and a sharp jab down for the verdict.
        /// </summary>
        private void UpdateHand(float t, float dt, Vector3 cam, float leave, float stormEnd, float verdict, float finale, float flashGlow)
        {
            if (hand == null) return;
            bool on = t >= Timeline.HandStart && leave < 1f;   // fully back inside the clouds: gone
            hand.Root.gameObject.SetActive(on);
            bool drawing = on && t >= Timeline.GlyphStart && t < Timeline.GlyphFull;
            if (!on)
            {
                handLight.intensity = 0f; handFill.intensity = 0f; tipLight.intensity = 0f;
                SetAlpha(handHaloMat, 0f); SetAlpha(tipGlowMat, 0f);
                tipStarted = false;
                return;
            }

            // gesture: pointing to draw; palm-down with fingers curled to push through and call the bolts; pointing again for the verdict
            float jab = Smooth(stormEnd, stormEnd + 0.7f, t);
            claw = Smooth(Timeline.GlyphFull, Timeline.PierceStart, t) * (1f - jab);
            pointing = 1f - claw;
            float bend = Mathf.Lerp(-40f, 75f, claw);   // -40: finger down, tipped away from you so you see it side-on; 75: palm down
            bend *= 1f - 0.5f * leave;
            hand.Gesture(pointing, 0.5f * claw);
            hand.Pose(0.3f, 0f, bend);
            Quaternion rot = Quaternion.LookRotation(awayFromViewer, Vector3.up) * Quaternion.Euler(25f, 0f, 0f);
            hand.Root.rotation = rot;

            // where the anchor should be
            float drawn = Mathf.Clamp01((t - Timeline.GlyphStart) / (Timeline.GlyphFull - Timeline.GlyphStart));
            Vector3 target;
            if (t < Timeline.GlyphStart)
            {
                Vector3 first = PenWorld(0f) + Vector3.up * Hover;
                target = Vector3.Lerp(first + Vector3.up * 32f, first, Ease(Smooth(Timeline.HandStart, Timeline.HandDown, t)));
            }
            else if (t < Timeline.GlyphFull)
                target = PenWorld(drawn) + Vector3.up * Hover;
            else
            {
                Vector3 end = PenWorld(1f) + Vector3.up * Hover;
                Vector3 over = GlyphCentre + Vector3.up * PalmAbove;
                target = Vector3.Lerp(end, over, Smooth(Timeline.GlyphFull, Timeline.PierceStart, t));
                target -= Vector3.up * (PalmAbove + PalmBelow) * Ease(Smooth(Timeline.PierceStart, Timeline.PierceEnd, t));
            }
            // the verdict: pull up and point, hold, then a sharp jab down
            float up = Ease(Smooth(stormEnd, stormEnd + 0.9f, t));
            float stab = Mathf.Pow(Smooth(verdict - 0.16f, verdict, t), 2f);
            target += Vector3.up * (7f * up - 10f * stab) * (1f - Smooth(verdict + 0.3f, finale, t));
            target += Vector3.up * 34f * Ease(leave);

            // follow: closely while drawing (so the loops show), snappily for the jab
            float smooth = drawing ? 0.06f : t > verdict - 0.2f && t < verdict + 0.1f ? 0.02f : 0.1f;
            if (!tipStarted) { tipAt = target; tipVel = Vector3.zero; tipStarted = true; }
            else tipAt = Vector3.SmoothDamp(tipAt, target, ref tipVel, smooth, Mathf.Infinity, Mathf.Max(dt, 1e-4f));

            // place the hand so its anchor is there
            hand.Root.position = tipAt;
            bool hasTip = hand.TryFingertip(out Vector3 tip);
            Vector3 palm = hand.Hand.TransformPoint(hand.PalmCentreLocal);
            if (!hasTip) tip = palm + (palm - hand.Root.position);
            hand.Root.position += tipAt - Vector3.Lerp(tip, palm, claw);

            Vector3 palmAt = hand.Hand.TransformPoint(hand.PalmCentreLocal);
            float appear = Smooth(Timeline.HandStart, Timeline.HandStart + 0.9f, t) * (1f - Smooth(0.75f, 1f, leave));
            hand.SetAlpha(appear);
            handHalo.position = palmAt;
            handHalo.rotation = Quaternion.LookRotation(palmAt - cam, Vector3.up);
            handHalo.localScale = Vector3.one * 30f;
            SetAlpha(handHaloMat, 0.22f * appear);
            handLight.transform.position = palmAt - Vector3.up * 3f;
            handLight.intensity = 2.2f * appear;
            // lights the hand itself from your side, so the game's (lit) material isn't dark at night
            handFill.transform.position = palmAt - awayFromViewer * 12f + Vector3.up * 2f;
            handFill.intensity = 1.6f * appear;

            // the glow: on the fingertip while drawing and for the verdict, on the palm (big) while the bolts fall
            if (hand.TryFingertip(out Vector3 tipNow) == false) tipNow = palmAt;
            Vector3 glowAt = Vector3.Lerp(tipNow, palmAt - Vector3.up * 1.2f, claw);
            float storming = Smooth(Timeline.PierceEnd, Timeline.StormStart, t) * claw + Smooth(verdict - 0.4f, verdict, t) * (1f - leave);
            float pulse = 1f + 0.12f * Mathf.Sin(Time.time * 9f);
            tipGlow.position = glowAt;
            tipGlow.rotation = Quaternion.LookRotation(glowAt - cam, Vector3.up);
            tipGlow.localScale = Vector3.one * (2.2f + 4f * storming + 8f * flashGlow * storming) * pulse;
            SetAlpha(tipGlowMat, appear * (0.75f + 0.25f * storming));
            tipLight.transform.position = glowAt;
            tipLight.intensity = appear * (2f + 4f * storming + 8f * flashGlow * storming);
        }

        private void UpdateGlyphs(float t, float dt, float outro, float glyphGlow, float flashGlow, float charge)
        {
            float grow = Smooth(Timeline.GlyphStart, Timeline.GlyphFull, t);
            float drawn = Mathf.Clamp01((t - Timeline.GlyphStart) / (Timeline.GlyphFull - Timeline.GlyphStart));
            float size = 2f * glyphR * (0.94f + 0.06f * Ease(drawn)) * (1f + 0.15f * outro + 0.06f * charge);
            // barely turns while the finger draws on it; spins up for the verdict
            spin += dt * (t < Timeline.GlyphFull ? 2f : 14f + 160f * charge * charge);
            glyphSize = size;
            // drawing itself, stroke by stroke (then the finished glyph is used)
            if (!inkDone && t >= Timeline.GlyphStart)
            {
                if (drawn >= 1f)
                {
                    inkDone = true;
                    glyphMat.mainTexture = FxAssets.Glyph();
                    ink?.Destroy();
                    ink = null;
                }
                else
                {
                    if (ink == null)
                    {
                        ink = new GlyphInk();
                        if (!ink.Valid) { ink.Destroy(); ink = null; inkDone = true; }
                        else glyphMat.mainTexture = ink.Texture;
                    }
                    ink?.Draw(drawn);
                }
            }
            Vector3 at = sky - Vector3.up * 4f;
            bool on = grow > 0f && glyphGlow > 0f && !shattered;
            glyph.gameObject.SetActive(on);
            glyphInner.gameObject.SetActive(on);
            glyphHalo.gameObject.SetActive(on);
            if (!on) return;

            glyph.position = at;
            glyph.rotation = Quaternion.Euler(90f, spin, 0f);
            glyph.localScale = Vector3.one * size;
            glyphInner.position = at - Vector3.up * 0.05f;
            glyphInner.rotation = Quaternion.Euler(90f, -spin * 1.9f, 0f);
            glyphInner.localScale = Vector3.one * size * 0.5f;
            float innerOn = Smooth(Timeline.GlyphFull, Timeline.GlyphFull + 0.6f, t);
            glyphHalo.position = at + Vector3.up * 0.05f;
            glyphHalo.rotation = Quaternion.Euler(90f, 0f, 0f);
            glyphHalo.localScale = Vector3.one * size * (1.5f + 0.5f * charge);

            Color gc = Color.Lerp(HolyGold, Color.white, Mathf.Max(flashGlow * 0.7f, charge));
            glyphMat.color = new Color(gc.r, gc.g, gc.b, glyphGlow);
            glyphInnerMat.color = new Color(1f, 0.95f, 0.8f, glyphGlow * 0.9f * innerOn);
            glyphHaloMat.color = new Color(gc.r, gc.g, gc.b, glyphGlow * (0.28f * Ease(drawn) + 0.3f * flashGlow + 0.4f * charge));
        }

        // =====================================================================================
        //  Lightning
        // =====================================================================================

        /// <summary>A bolt from <paramref name="from"/> (on the glyph) to <paramref name="to"/> (the ground). The seed shapes it; its top bit marks the first bolt.</summary>
        public void Bolt(Vector3 from, Vector3 to, uint seed)
        {
            if (root == null) return;
            try
            {
                bool first = (seed & 0x80000000u) != 0;
                // the bolt leaps from the pointing fingertip (the server's start on the glyph is only for show)
                // the bolt leaps from the palm or one of the fingertips (the server's start on the glyph is only for show)
                if (hand != null && hand.Root.gameObject.activeSelf)
                {
                    int which = (int)((seed & 0x7FFFFFFF) % 7u);   // 0-1 palm (twice as likely), 2-6 thumb..little
                    if (which >= 2) which -= 1; else which = 0;
                    if (claw > 0.5f && hand.TryPoint(which, out Vector3 at)) from = which == 0 ? at - Vector3.up * 1.2f : at;
                    else if (pointing > 0.5f && hand.TryFingertip(out Vector3 tip)) from = tip;
                }
                SpawnBolt(from, to, seed, first ? 1.7f : 1.3f, 0.42f);

                lastBolt = Time.time;
                flash.transform.position = to + Vector3.up * 3f;
                impactFlash.position = to + Vector3.up * 0.6f;
                ModAudio.Play(FxAssets.Thunder, to, first ? 1f : 0.7f, Random.Range(0.85f, 1.12f), 12f);
                Sounds.Wwise(SoundEffect.LightbeamShotImpact, to);
                Sounds.Wwise(first ? SoundEffect.HugeExplosion : (boltCount % 2 == 0 ? SoundEffect.DynamiteStrikeHit : SoundEffect.SmallExplosion), to);
                boltCount++;
            }
            catch (System.Exception e)
            {
                Core.Log.Error("Couldn't draw a bolt: " + e);
            }
        }

        private BoltFx SpawnBolt(Vector3 from, Vector3 to, uint seed, float width, float life)
        {
            var b = new BoltFx { From = from, To = to, Seed = seed, Born = Time.time, Life = life, Go = new GameObject("Bolt") };
            b.Go.transform.SetParent(root.transform, false);
            b.Lines = new[]
            {
                Line(b.Go.transform, 2.4f * width, new Color(BoltBlue.r, BoltBlue.g, BoltBlue.b, 0.28f)),   // glow
                Line(b.Go.transform, 0.5f * width, new Color(0.95f, 0.97f, 1f, 1f)),                      // core
                Line(b.Go.transform, 0.2f * Mathf.Sqrt(width), new Color(0.85f, 0.92f, 1f, 0.9f)),        // branch
                Line(b.Go.transform, 0.16f * Mathf.Sqrt(width), new Color(0.85f, 0.92f, 1f, 0.8f)),       // branch
            };
            Shape(b, seed);
            bolts.Add(b);
            return b;
        }

        /// <summary>The final verdict (from the server): a pillar of lightning from the glyph's heart onto <paramref name="to"/>.</summary>
        public void Verdict(Vector3 from, Vector3 to, uint seed)
        {
            if (root == null) return;
            try
            {
                verdictTime = Time.time;
                verdictAt = to;
                // the pillar leaps from the jabbing fingertip
                if (hand != null && hand.Root.gameObject.activeSelf && hand.TryFingertip(out Vector3 tip)) from = tip;
                verdictFrom = from;
                var rng = new System.Random((int)(seed & 0x7FFFFFFF));
                // a braid of huge bolts, all from the glyph's middle
                for (int i = 0; i < 5; i++)
                {
                    Vector3 off = new Vector3((float)rng.NextDouble() - 0.5f, 0f, (float)rng.NextDouble() - 0.5f) * 2.5f;
                    SpawnBolt(from + off * 0.4f, to + off * 0.3f, (uint)rng.Next(), i == 0 ? 4.2f : 2.4f, 1.0f);
                }
                lastBolt = Time.time;
                flash.transform.position = to + Vector3.up * 4f;
                impactFlash.position = to + Vector3.up * 1f;
                // dust thrown outward
                if (dust != null)
                {
                    var ep = new ParticleSystem.EmitParams();
                    for (int i = 0; i < 90; i++)
                    {
                        float a = (float)(rng.NextDouble() * Mathf.PI * 2f);
                        Vector3 dir = new Vector3(Mathf.Cos(a), 0.12f + (float)rng.NextDouble() * 0.2f, Mathf.Sin(a));
                        ep.position = to + new Vector3(dir.x, 0f, dir.z) * 1.5f + Vector3.up * 0.6f;
                        ep.velocity = dir * (12f + (float)rng.NextDouble() * 12f);
                        ep.startSize = 4f + (float)rng.NextDouble() * 4f;
                        ep.startLifetime = 1.6f + (float)rng.NextDouble() * 1.2f;
                        ep.startColor = new Color(0.62f, 0.56f, 0.5f, 0.45f);
                        dust.Emit(ep, 1);
                    }
                }
                ModAudio.Play(FxAssets.Thunder, to, 1.8f, 0.72f, 10f);
                Sounds.Wwise(SoundEffect.HugeExplosion, to);
                Sounds.Wwise(SoundEffect.LightbeamShotImpact, to);
                if (Core.Verbose.Value) Core.Log.Msg("The final verdict!");
            }
            catch (System.Exception e)
            {
                Core.Log.Error("Couldn't draw the verdict: " + e);
            }
        }

        /// <summary>
        /// The glyph breaks as the palm pushes through it: it is cut into curved wedges (three rings of them), each
        /// showing its own piece of the glyph, which fly outward and down, tumbling, and fade.
        /// </summary>
        private void Shatter()
        {
            shattered = true;
            shatterTime = Time.time;
            try
            {
                if (shardMat == null) shardMat = Own(FxAssets.Unlit(new Color(HolyGold.r, HolyGold.g, HolyGold.b, 1f), FxAssets.Glyph(), 3005));
                Quaternion rot = Quaternion.Euler(90f, spin, 0f);
                Vector3 centre = GlyphCentre;
                var rng = new System.Random((int)(sky.x * 7f + sky.z * 3f));
                float[] edges = { 0f, 0.3f, 0.64f, 1f };
                int[] counts = { 5, 10, 16 };
                for (int ring = 0; ring < 3; ring++)
                {
                    float step = Mathf.PI * 2f / counts[ring];
                    float offset = (float)rng.NextDouble() * step;
                    for (int k = 0; k < counts[ring]; k++)
                    {
                        float a0 = offset + k * step, a1 = a0 + step;
                        float r0 = edges[ring], r1 = edges[ring + 1];
                        // corners in glyph space (-1..1), a little jagged
                        Vector2[] c =
                        {
                            Polar(a0, r0 * (0.95f + 0.1f * (float)rng.NextDouble())), Polar((a0 + a1) / 2f, r0),
                            Polar(a1, r0 * (0.95f + 0.1f * (float)rng.NextDouble())), Polar(a1, r1), Polar((a0 + a1) / 2f, r1 * (0.97f + 0.06f * (float)rng.NextDouble())), Polar(a0, r1),
                        };
                        Vector2 mid = Vector2.zero;
                        foreach (Vector2 v in c) mid += v;
                        mid /= c.Length;
                        var verts = new Vector3[c.Length + 1];
                        var uvs = new Vector2[c.Length + 1];
                        verts[0] = Vector3.zero;
                        uvs[0] = mid * 0.5f + Vector2.one * 0.5f;
                        for (int i = 0; i < c.Length; i++)
                        {
                            verts[i + 1] = new Vector3((c[i].x - mid.x) * 0.5f * glyphSize, (c[i].y - mid.y) * 0.5f * glyphSize, 0f);
                            uvs[i + 1] = c[i] * 0.5f + Vector2.one * 0.5f;
                        }
                        var tris = new int[c.Length * 3];
                        for (int i = 0; i < c.Length; i++) { tris[i * 3] = 0; tris[i * 3 + 1] = i + 1; tris[i * 3 + 2] = (i + 1) % c.Length + 1; }
                        var mesh = new Mesh { name = "Glyph Shard", vertices = verts, uv = uvs, triangles = tris };
                        var cols = new Color[verts.Length]; for (int i = 0; i < cols.Length; i++) cols[i] = Color.white; mesh.colors = cols;
                        mesh.RecalculateBounds();
                        shardMeshes.Add(mesh);

                        var go = new GameObject("Glyph Shard");
                        go.transform.SetParent(root.transform, false);
                        go.AddComponent<MeshFilter>().sharedMesh = mesh;
                        var mr = go.AddComponent<MeshRenderer>();
                        mr.sharedMaterial = shardMat;
                        mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                        mr.receiveShadows = false;
                        Vector3 world = centre + rot * new Vector3(mid.x * 0.5f * glyphSize, mid.y * 0.5f * glyphSize, 0f);
                        go.transform.position = world;
                        go.transform.rotation = rot;
                        Vector3 outward = world - centre;
                        outward.y = 0f;
                        outward = outward.sqrMagnitude > 0.01f ? outward.normalized : Random.insideUnitSphere;
                        shards.Add(new Shard
                        {
                            T = go.transform,
                            Vel = outward * (5f + 7f * (float)rng.NextDouble()) + Vector3.up * (1.5f - 4f * (float)rng.NextDouble()),
                            Spin = new Vector3((float)rng.NextDouble() - 0.5f, (float)rng.NextDouble() - 0.5f, (float)rng.NextDouble() - 0.5f) * 400f,
                        });
                    }
                }
                lastBolt = Time.time;   // a flash
                flash.transform.position = centre;
                ModAudio.Play(FxAssets.Shatter, centre, 1.4f, 1f, 6f);
                if (Core.Verbose.Value) Core.Log.Msg($"The glyph shatters into {shards.Count} pieces.");
            }
            catch (System.Exception e)
            {
                Core.Log.Error("Couldn't shatter the glyph: " + e);
            }
        }

        private static Vector2 Polar(float a, float r) => new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * r;

        private void UpdateShards(float dt)
        {
            if (shards.Count == 0) return;
            float age = Time.time - shatterTime;
            if (age > 2.2f)
            {
                foreach (Shard s in shards) if (s.T != null) Destroy(s.T.gameObject);
                shards.Clear();
                return;
            }
            foreach (Shard s in shards)
            {
                if (s.T == null) continue;
                s.Vel += Physics.gravity * 0.45f * dt;
                s.Vel *= 1f - 0.4f * dt;
                s.T.position += s.Vel * dt;
                s.T.Rotate(s.Spin * dt, Space.Self);
            }
            Color c = Color.Lerp(Color.white, HolyGold, Mathf.Clamp01(age / 0.4f));
            c.a = 1f - Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((age - 0.5f) / 1.7f));
            shardMat.color = c;
        }

        private void UpdateVerdict(Vector3 cam)
        {
            float age = Time.time - verdictTime;
            bool on = age >= 0f && age < 2f;
            pillar.gameObject.SetActive(on && age < 1.1f);
            shock.gameObject.SetActive(on);
            shock2.gameObject.SetActive(on && age > 0.15f);
            if (!on) return;
            Vector3 from = verdictFrom;
            Vector3 mid = (from + verdictAt) * 0.5f;
            float height = Mathf.Max(4f, from.y - verdictAt.y) + 8f;
            Vector3 toCam = cam - mid;
            toCam.y = 0f;
            if (toCam.sqrMagnitude < 0.01f) toCam = Vector3.forward;
            pillar.position = mid;
            pillar.rotation = Quaternion.LookRotation(-toCam.normalized, Vector3.up);
            float pw = Mathf.Clamp01(1f - age / 1.1f);
            pillar.localScale = new Vector3(10f * (0.6f + 0.4f * pw), height, 1f);
            SetAlpha(pillarMat, 0.95f * pw * pw);

            float s1 = Ease(Mathf.Clamp01(age / 1.3f));
            shock.position = verdictAt + Vector3.up * 0.4f;
            shock.rotation = Quaternion.Euler(90f, 0f, 0f);
            shock.localScale = Vector3.one * Mathf.Lerp(3f, radius * 5f + 24f, s1);
            SetAlpha(shockMat, 0.9f * (1f - s1));
            float s2 = Ease(Mathf.Clamp01((age - 0.15f) / 1.8f));
            shock2.position = verdictAt + Vector3.up * 0.3f;
            shock2.rotation = Quaternion.Euler(90f, 0f, 0f);
            shock2.localScale = Vector3.one * Mathf.Lerp(2f, radius * 3.5f + 16f, s2);
            SetAlpha(shock2Mat, 0.6f * (1f - s2));
        }

        private void UpdateBolts(Vector3 cam, float flashGlow)
        {
            for (int i = bolts.Count - 1; i >= 0; i--)
            {
                BoltFx b = bolts[i];
                float age = (Time.time - b.Born) * (0.42f / b.Life);   // big bolts play the same flicker, slower
                if (age > 0.42f) { Destroy(b.Go); bolts.RemoveAt(i); continue; }
                if (!b.Reshaped && age > 0.09f) { b.Reshaped = true; Shape(b, b.Seed * 2654435761u + 1u); }   // the flicker
                float a = age < 0.12f ? 1f : Mathf.Clamp01(1f - (age - 0.12f) / 0.3f);
                if (age > 0.05f && age < 0.09f) a *= 0.35f;   // a quick blink between the two strokes
                for (int k = 0; k < b.Lines.Length; k++)
                {
                    LineRenderer l = b.Lines[k];
                    Color c = l.startColor;
                    c.a = (k == 0 ? 0.28f : 1f) * a;
                    l.startColor = c;
                    l.endColor = c;
                }
            }
            bool bigFlash = Time.time - verdictTime < 0.6f;
            flash.intensity = (bigFlash ? 20f : 7f) * flashGlow;
            impactFlash.gameObject.SetActive(flashGlow > 0f);
            impactFlash.rotation = Quaternion.LookRotation(impactFlash.position - cam, Vector3.up);
            impactFlash.localScale = Vector3.one * (5f + 4f * (1f - flashGlow)) * (bigFlash ? 3f : 1f);
            SetAlpha(impactFlashMat, 0.9f * flashGlow);
        }

        private static LineRenderer Line(Transform parent, float width, Color color)
        {
            var go = new GameObject("Line");
            go.transform.SetParent(parent, false);
            var l = go.AddComponent<LineRenderer>();
            l.useWorldSpace = true;
            l.sharedMaterial = BoltMaterial();
            l.widthMultiplier = width;
            l.widthCurve = new AnimationCurve(new Keyframe(0f, 1f), new Keyframe(1f, 0.55f));
            l.startColor = color;
            l.endColor = color;
            l.numCapVertices = 2;
            l.numCornerVertices = 1;
            l.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            l.receiveShadows = false;
            return l;
        }

        private static Material boltMat;
        private static Material BoltMaterial() => boltMat != null ? boltMat : (boltMat = FxAssets.Unlit(Color.white, null, 3100));

        /// <summary>Zig-zags the main stroke (glow and core share it) and throws two branches off it.</summary>
        private static void Shape(BoltFx b, uint seed)
        {
            var rng = new System.Random((int)(seed & 0x7FFFFFFF));
            Vector3 dir = b.To - b.From;
            float len = dir.magnitude;
            if (len < 0.1f) return;
            Vector3 fwd = dir / len;
            Vector3 side = Vector3.Cross(fwd, Vector3.up);
            if (side.sqrMagnitude < 0.01f) side = Vector3.right;
            side.Normalize();
            Vector3 side2 = Vector3.Cross(fwd, side);

            const int n = 26;
            var pts = new Vector3[n];
            float ox = 0f, oy = 0f, amp = len * 0.045f;
            for (int i = 0; i < n; i++)
            {
                float t = (float)i / (n - 1);
                ox = ox * 0.6f + ((float)rng.NextDouble() * 2f - 1f) * amp;
                oy = oy * 0.6f + ((float)rng.NextDouble() * 2f - 1f) * amp;
                float taper = Mathf.Sin(Mathf.PI * t);
                pts[i] = b.From + dir * t + (side * ox + side2 * oy) * taper;
            }
            pts[0] = b.From;
            pts[n - 1] = b.To;
            b.Lines[0].positionCount = n;
            b.Lines[0].SetPositions(pts);
            b.Lines[1].positionCount = n;
            b.Lines[1].SetPositions(pts);

            for (int k = 2; k < 4; k++)
            {
                int at = 5 + rng.Next(12);
                float blen = len * (0.18f + (float)rng.NextDouble() * 0.17f);
                Vector3 bdir = (fwd + side * ((float)rng.NextDouble() * 1.4f - 0.7f) + side2 * ((float)rng.NextDouble() * 1.4f - 0.7f)).normalized;
                const int m = 9;
                var bp = new Vector3[m];
                float bx = 0f, by = 0f, bamp = blen * 0.08f;
                for (int i = 0; i < m; i++)
                {
                    float t = (float)i / (m - 1);
                    bx = bx * 0.6f + ((float)rng.NextDouble() * 2f - 1f) * bamp;
                    by = by * 0.6f + ((float)rng.NextDouble() * 2f - 1f) * bamp;
                    bp[i] = pts[at] + bdir * blen * t + (side * bx + side2 * by) * t;
                }
                b.Lines[k].positionCount = m;
                b.Lines[k].SetPositions(bp);
            }
        }

        // =====================================================================================
        //  Helpers
        // =====================================================================================

        private static void SetAlpha(Material m, float a)
        {
            if (m == null) return;
            Color c = m.color;
            c.a = a;
            m.color = c;
        }

        private static float Smooth(float a, float b, float t) => Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((t - a) / Mathf.Max(0.0001f, b - a)));
        private static float Ease(float x) => 1f - (1f - x) * (1f - x) * (1f - x);
        private static float BackOut(float x)
        {
            if (x <= 0f) return 0f;
            const float s = 1.6f;
            float u = x - 1f;
            return 1f + u * u * ((s + 1f) * u + s);
        }
    }
}

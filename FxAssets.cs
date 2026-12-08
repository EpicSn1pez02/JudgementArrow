using System;
using UnityEngine;

namespace JudgementArrow
{
    /// <summary>Materials, textures, meshes and sounds made in code, once, and shared by every storm (client).</summary>
    internal static class FxAssets
    {
        // =====================================================================================
        //  Materials
        // =====================================================================================

        private static Shader ui, colored;
        private static bool logged;

        /// <summary>An unlit see-through material (UI/Default: texture x vertex colour x tint, no depth writes).</summary>
        public static Material Unlit(Color color, Texture tex, int queue = 3000)
        {
            if (ui == null) ui = Shader.Find("UI/Default") ?? Shader.Find("Sprites/Default");
            var m = new Material(ui) { name = "Judgement Fx", color = color, renderQueue = queue };
            if (tex != null) m.mainTexture = tex;
            return m;
        }

        /// <summary>
        /// Vertex-coloured solid that writes depth and hides its own back faces (Unity's built-in Internal-Colored), for
        /// the hand. Falls back to <see cref="Unlit"/> if the game doesn't ship that shader.
        /// </summary>
        /// <param name="zWrite">
        /// Off for anything see-through that sits inside the clouds (the sleeve): a faded surface that still writes depth
        /// cuts the cloud puffs behind it, leaving a hand-shaped hole in the clouds.
        /// </param>
        public static Material Solid(Color tint, bool zWrite = true, int queue = 3000)
        {
            Shader s = ColoredShader();
            if (s == null) return Unlit(tint, null, queue);
            var m = new Material(s) { name = "Judgement Hand", color = tint, renderQueue = queue };
            m.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
            m.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            m.SetInt("_Cull", (int)UnityEngine.Rendering.CullMode.Back);
            m.SetInt("_ZWrite", zWrite ? 1 : 0);
            m.SetInt("_ZTest", (int)UnityEngine.Rendering.CompareFunction.LessEqual);
            return m;
        }

        /// <summary>
        /// Fades a <see cref="Solid"/> material, and stops it writing depth while it's see-through so the clouds behind it
        /// still draw (otherwise a fading hand leaves its outline cut into the clouds).
        /// </summary>
        public static void Fade(Material m, float alpha, bool canWriteDepth = true)
        {
            if (m == null) return;
            m.color = new Color(1f, 1f, 1f, alpha);
            if (m.HasProperty("_ZWrite")) m.SetInt("_ZWrite", canWriteDepth && alpha >= 0.99f ? 1 : 0);
        }

        /// <summary>Drawn over everything (no depth test), for the red X: you see it through hills and trees.</summary>
        public static Material OnTop(Color tint)
        {
            Shader s = ColoredShader();
            if (s == null)
            {
                Material f = Unlit(tint, null, 4000);
                f.SetInt("unity_GUIZTestMode", (int)UnityEngine.Rendering.CompareFunction.Always);
                return f;
            }
            var m = new Material(s) { name = "Judgement X", color = tint, renderQueue = 4000 };
            m.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
            m.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            m.SetInt("_Cull", (int)UnityEngine.Rendering.CullMode.Off);
            m.SetInt("_ZWrite", 0);
            m.SetInt("_ZTest", (int)UnityEngine.Rendering.CompareFunction.Always);
            return m;
        }

        private static Shader ColoredShader()
        {
            if (colored == null) colored = Shader.Find("Hidden/Internal-Colored");
            if (!logged)
            {
                logged = true;
                Core.Log.Msg(colored != null ? "Hand and X use Hidden/Internal-Colored." : "Hidden/Internal-Colored isn't in this game: hand and X use UI/Default (the X may hide behind hills).");
            }
            return colored;
        }

        // =====================================================================================
        //  Meshes
        // =====================================================================================

        private static Mesh quad;

        /// <summary>A unit quad facing +Z.</summary>
        public static Mesh Quad()
        {
            if (quad != null) return quad;
            quad = new Mesh { name = "Judgement Quad" };
            quad.vertices = new[] { new Vector3(-0.5f, -0.5f, 0f), new Vector3(0.5f, -0.5f, 0f), new Vector3(0.5f, 0.5f, 0f), new Vector3(-0.5f, 0.5f, 0f) };
            quad.uv = new[] { new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(0f, 1f) };
            quad.colors = new[] { Color.white, Color.white, Color.white, Color.white };
            quad.triangles = new[] { 0, 2, 1, 0, 3, 2 };
            quad.RecalculateNormals();
            quad.RecalculateBounds();
            return quad;
        }

        public static GameObject QuadObject(string name, Transform parent, Material mat)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.AddComponent<MeshFilter>().sharedMesh = Quad();
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            return go;
        }

        // =====================================================================================
        //  Textures
        // =====================================================================================

        private static Texture2D halo;
        private static Texture2D[] puffs;
        private static Texture2D glyph, groundGlyph, ring, streak;
        public const int GlyphSize = 512;
        private static byte[] glyphInk, glyphWhen;
        /// <summary>The great glyph's ink (alpha) and the time each pixel is drawn (0..255), for <see cref="GlyphInk"/>.</summary>
        public static byte[] GlyphAlpha { get { Glyph(); return glyphInk; } }
        public static byte[] GlyphWhen { get { Glyph(); return glyphWhen; } }
        /// <summary>How far round the fingertip the glyph appears as it passes (glyph space, where the glyph is -1..1).</summary>
        private const float PenBrush = 0.15f;

        /// <summary>Where the finger is on the great glyph (glyph space, -1..1) when it is <paramref name="progress"/> (0..1) drawn.</summary>
        public static Vector2 GlyphPen(float progress) => PenPath(Mathf.Clamp01(progress));

        /// <summary>
        /// The finger's route while it fills the glyph in: fourteen loops travelling clockwise round the outer band (the
        /// rings and runes), then nine round the middle (beads, suns, moons), then a spiral into the centre (the sigil).
        /// </summary>
        private static Vector2 PenPath(float s)
        {
            if (s < 0.5f) return Looping(s / 0.5f, 0.80f, 0.145f, 14f);
            if (s < 0.85f) return Looping((s - 0.5f) / 0.35f, 0.45f, 0.135f, 9f);
            float u = (s - 0.85f) / 0.15f;
            float r = Mathf.Lerp(0.27f, 0.02f, u);   // (these sizes leave nothing of the glyph unvisited)
            float a = Mathf.PI / 2f - u * Mathf.PI * 2f * 2.5f;
            return new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * r;
        }

        private static Vector2 Looping(float u, float ring, float loop, float loops)
        {
            float a = Mathf.PI / 2f - u * Mathf.PI * 2f;          // the loops' centre goes round clockwise from the top
            float ph = u * loops * Mathf.PI * 2f;                  // each loop turns the other way
            return new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * ring + new Vector2(Mathf.Cos(ph), Mathf.Sin(ph)) * loop;
        }

        /// <summary>A soft bright ring (the verdict's shockwave).</summary>
        public static Texture2D Ring()
        {
            if (ring != null) return ring;
            const int n = 256;
            var px = new Color32[n * n];
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float r = new Vector2((x + 0.5f) / n * 2f - 1f, (y + 0.5f) / n * 2f - 1f).magnitude;
                    float a = Mathf.Exp(-Mathf.Pow((r - 0.86f) / 0.05f, 2f)) + 0.35f * Mathf.Exp(-Mathf.Pow((r - 0.78f) / 0.12f, 2f));
                    if (r > 1f) a = 0f;
                    px[y * n + x] = new Color32(255, 255, 255, (byte)(Mathf.Clamp01(a) * 255f));
                }
            ring = MakeTexture("Judgement Ring", n, px, true);
            return ring;
        }

        /// <summary>A thin soft vertical streak (a raindrop, stretched by its speed).</summary>
        public static Texture2D Streak()
        {
            if (streak != null) return streak;
            const int n = 64;
            var px = new Color32[n * n];
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float u = (x + 0.5f) / n * 2f - 1f, v = (y + 0.5f) / n * 2f - 1f;
                    float a = Mathf.Exp(-u * u / 0.04f) * Mathf.Clamp01(1f - v * v);
                    px[y * n + x] = new Color32(255, 255, 255, (byte)(Mathf.Clamp01(a) * 255f));
                }
            streak = MakeTexture("Judgement Streak", n, px, true);
            return streak;
        }

        /// <summary>A soft round glow.</summary>
        public static Texture2D Halo()
        {
            if (halo != null) return halo;
            const int n = 64;
            var px = new Color32[n * n];
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float r = new Vector2((x + 0.5f) / n * 2f - 1f, (y + 0.5f) / n * 2f - 1f).magnitude;
                    float a = Mathf.Clamp01(1f - r);
                    px[y * n + x] = new Color32(255, 255, 255, (byte)(a * a * 255f));
                }
            halo = MakeTexture("Judgement Halo", n, px, false);
            return halo;
        }

        /// <summary>Three billowy cloud puffs: clumps of soft blobs with fractal noise, lighter on top.</summary>
        public static Texture2D Puff(int i)
        {
            if (puffs == null)
            {
                puffs = new Texture2D[3];
                for (int k = 0; k < 3; k++) puffs[k] = MakePuff(k);
            }
            return puffs[Mathf.Abs(i) % 3];
        }

        private static Texture2D MakePuff(int seed)
        {
            const int n = 128;
            var rng = new System.Random(1234 + seed * 77);
            int blobs = 9 + seed;
            var centers = new Vector3[blobs];
            for (int b = 0; b < blobs; b++)
            {
                float a = (float)rng.NextDouble() * Mathf.PI * 2f, d = (float)rng.NextDouble() * 0.42f;
                centers[b] = new Vector3(Mathf.Cos(a) * d, Mathf.Sin(a) * d * 0.7f, 0.26f + (float)rng.NextDouble() * 0.22f);
            }
            var px = new Color32[n * n];
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float u = (x + 0.5f) / n * 2f - 1f, v = (y + 0.5f) / n * 2f - 1f;
                    float dens = 0f;
                    foreach (Vector3 c in centers)
                    {
                        float d = new Vector2(u - c.x, v - c.y).magnitude / c.z;
                        dens = Mathf.Max(dens, 1f - d);
                    }
                    float noise = Fbm(u * 3.1f + seed * 5.3f, v * 3.1f - seed * 2.1f);
                    // dense and solid in the middle, billowy at the edges
                    float a = Mathf.Clamp01((dens + (noise - 0.5f) * 0.45f) * 3.4f);
                    a *= Mathf.Clamp01((1f - new Vector2(u, v).magnitude) * 3.5f);   // never a hard square edge
                    float shade = Mathf.Lerp(0.62f, 1f, Mathf.Clamp01(v * 0.6f + 0.5f + (noise - 0.5f) * 0.6f));
                    byte g = (byte)(shade * 255f);
                    px[y * n + x] = new Color32(g, g, g, (byte)(a * 255f));
                }
            return MakeTexture("Judgement Cloud " + seed, n, px, true);
        }

        /// <summary>
        /// The great glyph, in the spirit of Witch Hat Atelier's drawn spells: a double outer ring with 24 seeded runes,
        /// a ticked ring, twelve beads, four small suns on double spokes, crescents on the diagonals, dotted arcs and a
        /// lightning sigil in a double centre ring. No star shapes. White with soft edges; the material tints it.
        /// </summary>
        public static Texture2D Glyph()
        {
            if (glyph != null) return glyph;
            glyphWhen = new byte[GlyphSize * GlyphSize];
            glyph = MakeGlyph("Judgement Glyph", GlyphSize, 24, 11, true, glyphWhen);
            return glyph;
        }

        /// <summary>The ground mark under the storm: a simpler glyph (runes, rings and the four suns).</summary>
        public static Texture2D GroundGlyph()
        {
            if (groundGlyph != null) return groundGlyph;
            groundGlyph = MakeGlyph("Judgement Ground Glyph", 256, 16, 29, false);
            return groundGlyph;
        }

        private struct Stroke { public Vector2 A, B; }

        private static Texture2D MakeGlyph(string name, int n, int runeCount, int seed, bool detail, byte[] whenOut = null)
        {
            // Each rune is 2-4 strokes inside its own little box (x across the band, y along the radius), from a seed.
            var rng = new System.Random(seed);
            var runes = new Stroke[runeCount][];
            Vector2[] grid = { new Vector2(-0.8f, -0.8f), new Vector2(0f, -0.8f), new Vector2(0.8f, -0.8f), new Vector2(-0.8f, 0f), new Vector2(0f, 0f),
                               new Vector2(0.8f, 0f), new Vector2(-0.8f, 0.8f), new Vector2(0f, 0.8f), new Vector2(0.8f, 0.8f) };
            for (int i = 0; i < runeCount; i++)
            {
                int strokes = 2 + rng.Next(3);
                runes[i] = new Stroke[strokes];
                // A spine down the middle most of the time, then random strokes between grid points.
                int k = 0;
                if (rng.Next(3) != 0) runes[i][k++] = new Stroke { A = new Vector2(0f, -0.85f), B = new Vector2(0f, 0.85f) };
                for (; k < strokes; k++)
                {
                    Vector2 a = grid[rng.Next(9)], b = grid[rng.Next(9)];
                    if (a == b) b = grid[(Array.IndexOf(grid, a) + 4) % 9];
                    runes[i][k] = new Stroke { A = a, B = b };
                }
            }

            const float outer = 0.95f, outer2 = 0.89f, bandIn = 0.74f, ringIn = 0.70f, beadR = 0.62f, core = 0.22f, core2 = 0.17f;
            float aa = 2.2f / n;   // edge softness: about a pixel

            // Four small suns on the main axes, joined to the centre ring and the bead ring by double spokes.
            const float nodeAt = 0.42f, nodeR = 0.08f;
            var axes = new Vector2[4];
            for (int i = 0; i < 4; i++) axes[i] = new Vector2(Mathf.Cos(i * Mathf.PI / 2f + Mathf.PI / 2f), Mathf.Sin(i * Mathf.PI / 2f + Mathf.PI / 2f));
            // Crescents on the diagonals, opening outward.
            var diag = new Vector2[4];
            for (int i = 0; i < 4; i++) diag[i] = new Vector2(Mathf.Cos(i * Mathf.PI / 2f + Mathf.PI / 4f), Mathf.Sin(i * Mathf.PI / 2f + Mathf.PI / 4f));
            // The centre sigil: a lightning stroke.
            Vector2[] bolt = { new Vector2(0.035f, 0.13f), new Vector2(-0.045f, 0.01f), new Vector2(0.035f, 0.01f), new Vector2(-0.03f, -0.13f) };

            var px = new Color32[n * n];
            float seg = Mathf.PI * 2f / runeCount;
            // Each stroke has its own time slot (0..1), one after another, in the order the finger draws them: the four
            // rings swept round clockwise, the runes one by one, the ticks, the bead ring and beads, the centre rings,
            // each spoke, each sun, each moon, the dotted arcs, and the sigil last. A pixel takes the time of the stroke
            // that gives it most ink (see GlyphInk); GlyphPen follows the slots.
            float ia = 0f, iw = 0f;
            void Ink(float v, float when) { if (v > ia) { ia = v; iw = when; } }
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    var p = new Vector2((x + 0.5f) / n * 2f - 1f, (y + 0.5f) / n * 2f - 1f);
                    float r = p.magnitude;
                    if (r > 1f) { px[y * n + x] = new Color32(255, 255, 255, 0); continue; }
                    float ang = Mathf.Atan2(p.y, p.x);
                    ia = 0f; iw = 0f;
                    float sweep = Mathf.Repeat(Mathf.PI / 2f - ang, Mathf.PI * 2f) / (Mathf.PI * 2f);   // clockwise from the top
                    Ink(Line(Mathf.Abs(r - outer), 0.012f, aa), 0.07f * sweep);
                    Ink(Line(Mathf.Abs(r - outer2), 0.006f, aa), 0.07f + 0.05f * sweep);
                    Ink(Line(Mathf.Abs(r - bandIn), 0.006f, aa), 0.12f + 0.05f * sweep);
                    Ink(Line(Mathf.Abs(r - ringIn), detail ? 0.010f : 0.008f, aa), 0.17f + 0.05f * sweep);
                    Ink(Line(Mathf.Abs(r - core), 0.008f, aa), 0.65f + 0.03f * sweep);

                    // Suns on the four main spokes.
                    for (int i = 0; i < 4; i++)
                    {
                        Vector2 ax = axes[i], perp = new Vector2(-ax.y, ax.x), c = ax * nodeAt;
                        float along = Vector2.Dot(p, ax), side = Vector2.Dot(p, perp);
                        // double spokes, broken around the sun
                        if ((along > core && along < nodeAt - nodeR * 1.7f) || (along > nodeAt + nodeR * 1.7f && along < beadR - 0.035f))
                            Ink(Line(Mathf.Abs(Mathf.Abs(side) - 0.018f), 0.0035f, aa), 0.70f + 0.012f * i + 0.012f * Mathf.InverseLerp(core, beadR, along));
                        // a sun: a ring with a solid core, crowned by sixteen rays (long and short in turn)
                        Vector2 rel = p - c;
                        float nd = rel.magnitude;
                        if (nd > nodeR + 0.05f) continue;
                        if (nd < nodeR + 0.01f) ia = Mathf.Min(ia, 0.12f);   // the spokes stop at the sun
                        Ink(Line(Mathf.Abs(nd - nodeR * 0.62f), 0.006f, aa), 0.75f + 0.02f * i);
                        Ink(Line(nd, nodeR * 0.3f, aa), 0.755f + 0.02f * i);
                        if (detail) Ink(Line(Mathf.Abs(nd - nodeR * 0.82f), 0.003f, aa), 0.76f + 0.02f * i);
                        const float rayStep = Mathf.PI / 8f;
                        float ra = Mathf.Atan2(rel.y, rel.x) - Mathf.Atan2(ax.y, ax.x);
                        float rl = Mathf.Repeat(ra + rayStep / 2f, rayStep) - rayStep / 2f;
                        int rayIndex = Mathf.RoundToInt(Mathf.Repeat(ra, Mathf.PI * 2f) / rayStep) % 16;
                        float rayEnd = nodeR * (rayIndex % 2 == 0 ? 1.55f : 1.25f);
                        if (nd > nodeR * 0.95f && nd < rayEnd)
                        {
                            float taper = 1f - (nd - nodeR * 0.95f) / (rayEnd - nodeR * 0.95f);
                            Ink(Line(Mathf.Abs(rl) * nd, 0.0015f + 0.0045f * taper, aa), 0.765f + 0.02f * i);
                        }
                    }

                    if (detail)
                    {
                        Ink(Line(Mathf.Abs(r - core2), 0.005f, aa), 0.68f + 0.02f * sweep);
                        // Twelve beads (small circles with a dot) on a thin ring.
                        Ink(Line(Mathf.Abs(r - beadR), 0.004f, aa), 0.54f + 0.04f * sweep);
                        const float beadStep = Mathf.PI / 6f;
                        float bl = Mathf.Repeat(ang + beadStep / 2f, beadStep) - beadStep / 2f;
                        if (Mathf.Abs(r - beadR) < 0.06f)
                        {
                            Vector2 bc = new Vector2(Mathf.Cos(ang - bl), Mathf.Sin(ang - bl)) * beadR;
                            float bd = (p - bc).magnitude;
                            if (bd < 0.026f) ia = 0f;   // the thin ring doesn't run through the bead
                            Ink(Line(Mathf.Abs(bd - 0.032f), 0.005f, aa), 0.58f + 0.07f * sweep);
                            Ink(Line(bd, 0.010f, aa), 0.58f + 0.07f * sweep);
                        }
                        // Ticks between the inner ring and the rune band.
                        if (r > ringIn && r < bandIn)
                        {
                            const float tick = Mathf.PI / 36f;
                            float tl = Mathf.Repeat(ang + tick / 2f, tick) - tick / 2f;
                            Ink(Line(Mathf.Abs(tl) * r, 0.003f, aa), 0.48f + 0.06f * sweep);
                        }
                        // Crescents on the diagonals.
                        for (int i = 0; i < 4; i++)
                        {
                            Vector2 c = diag[i] * 0.43f;
                            if ((p - c).sqrMagnitude > 0.012f) continue;
                            float d = Mathf.Max((p - c).magnitude - 0.075f, -((p - (c + diag[i] * 0.035f)).magnitude - 0.068f));
                            Ink(Line(Mathf.Abs(d), 0.005f, aa), 0.83f + 0.015f * i);
                            Ink(Line((p - (c - diag[i] * 0.105f)).magnitude, 0.009f, aa), 0.835f + 0.015f * i);   // a dot inside the curve
                        }
                        // Dotted arcs between the nodes and crescents.
                        if (Mathf.Abs(r - 0.52f) < 0.02f)
                        {
                            const float dot = Mathf.PI / 40f;
                            float quarter = Mathf.Repeat(ang, Mathf.PI / 4f) - Mathf.PI / 8f;   // 0 halfway between a node and a crescent
                            if (Mathf.Abs(quarter) < Mathf.PI / 16f)
                            {
                                float dl = Mathf.Repeat(ang + dot / 2f, dot) - dot / 2f;
                                Ink(Line(new Vector2(dl * r, r - 0.52f).magnitude, 0.006f, aa), 0.89f + 0.05f * sweep);
                            }
                        }
                        // The lightning sigil in the centre.
                        if (r < core2)
                            for (int i = 0; i < bolt.Length - 1; i++)
                                Ink(Line(Segment(p, bolt[i], bolt[i + 1]), 0.009f, aa), 0.94f + 0.02f * i);
                    }
                    // Runes in the band between the outer rings.
                    if (r > bandIn && r < outer2)
                    {
                        float shifted = Mathf.Repeat(ang + seg / 2f, Mathf.PI * 2f);
                        int idx = Mathf.Min(runeCount - 1, Mathf.FloorToInt(shifted / seg));
                        float local = shifted - (idx + 0.5f) * seg;   // angle from the rune's middle
                        float mid = (bandIn + outer2) / 2f, half = (outer2 - bandIn) / 2f * 0.72f;
                        var q = new Vector2(local * r / half, (r - mid) / half);   // the rune's box, -1..1
                        if (Mathf.Abs(q.x) < 1.2f)
                            foreach (Stroke s in runes[idx])
                                Ink(Line(Segment(q, s.A, s.B) * half, 0.007f, aa), 0.22f + 0.26f * idx / runeCount);
                    }
                    // A faint fill so the glyph reads as a disc of light.
                    if (r < outer) Ink(0.05f + 0.07f * (1f - r), 0.99f);
                    px[y * n + x] = new Color32(255, 255, 255, (byte)(Mathf.Clamp01(ia) * 255f));
                    if (whenOut != null) whenOut[y * n + x] = (byte)(Mathf.Clamp01(iw) * 255f);
                }
            if (whenOut != null)
            {
                glyphInk = new byte[px.Length];
                for (int i = 0; i < px.Length; i++) glyphInk[i] = px[i].a;
                // The finger fills the glyph in by sweeping loops over it (see PenPath): each pixel appears the first
                // time the brush around the fingertip passes over it.
                for (int i = 0; i < whenOut.Length; i++) whenOut[i] = 255;
                const int steps = 3000;
                float brush = PenBrush * n / 2f;
                int rb = Mathf.CeilToInt(brush);
                for (int k = 0; k <= steps; k++)
                {
                    float sTime = (float)k / steps;
                    Vector2 pp = PenPath(sTime);
                    float cx = (pp.x + 1f) * n / 2f - 0.5f, cy = (pp.y + 1f) * n / 2f - 0.5f;
                    byte at = (byte)Mathf.Min(254, Mathf.RoundToInt(sTime * 254f));
                    int x0 = Mathf.Max(0, (int)cx - rb), x1 = Mathf.Min(n - 1, (int)cx + rb);
                    int y0 = Mathf.Max(0, (int)cy - rb), y1 = Mathf.Min(n - 1, (int)cy + rb);
                    for (int y = y0; y <= y1; y++)
                        for (int x = x0; x <= x1; x++)
                        {
                            int i = y * n + x;
                            if (whenOut[i] != 255) continue;
                            float dx = x - cx, dy = y - cy;
                            if (dx * dx + dy * dy <= brush * brush) whenOut[i] = at;
                        }
                }
            }
            return MakeTexture(name, n, px, true);
        }

        private static float Line(float distance, float halfWidth, float soft) => Mathf.Clamp01(1f - (distance - halfWidth) / soft);

        private static float Segment(Vector2 p, Vector2 a, Vector2 b)
        {
            Vector2 ab = b - a;
            float t = ab.sqrMagnitude > 1e-6f ? Mathf.Clamp01(Vector2.Dot(p - a, ab) / ab.sqrMagnitude) : 0f;
            return (p - (a + ab * t)).magnitude;
        }

        private static float Fbm(float x, float y)
        {
            float s = 0f, amp = 0.5f;
            for (int o = 0; o < 4; o++)
            {
                s += amp * Mathf.PerlinNoise(x, y);
                x *= 2.03f; y *= 2.03f; amp *= 0.5f;
            }
            return s / 0.9375f;
        }

        private static Texture2D MakeTexture(string name, int n, Color32[] px, bool mips)
        {
            var t = new Texture2D(n, n, TextureFormat.RGBA32, mips) { name = name, wrapMode = TextureWrapMode.Clamp };
            t.SetPixels32(px);
            t.Apply(mips, true);
            return t;
        }

        // =====================================================================================
        //  Sounds made in code (played through Wwise by ModAudio)
        // =====================================================================================

        public const int Rate = 22050;
        private static float[] thunder, cloudRumble, choir, godGrunt, gong, rain, shatter;

        /// <summary>A lightning crack and its rolling thunder: a sharp noise snap, then low swells dying away.</summary>
        public static float[] Thunder
        {
            get
            {
                if (thunder != null) return thunder;
                var data = new float[(int)(Rate * 3.2f)];
                var rng = new System.Random(99);
                float lp1 = 0f, lp2 = 0f, hp = 0f, prev = 0f;
                for (int i = 0; i < data.Length; i++)
                {
                    double t = (double)i / Rate;
                    float white = (float)rng.NextDouble() * 2f - 1f;
                    // the crack: bright noise, gone in a tenth of a second
                    hp = 0.6f * (hp + white - prev);
                    prev = white;
                    double crack = hp * Math.Exp(-t * 30.0) * 1.4;
                    // the roll: twice-smoothed noise, swelling a few times as the sound comes off the hills
                    lp1 += (white - lp1) * 0.035f;
                    lp2 += (lp1 - lp2) * 0.05f;
                    double swell = Math.Exp(-t * 1.1) * (0.6 + 0.4 * Math.Sin(t * 7.0) * Math.Sin(t * 2.3 + 1.0));
                    double roll = lp2 * 9.0 * swell * Math.Min(1.0, t / 0.04);
                    data[i] = Clamp((crack + roll) * 0.9);
                }
                Normalize(data, 0.95f);
                thunder = data;
                return thunder;
            }
        }

        /// <summary>
        /// The clouds rolling in (about 5 s): a deep, rolling roar that builds as they pile up, with slow swells like
        /// distant thunder rolling around inside them and a few soft far-off cracks, then dies away.
        /// </summary>
        public static float[] CloudRumble
        {
            get
            {
                if (cloudRumble != null) return cloudRumble;
                float total = 5.2f;
                var data = new float[(int)(Rate * total)];
                var rng = new System.Random(5);
                float lp1 = 0f, lp2 = 0f, lp3 = 0f, air1 = 0f, air2 = 0f;
                double[] swells = { 0.6, 1.5, 2.3, 3.1, 3.8 };   // rolls of distant thunder
                for (int i = 0; i < data.Length; i++)
                {
                    double t = (double)i / Rate;
                    float white = (float)rng.NextDouble() * 2f - 1f;
                    // the deep body: thrice-smoothed noise (very low), plus a softer airy layer (the wind of the clouds)
                    lp1 += (white - lp1) * 0.018f;
                    lp2 += (lp1 - lp2) * 0.025f;
                    lp3 += (lp2 - lp3) * 0.04f;
                    air1 += (white - air1) * 0.12f;
                    air2 += (air1 - air2) * 0.2f;
                    double build = Math.Min(1.0, t / 2.6) * Math.Min(1.0, (total - t) / 1.4);
                    double roll = 0.55;
                    foreach (double c in swells) roll += 0.7 * Math.Exp(-Math.Pow((t - c) / 0.32, 2));
                    double body = lp3 * 26.0 * roll * build;
                    double wind = air2 * 0.18 * build * (0.6 + 0.4 * Math.Sin(t * 1.3));
                    data[i] = (float)(body + wind);
                }
                Normalize(data, 1f);
                Drive(data, 2.4f);   // louder throughout, not just at the swells
                Normalize(data, 0.98f);
                cloudRumble = data;
                return cloudRumble;
            }
        }

        /// <summary>
        /// A god's displeasure as the hand comes through (about 3.6 s): a huge, low voice. First a closed-mouth grumbling
        /// "hrmmm" that sinks, then an angry open "HRRAH" that swells and falls, with a gravelly rasp, a sub-octave
        /// beneath it for size and a short echo like it fills the sky. A buzzing voice is shaped into vowels by three
        /// resonances (formants), set low as for an enormous throat.
        /// </summary>
        public static float[] GodGrunt
        {
            get
            {
                if (godGrunt != null) return godGrunt;
                float total = 3.6f;
                var data = new float[(int)(Rate * total)];
                var rng = new System.Random(17);
                double phase = 0, sub = 0, periodGain = 1, jitter = 1;
                var f1 = new Resonator(); var f2 = new Resonator(); var f3 = new Resonator(); var nasal = new Resonator();
                float lp = 0f;
                for (int i = 0; i < data.Length; i++)
                {
                    double t = (double)i / Rate;
                    // two words: a grumble (0-1.5 s) and the angry shout (1.35-3.1 s)
                    double grumble = Env(t, 0.0, 0.25, 1.25, 1.6);
                    double shout = Env(t, 1.35, 1.65, 2.55, 3.15);
                    double open = Smooth01((t - 1.3) / 0.35);   // mouth: closed "mm" -> open "ah"
                    // pitch (Hz): the grumble sinks 62 -> 48, the shout jumps to 78 then falls to 44
                    double pitch = t < 1.4 ? 62 - 14 * (t / 1.4) : 44 + 34 * Math.Exp(-Math.Max(0, t - 1.6) * 1.7) * Smooth01((t - 1.35) / 0.25);
                    pitch *= jitter * (1 + 0.012 * Math.Sin(2 * Math.PI * 4.5 * t));
                    double prev = phase;
                    phase += pitch / Rate;
                    if (phase >= 1)
                    {
                        phase -= 1;
                        // a gravelly rasp: every cycle a bit louder or softer and a bit early or late
                        periodGain = 0.55 + 0.45 * rng.NextDouble();
                        jitter = 1 + (rng.NextDouble() - 0.5) * 0.06;
                    }
                    sub += pitch * 0.5 / Rate;
                    // the buzz: a sawtooth-like glottal pulse, plus breath
                    double buzz = (1 - 2 * phase) * periodGain + ((rng.NextDouble() * 2 - 1) * (0.25 + 0.35 * shout));
                    // vowel resonances: "mm" (closed, low) blending to "ah" (open), all set low for a giant
                    f1.Set(260 + 330 * open, 90, Rate);
                    f2.Set(700 + 300 * open, 130, Rate);
                    f3.Set(1900 + 300 * open, 220, Rate);
                    nasal.Set(220, 70, Rate);
                    double voice = f1.Step(buzz) * 1.0 + f2.Step(buzz) * (0.25 + 0.45 * open) + f3.Step(buzz) * (0.06 + 0.18 * open)
                                 + nasal.Step(buzz) * (1 - open) * 0.9;
                    double body = Math.Sin(2 * Math.PI * sub) * 0.55;   // the sub-octave chest
                    double level = grumble * 0.55 + shout * 1.0;
                    data[i] = (float)((voice + body) * level);
                }
                // a dark echo off the clouds
                int[] taps = { (int)(Rate * 0.19), (int)(Rate * 0.31), (int)(Rate * 0.47) };
                float[] gains = { 0.35f, 0.24f, 0.15f };
                for (int i = data.Length - 1; i >= 0; i--)
                    for (int k = 0; k < taps.Length; k++)
                        if (i - taps[k] >= 0) data[i] += data[i - taps[k]] * gains[k];
                for (int i = 0; i < data.Length; i++) { lp += (data[i] - lp) * 0.35f; data[i] = lp; }   // darker
                Normalize(data, 1f);
                Drive(data, 1.8f);
                Normalize(data, 0.97f);
                godGrunt = data;
                return godGrunt;
            }
        }

        private static double Env(double t, double a, double b, double c, double d) =>
            t <= a || t >= d ? 0 : t < b ? Smooth01((t - a) / (b - a)) : t <= c ? 1 : 1 - Smooth01((t - c) / (d - c));

        private static double Smooth01(double x) { x = Math.Max(0, Math.Min(1, x)); return x * x * (3 - 2 * x); }

        /// <summary>A two-pole band-pass (one formant of a voice).</summary>
        private sealed class Resonator
        {
            private double b1, b2, gain, y1, y2;
            public void Set(double freq, double bandwidth, double rate)
            {
                double r = Math.Exp(-Math.PI * bandwidth / rate);
                b1 = 2 * r * Math.Cos(2 * Math.PI * freq / rate);
                b2 = -r * r;
                gain = 1 - r;
            }
            public double Step(double x)
            {
                double y = gain * x + b1 * y1 + b2 * y2;
                y2 = y1; y1 = y;
                return y;
            }
        }

        /// <summary>Soft saturation: makes a sound louder overall without its peaks clipping.</summary>
        private static void Drive(float[] data, float amount)
        {
            float k = 1f / (float)Math.Tanh(amount);
            for (int i = 0; i < data.Length; i++) data[i] = (float)Math.Tanh(data[i] * amount) * k;
        }

        /// <summary>A heavenly "aah": a soft choir chord swelling in and out, as the hand comes through.</summary>
        public static float[] Choir
        {
            get
            {
                if (choir != null) return choir;
                float total = 5.5f;
                var data = new float[(int)(Rate * total)];
                double[] notes = { 146.83, 220.0, 293.66, 369.99, 440.0 };   // D major, open voicing
                for (int i = 0; i < data.Length; i++)
                {
                    double t = (double)i / Rate;
                    double env = Math.Min(1.0, t / 1.6) * Math.Min(1.0, (total - t) / 1.8);
                    double s = 0;
                    for (int k = 0; k < notes.Length; k++)
                    {
                        // a few slightly detuned "voices" per note, with gentle vibrato
                        for (int v = -1; v <= 1; v++)
                        {
                            double f = notes[k] * (1.0 + v * 0.004) * (1.0 + 0.006 * Math.Sin(2 * Math.PI * (5.0 + k * 0.3) * t + v));
                            double w = 2 * Math.PI * f * t;
                            // "ah"-ish: strong low harmonics, quieter upper ones
                            s += (Math.Sin(w) + 0.5 * Math.Sin(2 * w) + 0.28 * Math.Sin(3 * w) + 0.12 * Math.Sin(4 * w)) / 3.0;
                        }
                    }
                    data[i] = Clamp(s * env * 0.07);
                }
                choir = data;
                return choir;
            }
        }

        /// <summary>
        /// A huge temple gong as the glyph forms (about 5 s): a soft mallet thump, then a deep, shimmering hum from
        /// inharmonic partials that beat against each other and swell a little before dying away.
        /// </summary>
        public static float[] Gong
        {
            get
            {
                if (gong != null) return gong;
                float total = 5.2f;
                var data = new float[(int)(Rate * total)];
                var rng = new System.Random(23);
                // partials of a big gong (Hz), each with its own loudness, decay and a slight detuned twin that beats
                double[] f = { 55.0, 82.6, 110.9, 147.3, 171.8, 229.0, 287.5, 352.0 };
                double[] amp = { 1.0, 0.7, 0.55, 0.42, 0.33, 0.22, 0.15, 0.1 };
                double[] decay = { 0.45, 0.55, 0.7, 0.85, 1.0, 1.3, 1.7, 2.2 };
                float lp = 0f;
                for (int i = 0; i < data.Length; i++)
                {
                    double t = (double)i / Rate;
                    double s = 0;
                    for (int k = 0; k < f.Length; k++)
                    {
                        // the upper partials bloom in after the strike (the gong's swell)
                        double bloom = k < 3 ? 1 : Math.Min(1, 0.35 + t * 1.2);
                        double e = Math.Exp(-t * decay[k]) * bloom * amp[k];
                        s += e * (Math.Sin(2 * Math.PI * f[k] * t) + 0.6 * Math.Sin(2 * Math.PI * f[k] * 1.004 * t + k));
                    }
                    // the mallet: a short low thump of noise
                    float white = (float)rng.NextDouble() * 2f - 1f;
                    lp += (white - lp) * 0.08f;
                    s += lp * 6.0 * Math.Exp(-t * 18);
                    s *= Math.Min(1.0, t / 0.006);
                    data[i] = (float)s;
                }
                Normalize(data, 1f);
                Drive(data, 1.4f);
                Normalize(data, 0.95f);
                gong = data;
                return gong;
            }
        }

        /// <summary>
        /// Rain under the storm (16 s): a soft hiss of many drops with a few close patters, swelling in and dying away.
        /// </summary>
        public static float[] Rain
        {
            get
            {
                if (rain != null) return rain;
                float total = 16f;
                var data = new float[(int)(Rate * total)];
                var rng = new System.Random(31);
                float b0 = 0, b1 = 0, b2 = 0, hp = 0, last = 0;
                for (int i = 0; i < data.Length; i++)
                {
                    double t = (double)i / Rate;
                    float white = (float)rng.NextDouble() * 2f - 1f;
                    // pinkish noise, then the lowest rumble taken out so it reads as rain, not wind
                    b0 = 0.99765f * b0 + white * 0.0990460f;
                    b1 = 0.96300f * b1 + white * 0.2965164f;
                    b2 = 0.57000f * b2 + white * 1.0526913f;
                    float pink = (b0 + b1 + b2 + white * 0.1848f) * 0.2f;
                    hp += (pink - hp) * 0.05f;
                    float hiss = pink - hp;
                    // patters: short clicky drops now and then
                    if (rng.NextDouble() < 0.0016) last = ((float)rng.NextDouble() * 0.8f + 0.2f) * (rng.Next(2) == 0 ? 1f : -1f);
                    last *= 0.93f;
                    double env = Math.Min(1.0, t / 2.0) * Math.Min(1.0, (total - t) / 4.0);
                    data[i] = (float)((hiss + last * 0.5f) * env * (0.85 + 0.15 * Math.Sin(t * 0.9)));
                }
                Normalize(data, 0.85f);
                rain = data;
                return rain;
            }
        }

        /// <summary>The glyph breaking (1.6 s): a sharp crack, then a spray of glassy, bell-like tinkles falling away.</summary>
        public static float[] Shatter
        {
            get
            {
                if (shatter != null) return shatter;
                float total = 1.6f;
                var data = new float[(int)(Rate * total)];
                var rng = new System.Random(41);
                // the crack: bright noise, gone in a tenth of a second, with a low thump under it
                float prev = 0f;
                for (int i = 0; i < data.Length; i++)
                {
                    double t = (double)i / Rate;
                    float white = (float)rng.NextDouble() * 2f - 1f;
                    float bright = white - prev;
                    prev = white;
                    data[i] = (float)(bright * 0.9 * Math.Exp(-t * 35) + Math.Sin(2 * Math.PI * 70 * t) * 0.6 * Math.Exp(-t * 12));
                }
                // the tinkles: many short pings, thick at first, thinning out
                for (int k = 0; k < 70; k++)
                {
                    double start = Math.Pow(rng.NextDouble(), 2.2) * 1.0;
                    double f = 1800 + rng.NextDouble() * 4200;
                    double amp = (0.25 + 0.35 * rng.NextDouble()) * (1.0 - start * 0.6);
                    double decay = 10 + rng.NextDouble() * 14;
                    int s0 = (int)(start * Rate);
                    for (int i = s0; i < data.Length; i++)
                    {
                        double u = (double)(i - s0) / Rate;
                        double e = Math.Exp(-u * decay);
                        if (e < 0.002) break;
                        data[i] += (float)(amp * e * (Math.Sin(2 * Math.PI * f * u) + 0.4 * Math.Sin(2 * Math.PI * f * 2.76 * u)));
                    }
                }
                Normalize(data, 0.95f);
                shatter = data;
                return shatter;
            }
        }

        /// <summary>Scales a sound so its loudest point is <paramref name="peak"/>.</summary>
        private static void Normalize(float[] data, float peak)
        {
            float max = 0f;
            foreach (float x in data) max = Math.Max(max, Math.Abs(x));
            if (max < 1e-5f) return;
            float k = peak / max;
            for (int i = 0; i < data.Length; i++) data[i] *= k;
        }

        private static float Clamp(double v) => (float)Math.Max(-1.0, Math.Min(1.0, v));
    }
}

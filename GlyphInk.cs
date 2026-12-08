using System.Collections.Generic;
using UnityEngine;

namespace JudgementArrow
{
    /// <summary>
    /// The great glyph being drawn by the hand's finger (client): it shows only the strokes drawn so far
    /// (<see cref="FxAssets.GlyphWhen"/> says when each pixel's stroke is drawn). The newest ink glows brighter, then
    /// settles. Only the pixels that change are touched, and the texture is re-uploaded at most 30 times a second.
    /// One per storm, only while it draws; afterwards the storm uses the shared finished glyph.
    /// </summary>
    internal sealed class GlyphInk
    {
        private const int FreshBuckets = 10;   // how long new ink stays bright (in 1/255ths of the drawing)
        private static int[][] byTime;         // the pixels of each moment 0..255 (shared)

        public Texture2D Texture { get; }
        private readonly Color32[] px;
        private readonly byte[] alpha;
        private int shown = -1;
        private float lastUpload = -1f;
        private bool dirty;

        public GlyphInk()
        {
            alpha = FxAssets.GlyphAlpha;
            byte[] when = FxAssets.GlyphWhen;
            int n = FxAssets.GlyphSize;
            Texture = new Texture2D(n, n, TextureFormat.RGBA32, true) { name = "Judgement Glyph (drawing)", wrapMode = TextureWrapMode.Clamp };
            px = new Color32[n * n];
            for (int i = 0; i < px.Length; i++) px[i] = new Color32(255, 255, 255, 0);
            if (Valid && byTime == null)
            {
                var lists = new List<int>[256];
                for (int k = 0; k < 256; k++) lists[k] = new List<int>();
                for (int i = 0; i < when.Length; i++) if (alpha[i] > 0) lists[when[i]].Add(i);
                byTime = new int[256][];
                for (int k = 0; k < 256; k++) byTime[k] = lists[k].ToArray();
            }
            Texture.SetPixels32(px);
            Texture.Apply(true);
        }

        public bool Valid => alpha != null && alpha.Length == px.Length;

        /// <summary>Shows the glyph drawn up to <paramref name="progress"/> (0..1).</summary>
        public void Draw(float progress)
        {
            if (!Valid || byTime == null) return;
            int upTo = Mathf.RoundToInt(Mathf.Clamp01(progress) * 255f);
            if (upTo > shown)
            {
                for (int k = shown + 1; k <= upTo; k++)
                    foreach (int i in byTime[k]) px[i] = new Color32(255, 255, 255, Fresh(alpha[i]));
                // ink that is no longer new settles
                for (int k = Mathf.Max(0, shown + 1 - FreshBuckets); k <= upTo - FreshBuckets; k++)
                    foreach (int i in byTime[k]) px[i] = new Color32(255, 255, 255, (byte)(alpha[i] * 9 / 10));
                shown = upTo;
                dirty = true;
            }
            if (dirty && Time.unscaledTime - lastUpload >= 1f / 30f)
            {
                Texture.SetPixels32(px);
                Texture.Apply(true);
                lastUpload = Time.unscaledTime;
                dirty = false;
            }
        }

        private static byte Fresh(byte a) => a > 60 ? (byte)Mathf.Min(255, a + (255 - a) * 2 / 5 + 20) : (byte)(a * 9 / 10);

        public void Destroy()
        {
            if (Texture != null) Object.Destroy(Texture);
        }
    }
}

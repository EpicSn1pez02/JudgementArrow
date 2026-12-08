using UnityEngine;

namespace JudgementArrow
{
    /// <summary>
    /// The aim marker while drawing (client): a see-through copy of the great glyph where it will form, drawn over
    /// everything so you see it through hills and trees. Gold when
    /// letting go would call the storm, grey when the draw is too weak or the skill is cooling down.
    /// </summary>
    internal sealed class GlyphOutline
    {
        public static readonly Color Gold = new Color(1f, 0.82f, 0.38f);
        public static readonly Color Grey = new Color(0.78f, 0.78f, 0.78f);

        private readonly GameObject root;
        private readonly Transform sky;
        private readonly Material skyMat;

        public GlyphOutline(string name)
        {
            root = new GameObject(name);
            skyMat = OnTopTextured(FxAssets.Glyph());
            sky = FxAssets.QuadObject("Glyph Outline", root.transform, skyMat).transform;
        }

        private static Material OnTopTextured(Texture tex)
        {
            Material m = FxAssets.Unlit(Color.clear, tex, 4000);
            m.SetInt("unity_GUIZTestMode", (int)UnityEngine.Rendering.CompareFunction.Always);
            return m;
        }

        public GameObject Root => root;

        public bool Visible
        {
            get => root != null && root.activeSelf;
            set { if (root != null && root.activeSelf != value) root.SetActive(value); }
        }

        /// <summary>Shows the glyph centred on <paramref name="glyphAt"/> (the ground values are unused since v1.6).</summary>
        public void Show(Vector3 glyphAt, float glyphRadius, Vector3 groundAt, float groundRadius, Color color, float alpha)
        {
            if (root == null) return;
            Visible = alpha > 0.001f;
            if (!Visible) return;
            float spin = Time.time * 10f;
            sky.position = glyphAt;
            sky.rotation = Quaternion.Euler(90f, spin, 0f);
            sky.localScale = Vector3.one * 2f * glyphRadius;
            skyMat.color = new Color(color.r, color.g, color.b, alpha);
        }

        /// <summary>
        /// Where the storm will put its glyph for an X at <paramref name="point"/>: the same sums the server and the
        /// storm use (raised to MinSkyHeight above the ground under it, glyph 4 m below the clouds' centre).
        /// </summary>
        public static void Place(Vector3 point, out Vector3 glyphAt, out float glyphRadius, out Vector3 groundAt, out float groundRadius)
        {
            if (Physics.Raycast(point - Vector3.up * 0.5f, Vector3.down, out RaycastHit hit, 400f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                groundAt = hit.point;
            else
                groundAt = point - Vector3.up * 30f;
            Vector3 sky = point;
            float minSky = Mathf.Max(6f, SkillClient.MinSkyHeight);
            if (sky.y < groundAt.y + minSky) sky.y = groundAt.y + minSky;
            glyphAt = sky - Vector3.up * 4f;
            glyphRadius = Mathf.Max(8f, SkillClient.StrikeRadius * 1.35f);
            groundRadius = SkillClient.StrikeRadius + 1.5f;
        }

        public void Destroy()
        {
            if (root != null) Object.Destroy(root);
            if (skyMat != null) Object.Destroy(skyMat);
        }
    }
}

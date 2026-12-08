using UnityEngine;

namespace JudgementArrow
{
    /// <summary>
    /// Darkens your own view while a storm is near (client only; nothing in the world changes for anyone else): the
    /// sunlight dims and greys, and the ambient light and fog darken. Storms ask for an amount every frame; this eases
    /// toward the darkest one asked for, and puts everything back exactly as the game had it once they're gone.
    ///
    /// The game may set these itself (its day and night). Each value remembers what it last wrote: if the game has
    /// changed it since, the game's new value becomes the base, so this never fights the clock or keeps darkening.
    /// </summary>
    internal static class SkyDim
    {
        private sealed class FloatSlot
        {
            private float baseValue, written;
            private bool active;
            public void Set(float current, float k, System.Action<float> write)
            {
                if (!active || !Mathf.Approximately(current, written)) baseValue = current;
                written = baseValue * k;
                write(written);
                active = true;
            }
            public void Restore(float current, System.Action<float> write)
            {
                if (!active) return;
                if (Mathf.Approximately(current, written)) write(baseValue);
                active = false;
            }
        }

        private sealed class ColorSlot
        {
            private Color baseValue, written;
            private bool active;
            /// <param name="tint">how far toward the storm's cold grey (0..1)</param>
            /// <param name="darken">how much darker (0..1)</param>
            public void Set(Color current, float tint, float darken, Color toward, System.Action<Color> write)
            {
                if (!active || !Same(current, written)) baseValue = current;
                Color c = Color.Lerp(baseValue, toward * baseValue.grayscale, tint) * (1f - darken);
                c.a = baseValue.a;
                written = c;
                write(written);
                active = true;
            }
            public void Restore(Color current, System.Action<Color> write)
            {
                if (!active) return;
                if (Same(current, written)) write(baseValue);
                active = false;
            }
            private static bool Same(Color a, Color b) => Mathf.Abs(a.r - b.r) + Mathf.Abs(a.g - b.g) + Mathf.Abs(a.b - b.b) < 0.002f;
        }

        private static readonly Color StormTint = new Color(0.72f, 0.78f, 0.95f);
        private static float wanted, current;
        private static int wantedFrame = -10;
        private static Light sun;
        private static float nextSunLook;
        private static readonly FloatSlot sunIntensity = new FloatSlot(), ambientIntensity = new FloatSlot();
        private static readonly ColorSlot sunColor = new ColorSlot(), ambientSky = new ColorSlot(), ambientEquator = new ColorSlot(),
                                          ambientGround = new ColorSlot(), fog = new ColorSlot();

        /// <summary>A storm asks for this much darkness (0..1) this frame.</summary>
        public static void Want(float amount)
        {
            if (wantedFrame != Time.frameCount) { wanted = 0f; wantedFrame = Time.frameCount; }
            wanted = Mathf.Max(wanted, amount);
        }

        /// <summary>Every frame, after the game has set its own lighting.</summary>
        public static void Apply()
        {
            try
            {
                float target = Core.SkyDarkens.Value && Time.frameCount - wantedFrame <= 1 ? Mathf.Clamp01(wanted) : 0f;
                current = Mathf.MoveTowards(current, target, Time.deltaTime * 0.6f);
                if (current <= 0.001f) { RestoreAll(); current = 0f; return; }

                if (sun == null && Time.unscaledTime >= nextSunLook)
                {
                    nextSunLook = Time.unscaledTime + 5f;
                    sun = RenderSettings.sun;
                    if (sun == null)
                        foreach (Light l in Object.FindObjectsOfType<Light>())
                            if (l.type == LightType.Directional && l.isActiveAndEnabled && (sun == null || l.intensity > sun.intensity)) sun = l;
                }
                float d = current;
                if (sun != null)
                {
                    Light s = sun;
                    sunIntensity.Set(s.intensity, 1f - 0.7f * d, v => s.intensity = v);
                    sunColor.Set(s.color, d * 0.6f, 0f, StormTint, c => s.color = c);
                }
                ambientIntensity.Set(RenderSettings.ambientIntensity, 1f - 0.5f * d, v => RenderSettings.ambientIntensity = v);
                ambientSky.Set(RenderSettings.ambientSkyColor, d * 0.6f, d * 0.5f, StormTint, c => RenderSettings.ambientSkyColor = c);
                ambientEquator.Set(RenderSettings.ambientEquatorColor, d * 0.6f, d * 0.5f, StormTint, c => RenderSettings.ambientEquatorColor = c);
                ambientGround.Set(RenderSettings.ambientGroundColor, d * 0.5f, d * 0.4f, StormTint, c => RenderSettings.ambientGroundColor = c);
                fog.Set(RenderSettings.fogColor, d * 0.7f, d * 0.5f, StormTint, c => RenderSettings.fogColor = c);
            }
            catch (System.Exception e)
            {
                Core.Log.Warning("Sky dimming turned off: " + e.Message);
                Core.SkyDarkens.Value = false;
                RestoreAll();
            }
        }

        private static void RestoreAll()
        {
            if (sun != null)
            {
                Light s = sun;
                sunIntensity.Restore(s.intensity, v => s.intensity = v);
                sunColor.Restore(s.color, c => s.color = c);
            }
            ambientIntensity.Restore(RenderSettings.ambientIntensity, v => RenderSettings.ambientIntensity = v);
            ambientSky.Restore(RenderSettings.ambientSkyColor, c => RenderSettings.ambientSkyColor = c);
            ambientEquator.Restore(RenderSettings.ambientEquatorColor, c => RenderSettings.ambientEquatorColor = c);
            ambientGround.Restore(RenderSettings.ambientGroundColor, c => RenderSettings.ambientGroundColor = c);
            fog.Restore(RenderSettings.fogColor, c => RenderSettings.fogColor = c);
        }
    }
}

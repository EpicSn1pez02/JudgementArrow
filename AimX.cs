using System;
using System.Collections.Generic;
using System.Reflection;
using Alta.Networking;
using UnityEngine;

namespace JudgementArrow
{
    /// <summary>What this game knows about its own player's skill (client), from their skill token.</summary>
    internal static class SkillClient
    {
        public static JudgementMark Mine;
        public static float TriggerDistance = 35f, TriggerHeight = 12f, MinShotSpeed = 15f, MinSkyHeight = 20f, StrikeRadius = 6f;
        public static float ReadyAt;

        public static void Token(JudgementMark token, float distance, float height, float minSpeed, float cooldownLeft, float minSky, float strikeRadius)
        {
            int me = Player.Current?.UserInfo?.Identifier ?? -1;
            if (token.Archer != me) return;
            bool isNew = Mine != token;
            Mine = token;
            TriggerDistance = Mathf.Clamp(distance, 4f, 500f);
            TriggerHeight = Mathf.Clamp(height, 1f, 500f);
            MinShotSpeed = Mathf.Max(0f, minSpeed);
            MinSkyHeight = Mathf.Clamp(minSky, 0f, 500f);
            StrikeRadius = Mathf.Clamp(strikeRadius, 0.5f, 40f);
            ReadyAt = Time.time + Mathf.Clamp(cooldownLeft, 0f, 3600f);
            if (isNew && Core.Verbose.Value) Core.Log.Msg("You have the Judgement Arrow: the glyph outline shows while you draw.");
        }

        public static void Forget(JudgementMark token)
        {
            if (Mine == token) Mine = null;
        }

        public static bool Ready => Time.time >= ReadyAt;
    }

    /// <summary>
    /// The aim marker while drawing (client). Each frame the local player draws a bow with an arrow nocked, this predicts
    /// the arrow's path from the current pull (the same speed sum the bow uses, plus gravity) and the same rules the
    /// server uses, and shows the outline of the glyph where the storm would form it (and the ground mark under it):
    /// grey while the draw is too weak or the skill is cooling down, gold when letting go would call the storm. Letting
    /// go sends that point to the server, so the storm forms exactly where the outline was.
    /// </summary>
    internal static class AimX
    {
        private static GlyphOutline marker;
        private static readonly List<BowString> strings = new List<BowString>();
        private static float nextScan;

        // the last prediction
        private static bool armed, wasArmed;
        private static Vector3 point;
        private static float flight, lastSeen = -10f;
        private static Pickup lastArrow;

        // after letting go: keep showing the outline until the storm starts
        private static float releasedUntil = -1f;
        private static Vector3 releasedAt;

        // how the arrow flies (read from the arrow): ATT's newer arrows keep their speed and only bend with gravity
        private static readonly FieldInfo NewPrecisionF = typeof(Arrow).GetField("useNewPrecision", BindingFlags.Instance | BindingFlags.NonPublic);
        private static bool constantSpeed, useGravity = true;
        private static float drag;

        // learning from each real shot: how far the arrow really got compared with the prediction
        private static float rangeFix = 1f;
        private static Pickup checkArrow;
        private static Vector3 checkStart, checkPredicted;
        private static float checkAt = -1f;

        private static readonly MethodInfo GetStrength = typeof(BowString).GetMethod("GetStrength", BindingFlags.Instance | BindingFlags.NonPublic, null, Type.EmptyTypes, null);
        private static readonly FieldInfo ShooterF = typeof(BowString).GetField("shooter", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo MaxVelocityF = typeof(Shooter).GetField("maxVelocity", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo MaxExtraF = typeof(Shooter).GetField("maxExtra", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo MaterialF = typeof(Shooter).GetField("physicalMaterial", BindingFlags.Instance | BindingFlags.NonPublic);

        public static void Tick()
        {
            if (ApplicationManager.IsHeadless || NetworkSceneManager.IsServer) return;
            try { TickInner(); }
            catch (Exception e)
            {
                Core.Log.Error("Judgement aim outline failed (turned off until restart): " + e);
                disabled = true;
            }
        }

        private static bool disabled;

        private static void TickInner()
        {
            if (disabled) return;
            CheckRealShot();
            if (releasedUntil > 0f)
            {
                if (Time.time < releasedUntil) { ShowAt(releasedAt, GlyphOutline.Gold, 0.7f); return; }
                releasedUntil = -1f;
            }
            if (SkillClient.Mine == null) { Hide(); return; }

            Pickup arrow;
            BowString bs = DrawnString(out arrow);
            if (bs == null) { Hide(); return; }
            float strength = (float)GetStrength.Invoke(bs, null);
            if (strength <= 0.03f) { Hide(); return; }

            float speed = ShotSpeed(bs, arrow, strength) * rangeFix;
            ReadFlight(arrow);
            Vector3 start = arrow.transform.position;
            Vector3 dir = arrow.transform.forward;
            if (!Predict(start, dir * speed, out point, out flight)) { Hide(); return; }

            armed = speed >= SkillClient.MinShotSpeed && SkillClient.Ready;
            lastArrow = arrow;
            lastSeen = Time.time;
            float pulse = armed ? 0.55f + 0.15f * Mathf.Sin(Time.time * 6f) : 0.3f;
            ShowAt(point, armed ? GlyphOutline.Gold : GlyphOutline.Grey, pulse);
            if (armed && !wasArmed) Sounds.Wwise(SoundEffect.SlowDrawCharge, bs.transform.position, near: false);
            wasArmed = armed;
        }

        /// <summary>The local player let an arrow go (called from the Shooter.Shoot postfix in their own game).</summary>
        public static void Released(Pickup shot)
        {
            try
            {
                bool mine = shot != null && shot == lastArrow && Time.time - lastSeen < 0.5f;
                if (!mine || !armed || SkillClient.Mine == null) { Hide(); return; }
                SkillClient.Mine.SendAim(point, flight);
                // check the prediction against where this arrow really is, once it should be there
                checkArrow = shot;
                checkStart = shot.transform.position;
                checkPredicted = point;
                checkAt = Time.time + Mathf.Max(0.1f, flight);
                SkillClient.ReadyAt = Time.time + 5f;   // until the server says how long the cooldown really is
                releasedAt = point;
                releasedUntil = Time.time + flight + 2.5f;
                if (Core.Verbose.Value) Core.Log.Msg($"Judgement Arrow loosed: storm at {point}, arrow there in {flight:0.00}s.");
            }
            finally
            {
                armed = wasArmed = false;
                lastArrow = null;
            }
        }

        private static void ReadFlight(Pickup arrowPickup)
        {
            Arrow a = arrowPickup.GetComponent<Arrow>();
            constantSpeed = a != null && NewPrecisionF != null && (bool)NewPrecisionF.GetValue(a);
            Rigidbody rb = arrowPickup.Rigidbody;
            drag = rb != null ? Mathf.Max(0f, rb.drag) : 0f;
            useGravity = rb == null || rb.useGravity;
        }

        /// <summary>
        /// When a shot's predicted flight time is up, compares how far the real arrow got with the prediction and
        /// nudges <see cref="rangeFix"/> so the next outline lands where arrows really go.
        /// </summary>
        private static void CheckRealShot()
        {
            if (checkAt < 0f || Time.time < checkAt) return;
            checkAt = -1f;
            Pickup a = checkArrow;
            checkArrow = null;
            if (a == null) return;
            Arrow arrow = a.GetComponent<Arrow>();
            if (arrow == null || !arrow.IsInFlight) return;   // it hit something first: no fair comparison
            float predicted = Vector3.Distance(checkStart, checkPredicted);
            float real = Vector3.Distance(checkStart, a.transform.position);
            if (predicted < 5f) return;
            float k = Mathf.Clamp(real / predicted, 0.7f, 1.3f);
            rangeFix = Mathf.Clamp(rangeFix * Mathf.Lerp(1f, k, 0.6f), 0.6f, 1.5f);
            if (Core.Verbose.Value) Core.Log.Msg($"Shot check: predicted {predicted:0.0} m, the arrow got {real:0.0} m (constant speed {constantSpeed}, drag {drag:0.###}); range fix now x{rangeFix:0.00}.");
        }

        /// <summary>The storm has started: stop showing the outline.</summary>
        public static void StormStarted()
        {
            releasedUntil = -1f;
            Hide();
        }

        private static void Hide()
        {
            if (marker != null) marker.Visible = false;
            wasArmed = false;
        }

        private static void ShowAt(Vector3 at, Color color, float alpha)
        {
            GlyphOutline.Place(at, out Vector3 glyphAt, out float glyphR, out Vector3 groundAt, out float groundR);
            Marker().Show(glyphAt, glyphR, groundAt, groundR, color, alpha);
        }

        private static GlyphOutline Marker()
        {
            if (marker == null)
            {
                marker = new GlyphOutline("Judgement Aim Outline");
                UnityEngine.Object.DontDestroyOnLoad(marker.Root);
            }
            return marker;
        }

        /// <summary>The bow string the local player is pulling with an arrow on it.</summary>
        private static BowString DrawnString(out Pickup arrow)
        {
            arrow = null;
            if (Time.unscaledTime >= nextScan)
            {
                nextScan = Time.unscaledTime + 0.5f;
                strings.Clear();
                strings.AddRange(UnityEngine.Object.FindObjectsOfType<BowString>());
            }
            foreach (BowString bs in strings)
            {
                if (bs == null || bs.Pickup == null || bs.StringDock == null) continue;
                bool local = false;
                foreach (Interactor i in bs.Pickup.Interactors)
                    if (i != null && i.IsLocal) { local = true; break; }
                if (!local) continue;
                Pickup docked = bs.StringDock.DockedPickup;
                if (docked == null || docked.GetComponent<Arrow>() == null) continue;
                arrow = docked;
                return bs;
            }
            return null;
        }

        /// <summary>The bow's own sum (Shooter.Shoot): max speed x pull x (tightness / arrow weight, capped, plus extra).</summary>
        private static float ShotSpeed(BowString bs, Pickup arrowPickup, float strength)
        {
            var shooter = ShooterF?.GetValue(bs) as Shooter;
            float maxV = shooter != null && MaxVelocityF != null ? (float)MaxVelocityF.GetValue(shooter) : 50f;
            float extra = shooter != null && MaxExtraF != null ? (float)MaxExtraF.GetValue(shooter) : 0.1f;
            float tight = 1f;
            if (shooter != null && MaterialF?.GetValue(shooter) is PhysicalMaterialPart part && part.PhysicalMaterial != null)
                tight = part.PhysicalMaterial.TightnessMultiplier;
            Arrow a = arrowPickup.GetComponent<Arrow>();
            float weight = a != null ? Mathf.Max(0.0001f, a.FinalWeight) : 1f;
            return maxV * strength * (Mathf.Min(1f, tight / weight) + tight * extra);
        }

        /// <summary>
        /// Follows the arrow's arc (gravity only) with the server's rules: the X goes where it has flown TriggerDistance,
        /// or climbed TriggerHeight, or topped a high arc, or would hit something, or after 6 seconds.
        /// </summary>
        private static bool Predict(Vector3 start, Vector3 velocity, out Vector3 at, out float time)
        {
            float dt = Mathf.Clamp(Time.fixedDeltaTime, 1f / 120f, 1f / 30f);
            int steps = Mathf.CeilToInt(6f / dt);
            Vector3 g = useGravity ? Physics.gravity : Vector3.zero;
            float speed = velocity.magnitude;
            Vector3 p = start, v = velocity;
            float peak = start.y;
            bool climbed = false;
            at = start;
            time = 0f;
            for (int i = 0; i < steps; i++)
            {
                // as the game flies it: newer arrows are set back to their launch speed every physics step, then
                // gravity and drag act, then the arrow moves
                if (constantSpeed && v.sqrMagnitude > 1e-4f) v = v.normalized * speed;
                v += g * dt;
                v *= Mathf.Clamp01(1f - drag * dt);
                Vector3 next = p + v * dt;
                time += dt;
                float travelled = Vector3.Distance(start, next);
                Vector3 seg = next - p;
                // something solid in the way (past the bow and hands)
                if (travelled > 1.5f && Physics.Raycast(p, seg, out RaycastHit hit, seg.magnitude, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                {
                    at = hit.point;
                    return Vector3.Distance(start, at) >= 4f;
                }
                p = next;
                if (p.y > peak) peak = p.y;
                if (p.y - start.y > 3f) climbed = true;
                if (travelled >= SkillClient.TriggerDistance || p.y - start.y >= SkillClient.TriggerHeight) { at = p; return true; }
                if (climbed && p.y < peak - 0.5f) { at = new Vector3(p.x, peak, p.z); return true; }
            }
            at = p;
            return true;
        }
    }
}

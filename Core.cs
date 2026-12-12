using System;
using System.IO;
using MelonLoader;
using MelonLoader.Utils;

[assembly: MelonInfo(typeof(JudgementArrow.Core), "Judgement Arrow", "1.6.1", "Epic")]
[assembly: MelonGame("Alta", "A Township Tale")]

namespace JudgementArrow
{
    /// <summary>
    /// Judgement Arrow: an archery skill an admin grants from the server console ("judgement grant &lt;player&gt;").
    /// A player who has it shoots an arrow; where the arrow is when it has flown far enough or climbed high enough, a
    /// big red X marks the sky. Storm clouds gather there, a giant hand reaches down through them and parts them, a
    /// huge rune glyph forms, and lightning rains down onto the ground under the X.
    ///
    /// Install on BOTH the server and every client. The server decides everything (who has the skill, where the X is,
    /// where each bolt lands, the damage); clients draw it.
    /// </summary>
    public sealed class Core : MelonMod
    {
        internal static Core Instance { get; private set; }
        internal static MelonLogger.Instance Log => Instance.LoggerInstance;

        // trigger (server)
        internal static MelonPreferences_Entry<float> TriggerDistance;
        internal static MelonPreferences_Entry<float> TriggerHeight;
        internal static MelonPreferences_Entry<float> MinShotSpeed;
        internal static MelonPreferences_Entry<float> Cooldown;
        internal static MelonPreferences_Entry<float> MinSkyHeight;
        // storm (server, sent to clients)
        internal static MelonPreferences_Entry<float> StormSeconds;
        internal static MelonPreferences_Entry<float> StrikeInterval;
        internal static MelonPreferences_Entry<float> StrikeRadius;
        internal static MelonPreferences_Entry<float> HitRadius;
        internal static MelonPreferences_Entry<float> Damage;
        internal static MelonPreferences_Entry<string> DamageType;
        internal static MelonPreferences_Entry<float> VerdictDamage;
        internal static MelonPreferences_Entry<float> VerdictRadius;
        internal static MelonPreferences_Entry<bool> SkyDarkens;
        internal static MelonPreferences_Entry<bool> HurtShooter;
        internal static MelonPreferences_Entry<bool> PlayersNeedPvP;
        // look (client)
        internal static MelonPreferences_Entry<bool> HandFlip;
        internal static MelonPreferences_Entry<string> HandLook;
        internal static MelonPreferences_Entry<float> Volume;
        internal static MelonPreferences_Entry<bool> Verbose;

        internal static Granted Granted;
        private bool ready;

        public override void OnInitializeMelon()
        {
            Instance = this;
            var cat = MelonPreferences.CreateCategory("JudgementArrow", "Judgement Arrow");
            TriggerDistance = cat.CreateEntry("TriggerDistance", 35f, description: "Metres the arrow flies from the bow before the X is placed (server).");
            TriggerHeight = cat.CreateEntry("TriggerHeight", 12f, description: "Metres the arrow climbs above the bow before the X is placed, whichever comes first (server). The X is also placed at the top of the arc, or where the arrow hits something.");
            MinShotSpeed = cat.CreateEntry("MinShotSpeed", 15f, description: "Slower shots (a weak draw) don't call the storm (server). A full draw is about 30-60 m/s.");
            Cooldown = cat.CreateEntry("Cooldown", 30f, description: "Seconds before the same player can call another storm (server).");
            MinSkyHeight = cat.CreateEntry("MinSkyHeight", 20f, description: "The clouds always sit at least this many metres above the ground under the X, even if the arrow was low (server).");
            if (MinSkyHeight.Value == 14f) MinSkyHeight.Value = 20f;   // v1.0's default: the clouds sat too low
            StormSeconds = cat.CreateEntry("StormSeconds", 6f, description: "How long the lightning rains (server).");
            StrikeInterval = cat.CreateEntry("StrikeInterval", 0.3f, description: "Seconds between bolts (server).");
            StrikeRadius = cat.CreateEntry("StrikeRadius", 6f, description: "Bolts land within this many metres of the spot under the X (server).");
            HitRadius = cat.CreateEntry("HitRadius", 2.5f, description: "A bolt hurts creatures (and players, with PvP on) within this many metres of where it lands (server).");
            Damage = cat.CreateEntry("Damage", 30f, description: "Health one bolt takes off whatever it hits (server). The log shows health before and after, for balancing.");
            DamageType = cat.CreateEntry("DamageType", "Pierce", description: "The kind of damage a bolt does: Pierce, Slash, Blunt, Explosive, Spiritual, Caustic or Poison (server). Armour and creature weaknesses apply.");
            VerdictDamage = cat.CreateEntry("VerdictDamage", 90f, description: "Health the final verdict (the huge last strike in the middle) takes off everything it hits (server).");
            VerdictRadius = cat.CreateEntry("VerdictRadius", 7f, description: "The final verdict hurts creatures (and players, with PvP on) within this many metres of the middle (server).");
            SkyDarkens = cat.CreateEntry("SkyDarkens", true, description: "Dim the sunlight and sky while a storm is near you (client; only your own view).");
            HurtShooter = cat.CreateEntry("HurtShooter", false, description: "Whether the player who called the storm can be hit by it (server).");
            PlayersNeedPvP = cat.CreateEntry("PlayersNeedPvP", false, description: "Only hurt players when the server has PvP on (server). Off: the lightning hurts every player but the archer.");
            HandFlip = cat.CreateEntry("HandFlip", false, description: "Turn on if the game hand in the sky shows the back of the hand where the palm should be (client).");
            HandLook = cat.CreateEntry("HandLook", "game", description: "The hand in the sky: game = your character's own hand and skin, glow = the same hand as golden light, built-in = the hand made in code (client).");
            Volume = cat.CreateEntry("Volume", 0.8f, description: "Loudness of the thunder, rumble and choir, 0 to 1 (client).");
            Verbose = cat.CreateEntry("Verbose", true, description: "Log every storm, bolt and hit (handy while testing).");

            HarmonyInstance.Patch(typeof(Shooter).GetMethod("Shoot", new[] { typeof(Pickup), typeof(float), typeof(bool), typeof(UnityEngine.Vector3) }),
                postfix: new HarmonyLib.HarmonyMethod(typeof(ArrowWatch).GetMethod(nameof(ArrowWatch.AfterShoot))));

            Granted = new Granted(Path.Combine(MelonEnvironment.UserDataDirectory, "JudgementArrow"), LoggerInstance);
        }

        public override void OnLateInitializeMelon()
        {
            try
            {
                MarkItem.Register(LoggerInstance);
                Commands.Register();
                ready = true;
            }
            catch (Exception e)
            {
                LoggerInstance.Error("Judgement Arrow failed to register; the mod is disabled: " + e);
            }
        }

        public override void OnUpdate()
        {
            if (!ready) return;
            ArrowWatch.Tick();
            AimX.Tick();
            if (!ApplicationManager.IsHeadless) ModAudio.Tick();
            GameHand.TryCapture();
        }

        public override void OnLateUpdate()
        {
            if (!ready || ApplicationManager.IsHeadless) return;
            SkyDim.Apply();
        }
    }
}

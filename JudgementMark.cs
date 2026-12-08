using System;
using Alta.Networking;
using Alta.Networking.Scripts.Player;
using Alta.Serialization;
using UnityEngine;

namespace JudgementArrow
{
    /// <summary>When each part of the storm happens, in seconds after the X appears. Shared by server and clients.</summary>
    internal static class Timeline
    {
        public const float CloudsStart = 0.2f, CloudsFull = 3.2f;
        // The hand comes down pointing; its fingertip reaches the glyph's plane at HandDown and fills the glyph in
        // with looping sweeps from GlyphStart to GlyphFull. Then it turns palm-down with its fingers curled, moves
        // over the middle and pushes down through the glyph (PierceStart to PierceEnd), which shatters at
        // ShatterAt; the bolts leap from its palm and fingertips from StormStart.
        public const float HandStart = 3.4f, HandDown = 5.4f;
        public const float PartStart = 4.4f, PartEnd = 6.4f;
        public const float GlyphStart = 5.6f, GlyphFull = 10.6f;
        public const float PierceStart = 11.1f, ShatterAt = 11.3f, PierceEnd = 11.6f;
        public const float StormStart = 11.8f;
        // After the bolts: the hand withdraws up into the clouds and is gone, and only then do the clouds drift apart.
        public const float HandGone = 2.6f, CloudsClear = 6.5f;
        public const float Outro = CloudsClear;
        // The final verdict, after the last ordinary bolt: the hand pulls up and turns to point (0-0.9 s), holds,
        // then jabs sharply down and one huge pillar of lightning leaps from the fingertip to the middle; the
        // shockwave plays for VerdictHold.
        public const float VerdictDelay = 1.6f, VerdictHold = 1.0f;

        public static float StormEnd(float stormSeconds) => StormStart + stormSeconds;
        public static float VerdictAt(float stormSeconds) => StormEnd(stormSeconds) + VerdictDelay;
        /// <summary>When the hand starts to withdraw (the outro begins).</summary>
        public static float Finale(float stormSeconds) => VerdictAt(stormSeconds) + VerdictHold;
        public static float End(float stormSeconds) => Finale(stormSeconds) + Outro;
    }

    /// <summary>
    /// The invisible Judgement Mark entity. It has two jobs:
    ///
    /// Storm: spawned where the X goes. It runs the storm's timeline on the server (a bolt every StrikeInterval, each
    /// one hurting what's under it) and removes itself afterwards.
    ///
    /// Skill token: one rides with each online player who has the skill (chunked with their body). It tells that
    /// player's game it has the skill and the trigger settings, so the X can show while they draw. When they shoot,
    /// their game sends the point it showed back through it, and the storm lands exactly there.
    ///
    ///   server -> clients (SyncDebugCommandFull): Begin, Bolt, Token
    ///   client -> server (SyncDebugCommand):     AskState (a game that sees the mark before hearing what it is), Aim
    /// </summary>
    public sealed class JudgementMark : NetworkEntityBehaviour
    {
        private const uint EventBegin = 0, EventBolt = 1, EventToken = 2, EventVerdict = 3;
        private const uint RequestState = 0, RequestAim = 1;
        private enum Mode { None, Storm, Token }

        private MethodSync request, report;
        private JudgementFx fx;

        // message fields (filled before sending, read back on receipt)
        private uint evtKind, evtArcher, evtSeed;
        private Vector3 evtA, evtB, evtC;
        private float evtF1, evtF2, evtF3, evtF4, evtF5, evtF6;
        private uint reqKind;
        private Vector3 reqPoint;
        private float reqFlight;

        // shared state
        private Mode mode;
        private Vector3 xPoint, sky, ground;
        private int archer;
        private float startTime, stormSeconds, radius;

        // client
        private float nextAsk;

        // server
        private float nextBolt;
        private int bolts;
        private bool verdictDone;
        private System.Random rng;
        private Player tokenPlayer;

        public int Archer => archer;
        public bool IsToken => mode == Mode.Token;

        public override void Initialize()
        {
            base.Initialize();
            // The game may reuse a removed entity's object for a new spawn: start clean.
            mode = Mode.None;
            bolts = 0;
            verdictDone = false;
            nextAsk = 0f;
            tokenPlayer = null;
            fx?.Stop();
            request = new MethodSync(Entity, EntityMessageType.SyncDebugCommand, SerializeRequest);
            report = new MethodSync(Entity, EntityMessageType.SyncDebugCommandFull, SerializeReport);
        }

        private void OnDisable()
        {
            if (mode == Mode.Token) SkillClient.Forget(this);
            if (NetworkSceneManager.IsServer && mode == Mode.Token) ArrowWatch.TokenGone(this);
        }

        // =====================================================================================
        //  Server
        // =====================================================================================

        /// <summary>Server: starts the storm (called right after spawning).</summary>
        public void BeginOnServer(Vector3 x, Vector3 skyCentre, Vector3 groundPoint, int archerId)
        {
            mode = Mode.Storm;
            xPoint = x;
            sky = skyCentre;
            ground = groundPoint;
            archer = archerId;
            startTime = Time.time;
            stormSeconds = Mathf.Clamp(Core.StormSeconds.Value, 0.5f, 60f);
            radius = Mathf.Clamp(Core.StrikeRadius.Value, 0.5f, 40f);
            rng = new System.Random(Environment.TickCount ^ archerId);
            nextBolt = startTime + Timeline.StormStart;
            SendBegin(null);
            if (!ApplicationManager.IsHeadless) Fx()?.Begin(xPoint, sky, ground, archer, 0f, stormSeconds, radius);
        }

        /// <summary>Server: makes this the skill token for <paramref name="player"/>.</summary>
        public void BeginTokenOnServer(Player player)
        {
            mode = Mode.Token;
            tokenPlayer = player;
            archer = player.UserInfo.Identifier;
            SendToken(null);
        }

        /// <summary>Server: re-sends the token (after a storm, so the archer's game knows the cooldown).</summary>
        public void RefreshToken() { if (mode == Mode.Token) SendToken(null); }

        private JudgementFx Fx()
        {
            if (ApplicationManager.IsHeadless) return null;
            if (fx == null) fx = gameObject.GetComponent<JudgementFx>() ?? gameObject.AddComponent<JudgementFx>();
            return fx;
        }

        private void Update()
        {
            if (request == null || Entity == null || Entity.IsBeingDestroyed) return;
            if (NetworkSceneManager.IsServer) ServerTick();
            else if (mode == Mode.None && Time.unscaledTime >= nextAsk)
            {
                nextAsk = Time.unscaledTime + 0.5f;
                reqKind = RequestState;
                request.SendToChunks();
            }
        }

        private void ServerTick()
        {
            if (mode == Mode.None)
            {
                // Spawned some other way (a leftover from a crash, or the spawn command): nothing to do, so remove it.
                if (Core.Verbose.Value) Core.Log.Msg("Removing a Judgement Mark that has no job.");
                Entity.SceneDestroy();
                return;
            }
            if (mode == Mode.Token)
            {
                // Ride along with the player (it is also chunked with them).
                PlayerController pc = tokenPlayer != null ? tokenPlayer.PlayerController : null;
                if (pc == null) { Entity.SceneDestroy(); return; }
                Vector3 at = pc.transform.position + Vector3.up * 0.2f;
                if ((transform.position - at).sqrMagnitude > 1f) transform.position = at;
                return;
            }

            // It floats: pin it where the storm is.
            if ((transform.position - sky).sqrMagnitude > 0.01f) transform.position = sky;
            float t = Time.time - startTime;
            float stormEnd = startTime + Timeline.StormEnd(stormSeconds);
            float interval = Mathf.Max(0.05f, Core.StrikeInterval.Value);
            while (Time.time >= nextBolt && nextBolt < stormEnd)
            {
                nextBolt += interval;
                Bolt();
            }
            if (!verdictDone && t >= Timeline.VerdictAt(stormSeconds))
            {
                verdictDone = true;
                Verdict();
            }
            if (t >= Timeline.End(stormSeconds) + 0.5f)
            {
                if (Core.Verbose.Value) Core.Log.Msg($"Judgement storm over ({bolts} bolts).");
                Entity.SceneDestroy();
            }
        }

        /// <summary>Server: picks where the next bolt lands, hurts what's there, and tells everyone to draw it.</summary>
        private void Bolt()
        {
            // The first bolt goes straight down the middle; the rest land anywhere in the circle.
            float a = (float)(rng.NextDouble() * Math.PI * 2.0);
            float r = bolts == 0 ? 0f : radius * Mathf.Sqrt((float)rng.NextDouble());
            Vector3 flat = new Vector3(ground.x + Mathf.Cos(a) * r, 0f, ground.z + Mathf.Sin(a) * r);
            Vector3 top = new Vector3(flat.x, sky.y, flat.z);
            Vector3 land;
            if (Physics.Raycast(top, Vector3.down, out RaycastHit hit, (sky.y - ground.y) + 40f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                land = hit.point;
            else
                land = new Vector3(flat.x, ground.y, flat.z);

            // Where on the glyph it comes from: near the middle, drifting toward its landing spot.
            Vector3 from = sky + new Vector3(flat.x - ground.x, 0f, flat.z - ground.z) * 0.6f - Vector3.up * 4f;
            uint seed = (uint)rng.Next();
            bool first = bolts == 0;
            bolts++;
            StrikeDamage.Apply(land, Entity, archer);

            evtKind = EventBolt;
            evtA = from;
            evtB = land;
            evtSeed = seed | (first ? 1u : 0u) << 31;
            report.SendToChunks();
            if (!ApplicationManager.IsHeadless) Fx()?.Bolt(from, land, evtSeed);
        }

        /// <summary>Server: the final verdict, one huge strike in the middle that hurts everything in a wide circle.</summary>
        private void Verdict()
        {
            Vector3 land;
            Vector3 top = new Vector3(ground.x, sky.y, ground.z);
            if (Physics.Raycast(top, Vector3.down, out RaycastHit hit, (sky.y - ground.y) + 40f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                land = hit.point;
            else
                land = ground;
            Vector3 from = sky - Vector3.up * 4f;
            StrikeDamage.Apply(land, Entity, archer, Mathf.Clamp(Core.VerdictRadius.Value, 0.5f, 30f), Mathf.Max(0f, Core.VerdictDamage.Value), "Verdict");
            if (Core.Verbose.Value) Core.Log.Msg($"The final verdict strikes {land}.");

            evtKind = EventVerdict;
            evtA = from;
            evtB = land;
            evtSeed = (uint)rng.Next();
            report.SendToChunks();
            if (!ApplicationManager.IsHeadless) Fx()?.Verdict(from, land, evtSeed);
        }

        private void SendBegin(IPlayer to)
        {
            evtKind = EventBegin;
            evtA = xPoint;
            evtB = sky;
            evtC = ground;
            evtArcher = (uint)archer;
            evtF1 = Time.time - startTime;
            evtF2 = stormSeconds;
            evtF3 = radius;
            evtF4 = 0f;
            Send(to);
        }

        private void SendToken(IPlayer to)
        {
            evtKind = EventToken;
            evtA = evtB = evtC = Vector3.zero;
            evtArcher = (uint)archer;
            evtF1 = Core.TriggerDistance.Value;
            evtF2 = Core.TriggerHeight.Value;
            evtF3 = Core.MinShotSpeed.Value;
            evtF4 = ArrowWatch.CooldownLeft(archer);
            evtF5 = Core.MinSkyHeight.Value;
            evtF6 = Core.StrikeRadius.Value;
            Send(to);
        }

        private void Send(IPlayer to)
        {
            if (to != null) report.SendToPlayer(to);
            else report.SendToChunks();
        }

        // =====================================================================================
        //  Client
        // =====================================================================================

        /// <summary>Client: tells the server where this player's X was when they let go, and how long the arrow takes to get there.</summary>
        public void SendAim(Vector3 point, float flightSeconds)
        {
            if (mode != Mode.Token || request == null) return;
            reqKind = RequestAim;
            reqPoint = point;
            reqFlight = flightSeconds;
            request.SendToChunks();
        }

        // =====================================================================================
        //  Messages
        // =====================================================================================

        private void SerializeRequest(IPlayer player, Stream stream)
        {
            uint kind = reqKind;
            stream.SerializeUnsignedInt(ref kind);
            if (kind == RequestAim)
            {
                Vector3 p = reqPoint;
                float f = reqFlight;
                stream.SerializeVector3(ref p);
                stream.SerializeFloat(ref f);
                if (stream.IsReading && NetworkSceneManager.IsServer && mode == Mode.Token && player is Player sender &&
                    sender.UserInfo != null && sender.UserInfo.Identifier == archer && Finite(p) && !float.IsNaN(f))
                    ArrowWatch.AimReceived(sender, p, f);
                return;
            }
            if (!stream.IsReading || !NetworkSceneManager.IsServer || player == null) return;
            if (mode == Mode.Storm) SendBegin(player);
            else if (mode == Mode.Token) SendToken(player);
        }

        private void SerializeReport(IPlayer player, Stream stream)
        {
            uint kind = evtKind, who = evtArcher, seed = evtSeed;
            Vector3 a = evtA, b = evtB, c = evtC;
            float f1 = evtF1, f2 = evtF2, f3 = evtF3, f4 = evtF4, f5 = evtF5, f6 = evtF6;
            stream.SerializeUnsignedInt(ref kind);
            if (kind == EventBolt || kind == EventVerdict)
            {
                stream.SerializeVector3(ref a);
                stream.SerializeVector3(ref b);
                stream.SerializeUnsignedInt(ref seed);
            }
            else
            {
                if (kind == EventBegin)
                {
                    stream.SerializeVector3(ref a);
                    stream.SerializeVector3(ref b);
                    stream.SerializeVector3(ref c);
                }
                stream.SerializeUnsignedInt(ref who);
                stream.SerializeFloat(ref f1);
                stream.SerializeFloat(ref f2);
                stream.SerializeFloat(ref f3);
                stream.SerializeFloat(ref f4);
                if (kind == EventToken)
                {
                    stream.SerializeFloat(ref f5);
                    stream.SerializeFloat(ref f6);
                }
            }
            if (!stream.IsReading || NetworkSceneManager.IsServer) return;
            if (float.IsNaN(f1) || float.IsNaN(f2) || float.IsNaN(f3) || float.IsNaN(f4)) return;

            if (kind == EventBegin)
            {
                if (mode != Mode.None || !Finite(a) || !Finite(b) || !Finite(c)) return;
                mode = Mode.Storm;
                xPoint = a;
                sky = b;
                ground = c;
                archer = (int)who;
                stormSeconds = Mathf.Clamp(f2, 0.5f, 60f);
                radius = Mathf.Clamp(f3, 0.5f, 40f);
                startTime = Time.time - Mathf.Clamp(f1, 0f, 120f);
                Fx()?.Begin(xPoint, sky, ground, archer, Time.time - startTime, stormSeconds, radius);
            }
            else if (kind == EventBolt)
            {
                if (Finite(a) && Finite(b)) Fx()?.Bolt(a, b, seed);
            }
            else if (kind == EventVerdict)
            {
                if (Finite(a) && Finite(b)) Fx()?.Verdict(a, b, seed);
            }
            else if (kind == EventToken)
            {
                mode = Mode.Token;
                archer = (int)who;
                if (float.IsNaN(f5) || float.IsNaN(f6)) return;
                SkillClient.Token(this, f1, f2, f3, f4, f5, f6);
            }
        }

        private static bool Finite(Vector3 v) =>
            !float.IsNaN(v.x) && !float.IsInfinity(v.x) && !float.IsNaN(v.y) && !float.IsInfinity(v.y) && !float.IsNaN(v.z) && !float.IsInfinity(v.z);
    }
}

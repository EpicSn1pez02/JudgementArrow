using System;
using System.Collections.Generic;
using System.Linq;
using Alta.Chunks;
using Alta.Networking;
using ATT.Saving;
using UnityEngine;

namespace JudgementArrow
{
    /// <summary>
    /// Server side of the skill.
    ///
    /// Tokens: every online player who has the skill gets a hidden skill token (a Judgement Mark chunked with them), so
    /// their game knows to show the X while they draw.
    ///
    /// Shots: when such a player looses an arrow, their game sends the point its X was showing. The storm goes there,
    /// starting when the arrow would arrive. If that point never comes (an old client, a lost message), the server
    /// follows the arrow itself and places the X once it has flown <c>TriggerDistance</c> or climbed
    /// <c>TriggerHeight</c>, at the top of a high arc, where it hits something, or after 6 seconds.
    /// </summary>
    internal static class ArrowWatch
    {
        private sealed class Flight
        {
            public Arrow Arrow;
            public Player Shooter;
            public Vector3 Start, Last;
            public float StartTime, Peak;
            public bool Climbed;
        }

        private sealed class Aim
        {
            public Vector3 Point;
            public float Flight, Received;
        }

        private sealed class Pending
        {
            public Vector3 Point;
            public Player Shooter;
            public float At;
            public string Reason;
        }

        private static readonly List<Flight> flights = new List<Flight>();
        private static readonly Dictionary<int, Aim> aims = new Dictionary<int, Aim>();
        private static readonly List<Pending> pending = new List<Pending>();
        private static readonly Dictionary<int, float> nextAllowed = new Dictionary<int, float>();
        private static readonly Dictionary<int, JudgementMark> tokens = new Dictionary<int, JudgementMark>();
        private static float nextTokenCheck;
        private const float MaxFlightSeconds = 6f;
        private const float AimFreshSeconds = 1.5f;

        public static float CooldownLeft(int id) => nextAllowed.TryGetValue(id, out float until) ? Mathf.Max(0f, until - Time.time) : 0f;

        // =====================================================================================
        //  Shots
        // =====================================================================================

        /// <summary>Harmony postfix on <see cref="Shooter.Shoot"/>. Runs on the server when the shot reaches it, and in the archer's own game.</summary>
        public static void AfterShoot(Shooter __instance, Pickup pickup, bool isFromNetwork)
        {
            try
            {
                if (!NetworkSceneManager.IsServer)
                {
                    if (!isFromNetwork) AimX.Released(pickup);
                    return;
                }
                if (pickup == null) return;
                Arrow arrow = pickup.GetComponent<Arrow>();
                Player shooter = pickup.LastPlayerInteractor != null ? pickup.LastPlayerInteractor.NetworkPlayer : null;
                if (shooter == null && __instance != null) shooter = NearestPlayer(__instance.transform.position, 3f);
                if (arrow == null || shooter?.UserInfo == null) return;
                int id = shooter.UserInfo.Identifier;
                if (!Core.Granted.Has(id)) return;

                float speed = arrow.Rigidbody != null ? arrow.Rigidbody.velocity.magnitude : 0f;
                string name = shooter.UserInfo.Username;
                if (speed < Core.MinShotSpeed.Value)
                {
                    if (Core.Verbose.Value) Core.Log.Msg($"{name} shot at {speed:0.#} m/s: too weak to call the storm (needs {Core.MinShotSpeed.Value:0.#}).");
                    return;
                }
                if (CooldownLeft(id) > 0f)
                {
                    if (Core.Verbose.Value) Core.Log.Msg($"{name}'s storm is cooling down ({CooldownLeft(id):0}s left).");
                    return;
                }
                foreach (Flight f in flights)
                    if (f.Shooter == shooter) return;   // one marked arrow in the air at a time

                if (Core.Verbose.Value) Core.Log.Msg($"{name} loosed a Judgement Arrow at {speed:0.#} m/s.");
                // The storm goes where the real arrow really is when a rule is met (the archer's game only predicts it).
                aims.Remove(id);
                Vector3 at = pickup.transform.position;
                flights.Add(new Flight { Arrow = arrow, Shooter = shooter, Start = at, Last = at, StartTime = Time.time, Peak = at.y });

            }
            catch (Exception e)
            {
                Core.Log.Error("Judgement Arrow shot check failed: " + e);
            }
        }

        /// <summary>The archer's game says where its X was at the moment they let go (may arrive just before or after the shot).</summary>
        public static void AimReceived(Player sender, Vector3 point, float flightSeconds)
        {
            int id = sender.UserInfo.Identifier;
            if (!Core.Granted.Has(id)) return;
            // Since v1.6 the server follows the real arrow (the prediction could be off by a few metres); the
            // archer's predicted point is only logged, for comparing.
            if (Core.Verbose.Value) Core.Log.Msg($"{sender.UserInfo.Username}'s game predicted the storm at {point} ({flightSeconds:0.00}s).");
            return;
#pragma warning disable CS0162
            // Never further than the X could really be from the archer.
            PlayerController pc = sender.PlayerController;
            float reach = Core.TriggerDistance.Value + 15f;
            if (pc == null || Vector3.Distance(pc.transform.position, point) > reach)
            {
                Core.Log.Warning($"{sender.UserInfo.Username}'s aim point was too far away; following the arrow instead.");
                return;
            }
            flightSeconds = Mathf.Clamp(flightSeconds, 0f, 3f);
            // Shot already seen and being followed? Swap the follow for the aim point.
            for (int i = 0; i < flights.Count; i++)
            {
                Flight f = flights[i];
                if (f.Shooter != sender || Time.time - f.StartTime > AimFreshSeconds) continue;
                flights.RemoveAt(i);
                Schedule(sender, point, Mathf.Max(0f, flightSeconds - (Time.time - f.StartTime)), "where their X was");
                return;
            }
            aims[id] = new Aim { Point = point, Flight = flightSeconds, Received = Time.time };
#pragma warning restore CS0162
        }

        /// <summary>Starts the cooldown now and calls the storm after <paramref name="delay"/> (when the arrow gets there).</summary>
        private static void Schedule(Player shooter, Vector3 point, float delay, string reason)
        {
            int id = shooter.UserInfo.Identifier;
            nextAllowed[id] = Time.time + Mathf.Max(0f, Core.Cooldown.Value) + delay;
            if (tokens.TryGetValue(id, out JudgementMark token) && token != null) token.RefreshToken();
            pending.Add(new Pending { Point = point, Shooter = shooter, At = Time.time + delay, Reason = reason });
        }

        public static void Tick()
        {
            if (!NetworkSceneManager.IsServer) return;
            if (Time.unscaledTime >= nextTokenCheck) { nextTokenCheck = Time.unscaledTime + 1f; CheckTokens(); }

            for (int i = pending.Count - 1; i >= 0; i--)
            {
                if (Time.time < pending[i].At) continue;
                Pending p = pending[i];
                pending.RemoveAt(i);
                string refused = CallStorm(p.Point, p.Shooter, p.Reason, startCooldown: false);
                if (refused != null) Core.Log.Warning(refused);
            }

            for (int i = flights.Count - 1; i >= 0; i--)
            {
                Flight f = flights[i];
                string mark = null;
                Vector3 pos = f.Last;
                if (f.Arrow == null || f.Arrow.Entity == null || f.Arrow.Entity.IsBeingDestroyed)
                    mark = "arrow gone";
                else
                {
                    pos = f.Arrow.transform.position;
                    float age = Time.time - f.StartTime;
                    float travelled = Vector3.Distance(f.Start, pos);
                    float rise = pos.y - f.Start.y;
                    if (pos.y > f.Peak) f.Peak = pos.y;
                    if (rise > 3f) f.Climbed = true;

                    if (travelled >= Core.TriggerDistance.Value) mark = $"flew {travelled:0} m";
                    else if (rise >= Core.TriggerHeight.Value) mark = $"climbed {rise:0} m";
                    else if (f.Climbed && pos.y < f.Peak - 0.5f) { mark = $"top of its arc ({f.Peak - f.Start.y:0} m up)"; pos.y = f.Peak; }
                    else if (age > 0.15f && !f.Arrow.IsInFlight) mark = $"hit something after {travelled:0} m";
                    else if (age > MaxFlightSeconds) mark = "flew for 6 s";
                }

                if (mark == null) { f.Last = pos; continue; }
                flights.RemoveAt(i);
                if (Vector3.Distance(f.Start, pos) < 4f)
                {
                    if (Core.Verbose.Value) Core.Log.Msg($"{f.Shooter.UserInfo?.Username}'s arrow stopped within 4 m ({mark}): no storm.");
                    continue;
                }
                string refused = CallStorm(pos, f.Shooter, "followed the arrow: " + mark);
                if (refused != null) Core.Log.Warning(refused);
            }
        }

        // =====================================================================================
        //  Skill tokens
        // =====================================================================================

        private static void CheckTokens()
        {
            try
            {
                var online = new Dictionary<int, Player>();
                foreach (var ip in Player.AllPlayers)
                    if (ip is Player p && p.UserInfo != null && p.PlayerController != null && p.PlayerController.Entity != null)
                        online[p.UserInfo.Identifier] = p;

                foreach (int id in tokens.Keys.ToList())
                {
                    JudgementMark t = tokens[id];
                    if (t == null || t.Entity == null || t.Entity.IsBeingDestroyed) { tokens.Remove(id); continue; }
                    if (!online.ContainsKey(id) || !Core.Granted.Has(id))
                    {
                        tokens.Remove(id);
                        t.Entity.SceneDestroy();
                    }
                }
                foreach (var kv in online)
                {
                    if (!Core.Granted.Has(kv.Key) || tokens.ContainsKey(kv.Key)) continue;
                    JudgementMark token = SpawnToken(kv.Value);
                    if (token != null) tokens[kv.Key] = token;
                }
            }
            catch (Exception e)
            {
                Core.Log.Error("Judgement skill tokens failed: " + e);
            }
        }

        private static JudgementMark SpawnToken(Player player)
        {
            NetworkEntity body = player.PlayerController.Entity;
            Vector3 at = player.PlayerController.transform.position + Vector3.up * 0.2f;
            NetworkEntity entity = SpawnHelper.Spawn(MarkItem.PrefabHash, SpawnData.Default, body, SaveMode.Ignore,
                position: e => { e.transform.position = at; e.transform.rotation = Quaternion.identity; });
            JudgementMark mark = entity != null ? entity.GetComponent<JudgementMark>() : null;
            if (mark == null)
            {
                if (entity != null) entity.SceneDestroy();
                Core.Log.Warning("Couldn't give " + player.UserInfo.Username + " a skill token; their X won't show while drawing.");
                return null;
            }
            mark.BeginTokenOnServer(player);
            if (Core.Verbose.Value) Core.Log.Msg($"{player.UserInfo.Username} has the Judgement Arrow: skill token given.");
            return mark;
        }

        public static void TokenGone(JudgementMark token)
        {
            foreach (var kv in tokens.Where(kv => kv.Value == token).ToList()) tokens.Remove(kv.Key);
        }

        // =====================================================================================
        //  Calling the storm
        // =====================================================================================

        /// <summary>The player whose head is nearest <paramref name="at"/> (within <paramref name="within"/> m).</summary>
        private static Player NearestPlayer(Vector3 at, float within)
        {
            Player best = null;
            float bestD = within * within;
            foreach (var ip in Player.AllPlayers)
            {
                var p = ip as Player;
                if (p?.PlayerController == null) continue;
                Transform head = p.PlayerController.Head;
                Vector3 pos = head != null ? head.position : p.PlayerController.transform.position;
                float d = (pos - at).sqrMagnitude;
                if (d < bestD) { bestD = d; best = p; }
            }
            return best;
        }

        /// <summary>
        /// Places the X at <paramref name="at"/> and starts the storm (server). Returns why it couldn't, or null.
        /// </summary>
        public static string CallStorm(Vector3 at, Player shooter, string reason, bool startCooldown = true)
        {
            try
            {
                if (!NetworkSceneManager.IsServer) return "Only the server can call a storm.";
                int id = shooter?.UserInfo?.Identifier ?? 0;
                if (id != 0 && startCooldown)
                {
                    nextAllowed[id] = Time.time + Mathf.Max(0f, Core.Cooldown.Value);
                    if (tokens.TryGetValue(id, out JudgementMark token) && token != null) token.RefreshToken();
                }

                // The ground straight under the X (whatever is solid: terrain, a roof, a tree).
                Vector3 ground;
                if (Physics.Raycast(at - Vector3.up * 0.5f, Vector3.down, out RaycastHit hit, 400f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                    ground = hit.point;
                else
                    ground = at - Vector3.up * 30f;
                Vector3 sky = at;
                float minSky = Mathf.Max(6f, Core.MinSkyHeight.Value);
                if (sky.y < ground.y + minSky) sky.y = ground.y + minSky;

                NetworkEntity entity = SpawnHelper.Spawn(MarkItem.PrefabHash, SpawnData.Default,
                    (Chunk)LocationChunkHelper.GetBestContaining(sky),
                    position: e =>
                    {
                        e.transform.position = sky;
                        e.transform.rotation = Quaternion.identity;
                        if (e.Prefab != null) e.Prefab.SaveMode = SaveMode.Ignore;   // never saved: a storm is over in seconds
                    });
                JudgementMark mark = entity != null ? entity.GetComponent<JudgementMark>() : null;
                if (mark == null)
                {
                    if (entity != null) entity.SceneDestroy();
                    return "Couldn't spawn the Judgement mark (prefab " + MarkItem.PrefabHash + ").";
                }
                mark.BeginOnServer(at, sky, ground, id);
                if (Core.Verbose.Value)
                    Core.Log.Msg($"Judgement called by {shooter?.UserInfo?.Username ?? "?"} ({reason}): X at {at}, clouds at {sky.y - ground.y:0} m over the ground at {ground}.");
                return null;
            }
            catch (Exception e)
            {
                return "Couldn't call the storm: " + e;
            }
        }
    }
}

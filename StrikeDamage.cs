using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Alta.Impact;
using Alta.Intelligence;
using Alta.Networking;
using UnityEngine;

namespace JudgementArrow
{
    /// <summary>
    /// What a bolt hurts (server): creatures, the combat dummy, and players (all but the archer; PvP only if PlayersNeedPvP), within
    /// <c>HitRadius</c> of where it lands. Buildings and other things with health are left alone (no griefing).
    /// Delivered as a real impact, like the RuneCast Rifle's shot, so armour, weaknesses and creature reactions apply.
    /// </summary>
    internal static class StrikeDamage
    {
        public static void Apply(Vector3 point, NetworkEntity source, int archerId) =>
            Apply(point, source, archerId, Mathf.Clamp(Core.HitRadius.Value, 0.1f, 20f), Mathf.Max(0f, Core.Damage.Value), "Bolt");

        public static void Apply(Vector3 point, NetworkEntity source, int archerId, float radius, float boltDamage, string what)
        {
            try
            {
                var targets = new Dictionary<HealthObject, string>();

                // Creatures, by distance to their body (their colliders don't reliably show up in physics queries on the server).
                foreach (Agent agent in LiveAgents())
                {
                    if (agent == null || !agent.isActiveAndEnabled) continue;
                    Vector3 at = agent.Rigidbody != null ? agent.Rigidbody.worldCenterOfMass : agent.transform.position;
                    if (!Near(at, point, radius)) continue;
                    NetworkEntity root = agent.GetComponentInParent<NetworkEntity>();
                    root = root != null ? (root.PrefabRoot ?? root) : null;
                    HealthObject ho = root != null ? root.GetComponentInChildren<HealthObject>(true) : agent.GetComponentInChildren<HealthObject>(true);
                    if (ho != null && !targets.ContainsKey(ho)) targets[ho] = Name(ho);
                }

                // Players and the combat dummy, by their colliders.
                foreach (Collider c in Physics.OverlapSphere(point + Vector3.up * 1f, radius + 1f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                {
                    HealthObject ho = HealthOf(c);
                    if (ho == null || targets.ContainsKey(ho)) continue;
                    if (ho is FakePlayerHealth || ho.GetComponentInParent<PlayerController>() != null) targets[ho] = Name(ho);
                }

                if (targets.Count == 0)
                {
                    if (Core.Verbose.Value) Core.Log.Msg($"{what} at {point}: nothing to hurt.");
                    return;
                }

                var settings = Alta.Networking.Servers.ServerHandler.Current?.ServerConfig?.Settings;
                ImpactType type = ParseType(Core.DamageType.Value);
                foreach (var t in targets)
                {
                    HealthObject target = t.Key;
                    float damage = boltDamage;
                    PlayerController victim = target is FakePlayerHealth ? null : target.GetComponentInParent<PlayerController>();
                    if (victim != null)
                    {
                        bool pvp = settings == null || settings.IsPVPEnabled;
                        if (Core.PlayersNeedPvP.Value && !pvp) { if (Core.Verbose.Value) Core.Log.Msg($"{what} missed {t.Value}: PvP is off."); continue; }
                        if (!Core.HurtShooter.Value && victim.NetworkPlayer?.UserInfo != null && victim.NetworkPlayer.UserInfo.Identifier == archerId)
                        { if (Core.Verbose.Value) Core.Log.Msg($"{what} spared {t.Value}: they shot the arrow."); continue; }
                        if (pvp && settings != null) damage *= settings.PVPMultiplier;
                    }
                    Vector3 down = Vector3.down;
                    var hit = new ImpactHit(damage, 0f, 1f, 1f, DetectorOf(target), type, point, Vector3.up, down, null, source, null);
                    float before = target.Health;
                    target.DetectImpact(hit);
                    if (Core.Verbose.Value)
                        Core.Log.Msg($"{what} hit {t.Value} for {hit.HealthDamage:0.#} ({type}): health {before:0.#} -> {target.Health:0.#} (max {target.MaxHealth:0.#}).");
                }
            }
            catch (Exception e)
            {
                Core.Log.Error("Bolt damage failed: " + e);
            }
        }

        /// <summary>Within the radius sideways, and from a little under the ground to a tall creature's height above it.</summary>
        private static bool Near(Vector3 at, Vector3 point, float radius)
        {
            Vector2 d = new Vector2(at.x - point.x, at.z - point.z);
            float up = at.y - point.y;
            return d.sqrMagnitude <= radius * radius && up > -2f && up < 6f;
        }

        private static ImpactType ParseType(string s)
        {
            try { return (ImpactType)Enum.Parse(typeof(ImpactType), (s ?? "").Trim(), true); }
            catch { return ImpactType.Pierce; }
        }

        private static ImpactDetector DetectorOf(HealthObject ho)
        {
            NetworkEntity root = ho.Entity != null ? (ho.Entity.PrefabRoot ?? ho.Entity) : null;
            return root != null ? root.GetComponentInChildren<ImpactDetector>(true) : ho.GetComponentInChildren<ImpactDetector>(true);
        }

        private static HealthObject HealthOf(Collider c)
        {
            Rigidbody rb = c.attachedRigidbody;
            ImpactDetector det = (rb != null ? rb.GetComponent<ImpactDetector>() : null) ?? c.GetComponent<ImpactDetector>();
            if (det != null && det.HasHealth && det.HealthTarget != null) return det.HealthTarget;
            return c.GetComponentInParent<HealthObject>();
        }

        private static string Name(HealthObject ho)
        {
            NetworkEntity e = ho.Entity != null ? (ho.Entity.PrefabRoot ?? ho.Entity) : null;
            string n = e != null && e.Prefab != null ? (PrefabManager.GetPrefab(e.Prefab.Hash)?.name ?? e.Prefab.name) : ho.name;
            n = System.Text.RegularExpressions.Regex.Replace(n ?? "something", @"^\d+\s*-\s*", "").Replace("(Clone)", "");
            return n.Trim();
        }

        private static readonly FieldInfo AgentsField =
            typeof(AgentUpdater).GetField("agents", BindingFlags.Instance | BindingFlags.NonPublic);

        private static IEnumerable<Agent> LiveAgents()
        {
            var list = AgentUpdater.Instance != null ? AgentsField?.GetValue(AgentUpdater.Instance) as IEnumerable : null;
            if (list == null) return UnityEngine.Object.FindObjectsOfType<Agent>();
            return list.OfType<Agent>().ToList();
        }
    }
}

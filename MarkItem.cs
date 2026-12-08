using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Alta;
using Alta.Inventory;
using Alta.Networking;
using MelonLoader;
using UnityEngine;

namespace JudgementArrow
{
    /// <summary>
    /// The "Judgement Mark": an invisible, untouchable networked thing the server spawns where the X goes. It carries the
    /// storm's messages to every nearby game and lives only as long as the storm. Cloned from Crystal Gem Blue with fixed
    /// hashes (the same technique as the user's other mods), so server and clients agree without SyncLib.
    /// </summary>
    internal static class MarkItem
    {
        public const string SourceItemName = "Crystal Gem Blue";
        public const string Name = "Judgement Mark";
        public const uint ItemHash = 0x4A444701;   // "JDG" 01
        // Fixed. Taken by the user's own mods: Capture Orbs 21249/21250, Lucky Spriggull 21251/21252,
        // RuneCast Rifle 21260, Clockwork Grapple 21261, Splash Vials 21262, ODM Gear 21263.
        public const uint PrefabHash = 21264;

        private static readonly BindingFlags Stat = BindingFlags.Static | BindingFlags.NonPublic;
        private static GameObject staging;

        public static void Register(MelonLogger.Instance log)
        {
            HashedGeneralValue<Item>.CheckItems();
            PrefabManager.PrepareSpawnSetups();

            Dictionary<uint, Item> items = Registry<Item>();
            if (items.TryGetValue(ItemHash, out Item existing))
            {
                if (existing != null && existing.name == Name) return;
                throw new InvalidOperationException($"Item hash {ItemHash:X} is already used by {existing?.name}.");
            }
            if (PrefabManager.Exists(PrefabHash))
                throw new InvalidOperationException($"Prefab hash {PrefabHash} is already used.");

            Item source = HashedGeneralValue<Item>.All.FirstOrDefault(i => i != null && i.name == SourceItemName);
            if (source == null || source.Prefab == null)
                throw new InvalidOperationException("Could not find source item " + SourceItemName + ".");

            Item item = UnityEngine.Object.Instantiate(source);
            item.name = Name;
            SetHash(item, ItemHash);
            var comps = new List<ItemComponent>();
            foreach (ItemComponent c in source.Components)
            {
                if (c == null) continue;
                ItemComponent copy = UnityEngine.Object.Instantiate(c);
                ((IItemComponent)copy).Initialize(item);
                comps.Add(copy);
            }
            typeof(Item).GetField("components", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(item, comps);

            if (staging == null)
            {
                staging = new GameObject("Judgement Mark template (inactive)");
                staging.SetActive(false);
                UnityEngine.Object.DontDestroyOnLoad(staging);
            }
            GameObject go = UnityEngine.Object.Instantiate(source.Prefab.gameObject, staging.transform, false);
            go.name = Name;
            go.SetActive(true);
            NetworkPrefab prefab = go.GetComponent<NetworkPrefab>();
            Pickup pickup = go.GetComponent<Pickup>();
            NetworkEntity entity = go.GetComponent<NetworkEntity>();
            if (prefab == null || pickup == null || entity == null)
                throw new InvalidOperationException(SourceItemName + " prefab has no NetworkPrefab/Pickup/NetworkEntity.");

            typeof(NetworkPrefab).GetField("hash", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(prefab, (int)PrefabHash);
            pickup.Item = item;
            item.Prefab = prefab;
            Strip(go);
            AddBehaviour(go, entity);
            prefab.Initialize();

            typeof(PrefabManager).GetMethod("AddToPrefabMap", Stat).Invoke(null, new object[] { new[] { prefab } });
            items.Add(item.Hash, item);
            log.Msg($"Registered {Name} (item {ItemHash:X}, prefab {PrefabHash}).");
        }

        /// <summary>
        /// Invisible and untouchable: the gem's mesh is blanked, its colliders are switched off (nothing can grab, hit or
        /// knock it), and it floats. The components themselves stay, so the networked shape matches the server's.
        /// </summary>
        private static void Strip(GameObject root)
        {
            var blank = new Mesh { name = "Judgement Mark Hidden" };
            foreach (MeshFilter mf in root.GetComponentsInChildren<MeshFilter>(true)) mf.sharedMesh = blank;
            foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true)) r.enabled = false;
            foreach (Collider c in root.GetComponentsInChildren<Collider>(true)) c.enabled = false;
            foreach (BreakOnImpact b in root.GetComponentsInChildren<BreakOnImpact>(true))
                foreach (string f in new[] { "breakVelocitySquared", "hitVelocitySquared" })
                    typeof(BreakOnImpact).GetField(f, BindingFlags.Instance | BindingFlags.NonPublic)?.SetValue(b, float.MaxValue);
            Rigidbody rb = root.GetComponent<Rigidbody>();
            if (rb != null)
            {
                rb.useGravity = false;
                rb.isKinematic = true;
            }
        }

        /// <summary>
        /// Adds <see cref="JudgementMark"/> as one of the entity's own network behaviours (so its messages are set up) and
        /// the client-side <see cref="JudgementFx"/>.
        /// </summary>
        private static void AddBehaviour(GameObject root, NetworkEntity entity)
        {
            JudgementMark mark = root.AddComponent<JudgementMark>();
            typeof(NetworkEntityBehaviour).GetField("entity", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(mark, entity);

            FieldInfo listF = typeof(NetworkEntity).GetField("networkEntityBehaviours", BindingFlags.Instance | BindingFlags.NonPublic);
            var list = (MonoBehaviour[])listF.GetValue(entity) ?? new MonoBehaviour[0];
            listF.SetValue(entity, list.Concat(new MonoBehaviour[] { mark }).ToArray());
            typeof(NetworkEntity).GetField("hasNetworkBehaviours", BindingFlags.Instance | BindingFlags.NonPublic)?.SetValue(entity, true);
        }

        private static void SetHash(HashedGeneralValue value, uint hash)
        {
            typeof(HashedGeneralValue).GetField("hash", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(value, (int)hash);
            if (value.Hash != hash) throw new InvalidOperationException("Could not assign hash " + hash + ".");
        }

        private static Dictionary<uint, T> Registry<T>() where T : HashedGeneralValue<T> =>
            (Dictionary<uint, T>)typeof(HashedGeneralValue<T>).GetField("items", Stat).GetValue(null);
    }
}

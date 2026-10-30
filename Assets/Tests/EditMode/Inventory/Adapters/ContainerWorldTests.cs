using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Zombera.Characters;
using Zombera.Interiors;
using Zombera.Interaction;
using Zombera.Inventory;
using Zombera.Props;

namespace Zombera.Tests.Inventory
{
    /// <summary>
    ///     Unity-only coverage for I4: the container resolver provider (§10.30) and the shared-store
    ///     rule (§10.31). The core rules behind the transfer are covered offline.
    /// </summary>
    public sealed class ContainerWorldTests
    {
        private const string RegistryPath =
            "Assets/02_Shared/ScriptableObjects/Items/ItemSaveRegistry.asset";

        private readonly List<GameObject> _objects = new();
        private readonly List<Component> _lifecycle = new();
        private readonly FakeTheftReporter _theft = new();
        private int _houseId;

        [SetUp]
        public void SetUp()
        {
            InventoryWorld.Reset();
            InventoryRuntime.ResetForTests();
            HouseRegistry.ResetForNewSession();
            ContainerIdAllocator.ResetForTests();
            InventorySeams.ResetForTests();
            ContainerInteractionProvider.Unregister();
            AssetDatabase.LoadAssetAtPath<ItemSaveRegistry>(RegistryPath);
            _houseId = RegisterHouse(new Vector3(100f, 0f, 100f));
        }

        [TearDown]
        public void TearDown()
        {
            InventoryWorld.Reset();
            ContainerInteractionProvider.Unregister();
            HouseRegistry.ResetForNewSession();
            InventorySeams.ResetForTests();
            ContainerIdAllocator.ResetForTests();
            for (var i = 0; i < _lifecycle.Count; i++)
                EditModeLifecycle.Stop(_lifecycle[i]);

            _lifecycle.Clear();
            for (var i = 0; i < _objects.Count; i++)
            {
                if (_objects[i] != null) UnityEngine.Object.DestroyImmediate(_objects[i]);
            }

            _objects.Clear();
            InventoryRuntime.ResetForTests();
        }

        [Test]
        public void Provider_HasContainerKindAndPriorityTwoHundred()
        {
            ContainerInteractionProvider.EnsureRegistered();

            Assert.AreEqual("container", ContainerInteractionProvider.Instance.Kind);
            Assert.AreEqual(200, ContainerInteractionProvider.Instance.Priority);
            Assert.Contains(ContainerInteractionProvider.Instance,
                new List<IInteractionTargetProvider>(EnumerateProviders()));
        }

        [Test]
        public void TryGetNearest_HonoursReach_AndExecuteStartsTheSearch()
        {
            var behaviour = CreateHouseContainer(7, new Vector3(100.5f, 0f, 100.5f), "Crate");
            Assert.IsTrue(behaviour.IsRegistered, "the prop did not resolve its house");
            Assert.AreEqual("house:" + HouseRegistry.GetHouseSaveKey(_houseId) + ":7", behaviour.ContainerId);

            var unit = CreateUnit(new Vector3(100.1f, 0f, 100.1f));
            ContainerInteractionProvider.EnsureRegistered();
            var provider = ContainerInteractionProvider.Instance;

            var far = Query(unit, 0.1f);
            Assert.IsFalse(provider.TryGetNearest(in far, out _), "0.1 m reach found a container 0.57 m away");

            var near = Query(unit, 3f);
            Assert.IsTrue(provider.TryGetNearest(in near, out var candidate));
            Assert.AreSame(behaviour, candidate.Target);
            Assert.IsFalse(candidate.OutOfReach);

            Assert.IsTrue(provider.Execute(in candidate, in near));
            Assert.IsTrue(InventoryWorld.Search.IsRunning);
            Assert.AreEqual(behaviour.ContainerId, InventoryWorld.Search.ContainerId);
        }

        [Test]
        public void SearchCompletion_TakesTheStoreAndReportsTheftOnce()
        {
            HouseRegistry.SetOwner(_houseId, HouseOwner.Faction);
            InventorySeams.InstallTheftReporter(_theft);

            var behaviour = CreateHouseContainer(3, new Vector3(100.4f, 0f, 100.4f), "Wardrobe");
            Assert.AreEqual(OwnerKind.Household, behaviour.Owner.Kind);
            Assert.IsTrue(behaviour.Store.TryAdd("weapon_glock", 1));

            var unit = CreateUnit(new Vector3(100.1f, 0f, 100.1f));
            var inventory = unit.GetComponent<UnitInventory>();
            ContainerSearchResult captured = default;
            var completedId = string.Empty;
            Action<object, ContainerSearchOutcome> handler = (_, outcome) =>
            {
                captured = outcome.Result;
                completedId = outcome.ContainerId;
            };
            InventoryWorld.SearchCompleted += handler;

            try
            {
                Assert.IsTrue(InventoryWorld.TryBeginSearch(unit, behaviour.ContainerId));
                InventoryWorld.Tick(10f);
            }
            finally
            {
                InventoryWorld.SearchCompleted -= handler;
            }

            Assert.IsTrue(captured.Completed);
            Assert.AreEqual(behaviour.ContainerId, completedId);
            Assert.AreEqual(0, behaviour.Store.Contents.Count, "the search did not drain the container");
            Assert.AreEqual(1, inventory.Bag.Contents.Count, "the taken stack did not reach the bag");
            Assert.AreNotEqual(0L, inventory.Bag.Contents[0].StolenFromOwnerKey);
            Assert.AreEqual(1, _theft.Count, "theft must be reported exactly once");
        }

        [Test]
        public void LegacyContainer_RegistersAndResolvesFromTheSameRegistry()
        {
            var loot = CreateLegacyContainer("LootCrate", new Vector3(100.3f, 0f, 100.3f));
            loot.RestoreLootState(new[] { new ItemStack(InventoryRuntime.GetDefinition("weapon_glock"), 1) });

            Assert.IsTrue(InventoryRuntime.Registry.TryGet(loot.ContainerId, out var record));
            Assert.AreEqual(ContainerKind.Crate, record.Kind);
            Assert.AreSame(loot, FindActiveLegacy(loot.ContainerId));
        }

        [Test]
        public void LegacyPath_WithNoProvider_LootsOnce()
        {
            ContainerInteractionProvider.Unregister();
            var loot = CreateLegacyContainer("LootCrate", new Vector3(100.3f, 0f, 100.3f));
            loot.RestoreLootState(new[] { new ItemStack(InventoryRuntime.GetDefinition("weapon_glock"), 1) });
            var unit = CreateUnit(new Vector3(100.1f, 0f, 100.1f));
            var inventory = unit.GetComponent<UnitInventory>();

            Assert.IsTrue(loot.TransferAllTo(inventory), "first legacy transfer must succeed");
            Assert.IsFalse(loot.TransferAllTo(inventory), "second legacy transfer must find nothing");
            Assert.AreEqual(1, inventory.Bag.Contents.Count);
            Assert.AreEqual(0, loot.GeneratedLoot.Count);
        }

        [Test]
        public void SearchThenLegacy_CannotLootTwice()
        {
            ContainerInteractionProvider.EnsureRegistered();
            var loot = CreateLegacyContainer("LootCrate", new Vector3(100.3f, 0f, 100.3f));
            loot.RestoreLootState(new[] { new ItemStack(InventoryRuntime.GetDefinition("weapon_glock"), 1) });
            var unit = CreateUnit(new Vector3(100.1f, 0f, 100.1f));
            var inventory = unit.GetComponent<UnitInventory>();

            Assert.IsTrue(InventoryWorld.TryBeginSearch(unit, loot.ContainerId));
            InventoryWorld.Tick(10f);
            Assert.AreEqual(1, inventory.Bag.Contents.Count, "the search did not take the legacy item");

            Assert.IsFalse(loot.TransferAllTo(inventory), "the legacy path looted an already-drained store");
            Assert.AreEqual(1, inventory.Bag.Contents.Count);
            Assert.AreEqual(0, loot.GeneratedLoot.Count);
        }

        [Test]
        public void LegacyThenSearch_CannotLootTwice()
        {
            ContainerInteractionProvider.EnsureRegistered();
            var loot = CreateLegacyContainer("LootCrate", new Vector3(100.3f, 0f, 100.3f));
            loot.RestoreLootState(new[] { new ItemStack(InventoryRuntime.GetDefinition("weapon_glock"), 1) });
            var unit = CreateUnit(new Vector3(100.1f, 0f, 100.1f));
            var inventory = unit.GetComponent<UnitInventory>();

            Assert.IsTrue(loot.TransferAllTo(inventory), "the legacy transfer must drain the store");
            Assert.IsTrue(InventoryWorld.TryBeginSearch(unit, loot.ContainerId));
            InventoryWorld.Tick(10f);

            Assert.AreEqual(1, inventory.Bag.Contents.Count, "the search looted an already-drained store");
            Assert.AreEqual(0, loot.GeneratedLoot.Count);
        }

        private int RegisterHouse(Vector3 position)
        {
            var instance = new HouseInstance
            {
                Position = position,
                Rotation = Quaternion.identity,
                ArchetypeKey = "container-test-house",
                FallbackFootprintXZ = new Rect(position.x - 4f, position.z - 4f, 8f, 8f),
                FallbackHeight = 6f
            };
            return HouseRegistry.Register(instance);
        }

        private ContainerBehaviour CreateHouseContainer(int propIndex, Vector3 position, string kind)
        {
            var prop = new GameObject("ContainerProp_" + propIndex);
            prop.transform.position = position;
            _objects.Add(prop);
            var tag = prop.AddComponent<HousePropTag>();
            tag.Configure(propIndex, 0, "Kitchen", HousePropRole.Storage, kind, 0f);
            var behaviour = prop.AddComponent<ContainerBehaviour>();
            TrackAndStart(behaviour);
            return behaviour;
        }

        private void TrackAndStart(Component component)
        {
            _lifecycle.Add(component);
            EditModeLifecycle.Start(component);
        }

        private LootContainer CreateLegacyContainer(string name, Vector3 position)
        {
            var go = new GameObject(name);
            go.transform.position = position;
            _objects.Add(go);
            var loot = go.AddComponent<LootContainer>();
            TrackAndStart(loot);
            return loot;
        }

        private Unit CreateUnit(Vector3 position)
        {
            var go = new GameObject("ContainerTestUnit");
            go.transform.position = position;
            _objects.Add(go);
            var unit = go.AddComponent<Unit>();
            go.AddComponent<UnitInventory>();
            return unit;
        }

        private static InteractionQuery Query(Unit unit, float reach)
        {
            var position = unit.transform.position;
            return new InteractionQuery
            {
                Actor = unit,
                ActorPosition = position,
                ActorForward = Vector3.forward,
                DirectMode = true,
                Reach = reach
            };
        }

        private static LootContainer FindActiveLegacy(string containerId)
        {
            var active = LootContainer.Active;
            for (var i = 0; i < active.Count; i++)
            {
                if (active[i] != null && active[i].ContainerId == containerId) return active[i];
            }

            return null;
        }

        private static IEnumerable<IInteractionTargetProvider> EnumerateProviders()
        {
            var field = typeof(InteractionTargetRegistry).GetField(
                "Providers",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
            var providers = field != null ? field.GetValue(null) as IInteractionTargetProvider[] : null;
            if (providers == null) yield break;

            for (var i = 0; i < providers.Length; i++)
            {
                if (providers[i] != null) yield return providers[i];
            }
        }

        private sealed class FakeTheftReporter : ITheftReporter
        {
            public int Count { get; private set; }
            public long LastOwnerKey { get; private set; }

            public int ReportTheft(object actor, WorldPoint p, long ownerStolenKey)
            {
                Count++;
                LastOwnerKey = ownerStolenKey;
                return 1;
            }
        }
    }
}

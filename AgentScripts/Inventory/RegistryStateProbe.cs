using System;
using System.Collections;
using System.IO;
using System.Reflection;
using System.Text;
using UnityEngine;
using Zombera.BuildingSystem;
using Zombera.Inventory;
using Zombera.Systems;

namespace Zombera.AgentProbes
{
    /// <summary>
    ///     Read-only: whether a save registry says it is initialized while its lookup is empty, the state that makes
    ///     every <c>GetItem</c> return null. Uses reflection and never calls <c>GetItem</c> or <c>Initialize</c>, which
    ///     would heal what it is measuring. Only reports registries already in memory; loads nothing.
    /// </summary>
    public static class RegistryStateProbe
    {
        private const string OutFile = "artifacts/inventory-probe/registry-state.txt";

        public static string Read()
        {
            var text = new StringBuilder("REGISTRY playing=").Append(Application.isPlaying)
                .Append(" runtimeCatalogBuilt=").Append(RuntimeCatalogBuilt());
            AppendItemRegistries(text);
            AppendBuildingRegistries(text);
            AppendProviders(text);
            return Write(text.ToString());
        }

        private static void AppendItemRegistries(StringBuilder text)
        {
            var registries = Resources.FindObjectsOfTypeAll<ItemSaveRegistry>();
            text.Append(" itemRegistries=").Append(registries.Length);
            foreach (var registry in registries)
            {
                text.Append(" [id=").Append(registry.GetInstanceID())
                    .Append(" init=").Append(Field(registry, "_isInitialized"))
                    .Append(" lookup=").Append(CountOf(registry, "_lookup"))
                    .Append(" items=").Append(registry.items.Count).Append(']');
            }
        }

        private static void AppendBuildingRegistries(StringBuilder text)
        {
            var registries = Resources.FindObjectsOfTypeAll<BuildingSaveRegistry>();
            text.Append(" buildingRegistries=").Append(registries.Length);
            foreach (var registry in registries)
            {
                text.Append(" [id=").Append(registry.GetInstanceID())
                    .Append(" init=").Append(Field(registry, "_isInitialized"))
                    .Append(" buildings=").Append(CountOf(registry, "_buildingLookup"))
                    .Append(" pieces=").Append(CountOf(registry, "_pieceLookup")).Append(']');
            }
        }

        private static void AppendProviders(StringBuilder text)
        {
            AppendProvider<PlayerSaveProvider>(text);
            AppendProvider<LootSaveProvider>(text);
            AppendProvider<PickupSaveProvider>(text);
            AppendProvider<BuildingSaveProvider>(text);
        }

        // The serialized reference, or none; a provider with none finds its registry when it first needs one.
        private static void AppendProvider<T>(StringBuilder text) where T : MonoBehaviour
        {
            var providers = UnityEngine.Object.FindObjectsByType<T>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            text.Append(' ').Append(typeof(T).Name).Append('=').Append(providers.Length);
            foreach (var provider in providers)
            {
                var registry = Field(provider, "itemSaveRegistry") as ItemSaveRegistry;
                text.Append(" ref=").Append(registry != null ? registry.GetInstanceID().ToString() : "none");
            }
        }

        private static string RuntimeCatalogBuilt()
        {
            var type = typeof(ItemSaveRegistry).Assembly.GetType("Zombera.Inventory.InventoryRuntime");
            var field = type != null ? type.GetField("_catalog", BindingFlags.NonPublic | BindingFlags.Static) : null;
            return field == null ? "unknown" : (field.GetValue(null) != null).ToString();
        }

        private static object Field(object owner, string name)
        {
            var field = owner.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Instance);
            return field != null ? field.GetValue(owner) : "missing";
        }

        private static string CountOf(object owner, string name)
        {
            return Field(owner, name) is ICollection collection ? collection.Count.ToString() : "unreadable";
        }

        private static string Write(string line)
        {
            var path = Path.Combine(Directory.GetParent(Application.dataPath).FullName, OutFile);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.AppendAllText(path, line + "\n", new UTF8Encoding(false));
            return line;
        }
    }
}

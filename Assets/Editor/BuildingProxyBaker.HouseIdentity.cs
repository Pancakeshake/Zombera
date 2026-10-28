// Proxy half of BuildingProxyBaker: a proxy must self-register as a house, so it carries the same HousePlanAsset as
// its source prefab. The visual-only strip destroys every non-visual component (including HouseIdentity), which is
// why this runs AFTER StripToVisualHierarchy and re-adds the component rather than copying it along.

#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;
using Zombera.World.City.Interiors;

namespace Zombera.Editor
{
    internal static partial class BuildingProxyBaker
    {
        /// <summary>Copies the source root's plan reference onto the proxy root; no-op when the source has none.</summary>
        private static void CarryHouseIdentity(GameObject sourceRoot, GameObject proxyRoot)
        {
            if (sourceRoot == null || proxyRoot == null) return;

            var source = sourceRoot.GetComponent<HouseIdentity>();
            if (source == null) return;

            var proxy = proxyRoot.GetComponent<HouseIdentity>();
            if (proxy == null) proxy = proxyRoot.AddComponent<HouseIdentity>();

            var serialized = new SerializedObject(proxy);
            serialized.FindProperty("_plan").objectReferenceValue = source.Plan;
            serialized.ApplyModifiedPropertiesWithoutUndo();
        }
    }
}
#endif

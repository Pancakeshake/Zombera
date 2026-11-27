// StageSerializedProperties.cs
// Shared SerializedProperty walking for profile subtrees and MonoBehaviour asset fields.
using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEditor;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder.StageLedger
{
    internal static class StageSerializedProperties
    {
        public static bool IsChild(string path, string root) =>
            path.Length > root.Length &&
            path[root.Length] == '.' &&
            path.StartsWith(root, StringComparison.Ordinal);

        public static void AddAsset(UnityEngine.Object value, ISet<string> assets)
        {
            if (value == null || assets == null || !AssetDatabase.Contains(value))
                return;
            var path = AssetDatabase.GetAssetPath(value);
            if (!string.IsNullOrEmpty(path))
                assets.Add(path);
        }

        public static void AppendFloat(ref StableHash64 hasher, float value) =>
            hasher.Append(value.ToString("R", CultureInfo.InvariantCulture));

        public static void AppendReference(
            ref StableHash64 hasher,
            UnityEngine.Object value,
            ISet<string> assets)
        {
            if (value == null)
            {
                hasher.Append(0);
                return;
            }

            if (AssetDatabase.TryGetGUIDAndLocalFileIdentifier(value, out var guid, out var localId))
            {
                hasher.Append(guid);
                hasher.Append(localId.ToString(CultureInfo.InvariantCulture));
            }
            else
            {
                // Scene references have no GUID; only asset references can feed a stage asset hash.
                hasher.Append(0);
            }

            AddAsset(value, assets);
        }

        public static void CollectReferences(SerializedProperty property, ISet<string> assets)
        {
            if (property.propertyType == SerializedPropertyType.ObjectReference)
            {
                AddAsset(property.objectReferenceValue, assets);
                return;
            }

            if (!property.hasChildren)
                return;

            var iterator = property.Copy();
            var enterChildren = true;
            while (iterator.Next(enterChildren))
            {
                if (!IsChild(iterator.propertyPath, property.propertyPath))
                    break;
                if (iterator.propertyType == SerializedPropertyType.ObjectReference)
                    AddAsset(iterator.objectReferenceValue, assets);
                enterChildren = true;
            }
        }
    }
}

// StageProfileInputs.cs
// Hashes the serialized subtrees of the WorldGenerationProfile fields a stage closure reads.
using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.World.CityPipeline.WorldBuilder.StageLedger
{
    internal static class StageProfileInputs
    {
        public static void Compute(
            SerializedObject profile,
            StageAssemblyIndex index,
            IReadOnlyList<string> fields,
            StageInputResult result,
            ISet<string> assets)
        {
            if (profile == null)
                return;

            var names = FieldNames(index, fields);
            if (names.Count == 0)
                return;

            var total = new StableHash64();
            for (var i = 0; i < names.Count; i++)
            {
                var name = names[i];
                var property = profile.FindProperty(name);
                if (property == null)
                    continue;

                var value = new StableHash64();
                AppendProperty(ref value, property, assets);
                var valueHash = value.Finalize();

                var fieldHash = new StableHash64();
                fieldHash.Append(name);
                fieldHash.Append(valueHash);
                total.Append(name);
                total.Append(valueHash);
                result.ProfileFields.Add(name);
                result.ProfileFieldHashes[name] = fieldHash.Finalize();
            }

            result.ProfileHash = total.Finalize();
        }

        private static List<string> FieldNames(StageAssemblyIndex index, IReadOnlyList<string> fields)
        {
            var names = new SortedSet<string>(StringComparer.Ordinal);
            for (var i = 0; i < fields.Count; i++)
            {
                var field = index.ResolveField(fields[i]);
                if (!StageFieldClassifier.IsProfileField(field))
                    continue;
                var name = StageFieldClassifier.SerializedName(field);
                if (!string.IsNullOrEmpty(name))
                    names.Add(name);
            }

            return new List<string>(names);
        }

        internal static void AppendProperty(
            ref StableHash64 hasher,
            SerializedProperty property,
            ISet<string> assets)
        {
            AppendValue(ref hasher, property, assets);
            if (!property.hasChildren)
                return;

            var iterator = property.Copy();
            var enterChildren = true;
            while (iterator.Next(enterChildren))
            {
                if (!StageSerializedProperties.IsChild(iterator.propertyPath, property.propertyPath))
                    break;
                AppendValue(ref hasher, iterator, assets);
                enterChildren = true;
            }
        }

        private static void AppendValue(
            ref StableHash64 hasher,
            SerializedProperty property,
            ISet<string> assets)
        {
            hasher.Append(property.propertyPath);
            hasher.Append((int)property.propertyType);
            switch (property.propertyType)
            {
                case SerializedPropertyType.Integer:
                    hasher.Append(property.longValue.ToString(System.Globalization.CultureInfo.InvariantCulture));
                    break;
                case SerializedPropertyType.ArraySize:
                case SerializedPropertyType.LayerMask:
                    hasher.Append(property.intValue);
                    break;
                case SerializedPropertyType.Enum:
                    hasher.Append(property.enumValueIndex);
                    break;
                case SerializedPropertyType.Boolean:
                    hasher.Append(property.boolValue ? 1 : 0);
                    break;
                case SerializedPropertyType.Float:
                    StageSerializedProperties.AppendFloat(ref hasher, property.floatValue);
                    break;
                case SerializedPropertyType.String:
                    hasher.Append(property.stringValue);
                    break;
                case SerializedPropertyType.Color:
                    AppendColor(ref hasher, property.colorValue);
                    break;
                case SerializedPropertyType.Vector2:
                    AppendVector2(ref hasher, property.vector2Value);
                    break;
                case SerializedPropertyType.Vector3:
                    AppendVector3(ref hasher, property.vector3Value);
                    break;
                case SerializedPropertyType.Vector4:
                    AppendVector4(ref hasher, property.vector4Value);
                    break;
                case SerializedPropertyType.Quaternion:
                    AppendQuaternion(ref hasher, property.quaternionValue);
                    break;
                case SerializedPropertyType.Rect:
                    AppendRect(ref hasher, property.rectValue);
                    break;
                case SerializedPropertyType.Bounds:
                    AppendBounds(ref hasher, property.boundsValue);
                    break;
                case SerializedPropertyType.Vector2Int:
                    hasher.Append(property.vector2IntValue.x);
                    hasher.Append(property.vector2IntValue.y);
                    break;
                case SerializedPropertyType.Vector3Int:
                    hasher.Append(property.vector3IntValue.x);
                    hasher.Append(property.vector3IntValue.y);
                    hasher.Append(property.vector3IntValue.z);
                    break;
                case SerializedPropertyType.RectInt:
                    AppendRectInt(ref hasher, property.rectIntValue);
                    break;
                case SerializedPropertyType.BoundsInt:
                    AppendBoundsInt(ref hasher, property.boundsIntValue);
                    break;
                case SerializedPropertyType.ObjectReference:
                    StageSerializedProperties.AppendReference(
                        ref hasher, property.objectReferenceValue, assets);
                    break;
            }
        }

        private static void AppendColor(ref StableHash64 hasher, Color value)
        {
            StageSerializedProperties.AppendFloat(ref hasher, value.r);
            StageSerializedProperties.AppendFloat(ref hasher, value.g);
            StageSerializedProperties.AppendFloat(ref hasher, value.b);
            StageSerializedProperties.AppendFloat(ref hasher, value.a);
        }

        private static void AppendVector2(ref StableHash64 hasher, Vector2 value)
        {
            StageSerializedProperties.AppendFloat(ref hasher, value.x);
            StageSerializedProperties.AppendFloat(ref hasher, value.y);
        }

        private static void AppendVector3(ref StableHash64 hasher, Vector3 value)
        {
            StageSerializedProperties.AppendFloat(ref hasher, value.x);
            StageSerializedProperties.AppendFloat(ref hasher, value.y);
            StageSerializedProperties.AppendFloat(ref hasher, value.z);
        }

        private static void AppendVector4(ref StableHash64 hasher, Vector4 value)
        {
            StageSerializedProperties.AppendFloat(ref hasher, value.x);
            StageSerializedProperties.AppendFloat(ref hasher, value.y);
            StageSerializedProperties.AppendFloat(ref hasher, value.z);
            StageSerializedProperties.AppendFloat(ref hasher, value.w);
        }

        private static void AppendQuaternion(ref StableHash64 hasher, Quaternion value)
        {
            StageSerializedProperties.AppendFloat(ref hasher, value.x);
            StageSerializedProperties.AppendFloat(ref hasher, value.y);
            StageSerializedProperties.AppendFloat(ref hasher, value.z);
            StageSerializedProperties.AppendFloat(ref hasher, value.w);
        }

        private static void AppendRect(ref StableHash64 hasher, Rect value)
        {
            StageSerializedProperties.AppendFloat(ref hasher, value.x);
            StageSerializedProperties.AppendFloat(ref hasher, value.y);
            StageSerializedProperties.AppendFloat(ref hasher, value.width);
            StageSerializedProperties.AppendFloat(ref hasher, value.height);
        }

        private static void AppendBounds(ref StableHash64 hasher, Bounds value)
        {
            AppendVector3(ref hasher, value.center);
            AppendVector3(ref hasher, value.size);
        }

        private static void AppendRectInt(ref StableHash64 hasher, RectInt value)
        {
            hasher.Append(value.x);
            hasher.Append(value.y);
            hasher.Append(value.width);
            hasher.Append(value.height);
        }

        private static void AppendBoundsInt(ref StableHash64 hasher, BoundsInt value)
        {
            var position = value.position;
            var size = value.size;
            hasher.Append(position.x);
            hasher.Append(position.y);
            hasher.Append(position.z);
            hasher.Append(size.x);
            hasher.Append(size.y);
            hasher.Append(size.z);
        }
    }
}

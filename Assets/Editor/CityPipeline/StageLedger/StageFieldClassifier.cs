// StageFieldClassifier.cs
// Classifies closure field reads as profile inputs or scene-object asset inputs; shared with the probe.
using System;
using System.Collections.Generic;
using Mono.Cecil;

namespace Zombera.World.CityPipeline.WorldBuilder.StageLedger
{
    internal static class StageFieldClassifier
    {
        public const string ProfileTypeName =
            "Zombera.World.CityPipeline.WorldBuilder.WorldGenerationProfile";

        private const string MonoBehaviourTypeName = "UnityEngine.MonoBehaviour";
        private const string BackingFieldSuffix = ">k__BackingField";

        private static readonly HashSet<string> UnityObjectTypes = new HashSet<string>(StringComparer.Ordinal)
        {
            "UnityEngine.Object",
            "UnityEngine.GameObject",
            "UnityEngine.Component",
            "UnityEngine.Behaviour",
            "UnityEngine.MonoBehaviour",
            "UnityEngine.ScriptableObject",
            "UnityEngine.Transform",
            "UnityEngine.RectTransform",
            "UnityEngine.Terrain",
            "UnityEngine.Material",
            "UnityEngine.Mesh",
            "UnityEngine.Texture",
            "UnityEngine.Texture2D",
            "UnityEngine.Sprite",
            "UnityEngine.AudioClip",
            "UnityEngine.Shader",
            "UnityEngine.AnimationClip",
            "UnityEngine.RuntimeAnimatorController",
            "UnityEngine.Font",
            "UnityEngine.TextAsset",
            "UnityEngine.ComputeShader",
            "UnityEngine.RenderTexture",
            "UnityEngine.Cubemap",
            "UnityEngine.Flare",
            "UnityEngine.GUISkin",
            "UnityEngine.PhysicMaterial",
            "UnityEngine.PhysicsMaterial2D"
        };

        public static bool IsProfileField(FieldDefinition field) =>
            field != null && !field.IsStatic && field.DeclaringType?.FullName == ProfileTypeName;

        public static bool IsSceneObjectField(StageAssemblyIndex index, FieldDefinition field)
        {
            if (field == null || field.IsStatic)
                return false;
            if (!IsSubclassOf(index, field.DeclaringType, MonoBehaviourTypeName))
                return false;
            return IsObjectCollection(index, field.FieldType);
        }

        public static bool IsSceneField(StageAssemblyIndex index, FieldDefinition field) =>
            field != null && !field.IsStatic && IsSubclassOf(index, field.DeclaringType, MonoBehaviourTypeName);

        public static bool CallsWholeProfile(IEnumerable<string> methodNames)
        {
            foreach (var name in methodNames)
            {
                if (name.IndexOf("WorldProfileFingerprints::Compute(", StringComparison.Ordinal) >= 0)
                    return true;
            }

            return false;
        }

        public static string SerializedName(FieldDefinition field)
        {
            var name = field?.Name;
            if (name != null && name.Length > BackingFieldSuffix.Length + 1 &&
                name[0] == '<' && name.EndsWith(BackingFieldSuffix, StringComparison.Ordinal))
                return name.Substring(1, name.Length - BackingFieldSuffix.Length - 1);
            return name;
        }

        private static bool IsSubclassOf(StageAssemblyIndex index, TypeReference type, string baseName)
        {
            var current = type;
            while (current != null)
            {
                if (current.FullName == baseName)
                    return true;
                current = index.ResolveType(current)?.BaseType;
            }

            return false;
        }

        private static bool IsObjectCollection(StageAssemblyIndex index, TypeReference type)
        {
            if (type is ArrayType array)
                return IsUnityObject(index, array.ElementType);
            if (type is GenericInstanceType generic &&
                generic.FullName.StartsWith("System.Collections.Generic.List`1<", StringComparison.Ordinal) &&
                generic.GenericArguments.Count == 1)
                return IsUnityObject(index, generic.GenericArguments[0]);
            return IsUnityObject(index, type);
        }

        private static bool IsUnityObject(StageAssemblyIndex index, TypeReference type)
        {
            var current = type?.GetElementType();
            while (current != null)
            {
                if (UnityObjectTypes.Contains(current.FullName))
                    return true;
                current = index.ResolveType(current)?.BaseType;
            }

            return false;
        }
    }
}

using System;
using UnityEngine;
using Zombera.BuildingGenLab;

namespace UnityEditor
{
    public static class AssetDatabase
    {
        public static string[] FindAssets(string filter, string[] folders = null)
        {
            return AssetLibrary.Active != null
                ? AssetLibrary.Active.FindAssetGuids(filter, folders)
                : Array.Empty<string>();
        }

        public static string GUIDToAssetPath(string guid)
        {
            return AssetLibrary.Active != null ? AssetLibrary.Active.GuidToAssetPath(guid) : string.Empty;
        }

        public static T LoadAssetAtPath<T>(string assetPath) where T : UnityEngine.Object
        {
            return AssetLibrary.Active != null ? AssetLibrary.Active.LoadAtPath<T>(assetPath) : null;
        }

        public static UnityEngine.Object LoadMainAssetAtPath(string assetPath) => null;

        public static void SaveAssets() => throw new NotSupportedException(nameof(SaveAssets));
        public static void Refresh() => throw new NotSupportedException(nameof(Refresh));
        public static bool IsValidFolder(string path) => throw new NotSupportedException(nameof(IsValidFolder));
        public static string CreateFolder(string parentFolder, string newFolderName) =>
            throw new NotSupportedException(nameof(CreateFolder));
        public static string GetAssetPath(UnityEngine.Object asset) => throw new NotSupportedException(nameof(GetAssetPath));
        public static string AssetPathToGUID(string path) => throw new NotSupportedException(nameof(AssetPathToGUID));
        public static void CreateAsset(UnityEngine.Object asset, string path) =>
            throw new NotSupportedException(nameof(CreateAsset));
        public static void DeleteAsset(string path) => throw new NotSupportedException(nameof(DeleteAsset));
        public static void AddObjectToAsset(UnityEngine.Object objectToAdd, string path) =>
            throw new NotSupportedException(nameof(AddObjectToAsset));
        public static void StartAssetEditing() => throw new NotSupportedException(nameof(StartAssetEditing));
        public static void StopAssetEditing() => throw new NotSupportedException(nameof(StopAssetEditing));
        public static void SaveAssetIfDirty(UnityEngine.Object obj) => throw new NotSupportedException(nameof(SaveAssetIfDirty));
    }

    public static class EditorUtility
    {
        public static void SetDirty(UnityEngine.Object target) => throw new NotSupportedException(nameof(SetDirty));
        public static bool DisplayDialog(string title, string message, string ok) =>
            throw new NotSupportedException(nameof(DisplayDialog));
    }

    public static class PrefabUtility
    {
        public static UnityEngine.Object InstantiatePrefab(UnityEngine.Object assetComponentOrGameObject) =>
            throw new NotSupportedException(nameof(InstantiatePrefab));

        public static UnityEngine.Object InstantiatePrefab(UnityEngine.Object assetComponentOrGameObject, Transform parent) =>
            throw new NotSupportedException(nameof(InstantiatePrefab));
    }

    [AttributeUsage(AttributeTargets.Method)]
    public sealed class MenuItemAttribute : Attribute
    {
        public MenuItemAttribute(string itemName)
        {
        }

        public MenuItemAttribute(string itemName, bool isValidateFunction)
        {
        }

        public MenuItemAttribute(string itemName, bool isValidateFunction, int priority)
        {
        }

        public int priority;
    }

    public class EditorWindow : UnityEngine.Object
    {
    }
}

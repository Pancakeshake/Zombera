using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using UnityEngine;
using Zombera.Editor;

namespace Zombera.BuildingGenLab
{
    /// <summary>Per-run fresh object graph loaded from the production ScriptableObjects.</summary>
    public sealed class BuildingRunData
    {
        public BuildingArchetypeLibrary Library;
        public RoomSettings RoomSettings;
    }

    /// <summary>
    /// Read-only view of the project's .asset files. Parsing is cached; objects are materialised
    /// afresh for every call so no run can observe another run's mutations.
    /// </summary>
    public sealed class AssetLibrary
    {
        public static AssetLibrary Active { get; private set; }

        private readonly Dictionary<string, YamlNode> _documents = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, string> _guidToPath = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, string> _pathToGuid = new(StringComparer.OrdinalIgnoreCase);

        public AssetLibrary(string assetsDirectory)
        {
            AssetsDirectory = Path.GetFullPath(assetsDirectory ?? throw new ArgumentNullException(nameof(assetsDirectory)));
            ProjectRoot = Directory.GetParent(AssetsDirectory)?.FullName ?? AssetsDirectory;
            BuildingRoot = Path.Combine(AssetsDirectory, "02_Shared", "ScriptableObjects", "Buildings");
            IndexMetaFiles();
            Active = this;
        }

        public string AssetsDirectory { get; }
        public string ProjectRoot { get; }
        public string BuildingRoot { get; }

        public string ArchetypeLibraryPath =>
            Path.Combine(BuildingRoot, "Building_Types", "BuildingArchetypeLibrary.asset");

        public string RoomSettingsPath => Path.Combine(BuildingRoot, "Rooms", "RoomSettings.asset");

        public BuildingArchetypeLibrary LoadLibrary() =>
            Materialize<BuildingArchetypeLibrary>(ArchetypeLibraryPath, NewCache());

        /// <summary>Loads the library and room settings in one cache, so shared references are shared objects.</summary>
        public BuildingRunData LoadRunData()
        {
            var cache = NewCache();
            var library = Materialize<BuildingArchetypeLibrary>(ArchetypeLibraryPath, cache);
            var rooms = Materialize<RoomSettings>(RoomSettingsPath, cache);
            return new BuildingRunData { Library = library, RoomSettings = rooms };
        }

        public T LoadAtPath<T>(string assetPath) where T : UnityEngine.Object
        {
            if (!IsLabLoadedType(typeof(T)))
                return null;

            var absolute = ToAbsolutePath(assetPath);
            if (!File.Exists(absolute))
                return null;

            return (T)Materialize(typeof(T), absolute, NewCache());
        }

        public string[] FindAssetGuids(string filter, string[] folders)
        {
            if (string.IsNullOrWhiteSpace(filter) || !filter.StartsWith("t:", StringComparison.Ordinal))
                return Array.Empty<string>();

            var typeName = filter.Substring(2).Trim();
            if (typeName.Length == 0)
                return Array.Empty<string>();

            var roots = ResolveFolders(folders);
            var paths = new List<string>();
            foreach (var root in roots)
            {
                if (!Directory.Exists(root))
                    continue;
                foreach (var file in Directory.EnumerateFiles(root, "*.asset", SearchOption.AllDirectories))
                {
                    var doc = ReadDocument(file);
                    if (doc != null && ClassIdentifierOf(doc) == typeName)
                        paths.Add(file);
                }
            }

            paths.Sort(StringComparer.OrdinalIgnoreCase);
            var guids = new List<string>(paths.Count);
            foreach (var path in paths)
            {
                var relative = ToProjectRelative(path);
                if (_pathToGuid.TryGetValue(relative, out var guid))
                    guids.Add(guid);
            }

            return guids.ToArray();
        }

        public string GuidToAssetPath(string guid)
        {
            return guid != null && _guidToPath.TryGetValue(guid, out var path) ? path : string.Empty;
        }

        public string ToAbsolutePath(string assetPath)
        {
            if (string.IsNullOrWhiteSpace(assetPath))
                return string.Empty;
            if (Path.IsPathRooted(assetPath))
                return Path.GetFullPath(assetPath);

            var normalized = assetPath.Replace('/', Path.DirectorySeparatorChar);
            if (normalized.StartsWith("Assets" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
                || normalized.Equals("Assets", StringComparison.OrdinalIgnoreCase))
                return Path.GetFullPath(Path.Combine(ProjectRoot, normalized));

            return Path.GetFullPath(Path.Combine(AssetsDirectory, normalized));
        }

        public string ToProjectRelative(string absolutePath)
        {
            var full = Path.GetFullPath(absolutePath);
            var root = ProjectRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                       + Path.DirectorySeparatorChar;
            if (full.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                return full.Substring(root.Length).Replace('\\', '/');
            return full.Replace('\\', '/');
        }

        private Dictionary<string, object> NewCache() => new(StringComparer.OrdinalIgnoreCase);

        private void IndexMetaFiles()
        {
            if (!Directory.Exists(BuildingRoot))
                return;

            foreach (var meta in Directory.EnumerateFiles(BuildingRoot, "*.asset.meta", SearchOption.AllDirectories))
            {
                var guid = ReadGuid(meta);
                if (string.IsNullOrWhiteSpace(guid))
                    continue;

                var asset = meta.Substring(0, meta.Length - ".meta".Length);
                var relative = ToProjectRelative(asset);
                _guidToPath[guid] = relative;
                _pathToGuid[relative] = guid;
            }
        }

        private static string ReadGuid(string metaPath)
        {
            foreach (var line in File.ReadLines(metaPath))
            {
                var trimmed = line.Trim();
                if (!trimmed.StartsWith("guid:", StringComparison.Ordinal))
                    continue;
                return trimmed.Substring("guid:".Length).Trim();
            }

            return null;
        }

        private IReadOnlyList<string> ResolveFolders(string[] folders)
        {
            if (folders == null || folders.Length == 0)
                return new[] { BuildingRoot };

            var result = new List<string>(folders.Length);
            foreach (var folder in folders)
                result.Add(ToAbsolutePath(folder));
            return result;
        }

        private YamlNode ReadDocument(string path)
        {
            var full = Path.GetFullPath(path);
            if (_documents.TryGetValue(full, out var cached))
                return cached;

            if (!File.Exists(full))
                return null;

            var doc = AssetYaml.Parse(File.ReadAllText(full));
            _documents[full] = doc;
            return doc;
        }

        private static string ClassIdentifierOf(YamlNode doc)
        {
            if (doc == null || !doc.Map.TryGetValue("m_EditorClassIdentifier", out var node))
                return string.Empty;
            var value = node.Scalar ?? string.Empty;
            var split = value.LastIndexOf('.');
            return split >= 0 ? value.Substring(split + 1) : value;
        }

        private object Materialize(Type type, string path, Dictionary<string, object> cache)
        {
            if (type == null || !IsLabLoadedType(type))
                return null;

            var full = Path.GetFullPath(path);
            if (cache.TryGetValue(full, out var existing))
                return existing;

            var doc = ReadDocument(full);
            if (doc == null)
                return null;

            var instance = Activator.CreateInstance(type, nonPublic: true);
            if (instance == null)
                throw new InvalidOperationException("Could not create " + type.FullName + " for " + full);

            cache[full] = instance;
            Populate(instance, doc, cache);
            return instance;
        }

        private T Materialize<T>(string path, Dictionary<string, object> cache) where T : UnityEngine.Object =>
            (T)Materialize(typeof(T), path, cache);

        private void Populate(object target, YamlNode doc, Dictionary<string, object> cache)
        {
            if (target is UnityEngine.Object unityObject
                && doc.Map.TryGetValue("m_Name", out var nameNode)
                && !nameNode.IsMap && !nameNode.IsSequence)
                unityObject.name = nameNode.Scalar ?? string.Empty;

            var fields = target.GetType().GetFields(BindingFlags.Public | BindingFlags.Instance | BindingFlags.FlattenHierarchy);
            foreach (var field in fields)
            {
                if (field.IsDefined(typeof(NonSerializedAttribute), false) || field.Name == "name")
                    continue;
                if (!doc.Map.TryGetValue(field.Name, out var child))
                    continue;

                var value = ConvertNode(child, field.FieldType, cache);
                if (field.FieldType.IsValueType || value != null)
                    field.SetValue(target, value);
            }
        }

        private object ConvertNode(YamlNode node, Type targetType, Dictionary<string, object> cache)
        {
            if (node == null)
                return DefaultOf(targetType);

            if (targetType == typeof(string))
                return node.Scalar ?? string.Empty;

            if (targetType == typeof(bool))
                return AssetYaml.AsBool(node);

            if (targetType == typeof(int))
                return AssetYaml.AsInt(node);

            if (targetType == typeof(float))
                return AssetYaml.AsFloat(node);

            if (targetType.IsEnum)
                return Enum.ToObject(targetType, AssetYaml.AsInt(node));

            if (targetType == typeof(Vector3))
                return ConvertVector3(node);

            if (node.IsSequence)
                return ConvertSequence(node, targetType, cache);

            if (node.IsMap)
            {
                if (typeof(UnityEngine.Object).IsAssignableFrom(targetType))
                    return ResolveReference(node, targetType, cache);

                return ConvertObject(node, targetType, cache);
            }

            return ConvertScalar(node.Scalar, targetType);
        }

        private object ConvertSequence(YamlNode node, Type targetType, Dictionary<string, object> cache)
        {
            if (targetType.IsArray)
            {
                var elementType = targetType.GetElementType();
                var array = Array.CreateInstance(elementType, node.Sequence.Count);
                for (var i = 0; i < node.Sequence.Count; i++)
                    array.SetValue(ConvertNode(node.Sequence[i], elementType, cache), i);
                return array;
            }

            if (targetType.IsGenericType && targetType.GetGenericTypeDefinition() == typeof(List<>))
            {
                var elementType = targetType.GetGenericArguments()[0];
                var list = (IList)Activator.CreateInstance(targetType);
                foreach (var child in node.Sequence)
                    list.Add(ConvertNode(child, elementType, cache));
                return list;
            }

            return DefaultOf(targetType);
        }

        private object ConvertObject(YamlNode node, Type targetType, Dictionary<string, object> cache)
        {
            var instance = Activator.CreateInstance(targetType, nonPublic: true);
            Populate(instance, node, cache);
            return instance;
        }

        private object ResolveReference(YamlNode node, Type targetType, Dictionary<string, object> cache)
        {
            if (!node.Map.TryGetValue("guid", out var guidNode))
                return null;

            var guid = guidNode.Scalar;
            if (string.IsNullOrWhiteSpace(guid) || guid == "0")
                return null;

            if (!_guidToPath.TryGetValue(guid, out var relative))
                return null;

            var absolute = ToAbsolutePath(relative);
            if (!File.Exists(absolute))
                return null;

            return Materialize(targetType, absolute, cache);
        }

        private static object ConvertVector3(YamlNode node)
        {
            if (!node.IsMap)
                return default(Vector3);

            return new Vector3(
                AssetYaml.AsFloat(node.Map.TryGetValue("x", out var x) ? x : null),
                AssetYaml.AsFloat(node.Map.TryGetValue("y", out var y) ? y : null),
                AssetYaml.AsFloat(node.Map.TryGetValue("z", out var z) ? z : null));
        }

        private static object ConvertScalar(string scalar, Type targetType)
        {
            if (targetType == typeof(string))
                return scalar ?? string.Empty;
            if (targetType == typeof(int))
                return int.TryParse(scalar, NumberStyles.Integer, CultureInfo.InvariantCulture, out var i) ? i : 0;
            if (targetType == typeof(float))
                return float.TryParse(scalar, NumberStyles.Float, CultureInfo.InvariantCulture, out var f) ? f : 0f;
            if (targetType == typeof(bool))
                return scalar == "1" || string.Equals(scalar, "true", StringComparison.OrdinalIgnoreCase);
            return DefaultOf(targetType);
        }

        private static object DefaultOf(Type type) => type.IsValueType ? Activator.CreateInstance(type) : null;

        internal static bool IsLabLoadedType(Type type)
        {
            return type == typeof(BuildingArchetypeLibrary)
                   || type == typeof(ResidentialHouseTemplate)
                   || type == typeof(RoomSettings)
                   || type == typeof(RoofTypeConfig);
        }
    }
}

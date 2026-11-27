// StageInputHasher.cs
// Resolves per-stage profile and scene asset inputs from the fields the IL closure reads.
using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Zombera.World.CityPipeline.WorldBuilder.StageLedger
{
    internal sealed class StageInputResult
    {
        public ulong ProfileHash;
        public ulong AssetHash;
        public ulong ChainProfileHash;
        public List<string> ProfileFields = new List<string>();
        public Dictionary<string, ulong> ProfileFieldHashes = new Dictionary<string, ulong>(StringComparer.Ordinal);
        public Dictionary<string, ulong> Assets = new Dictionary<string, ulong>(StringComparer.Ordinal);
    }

    internal sealed class StageInputHasher
    {
        private static readonly Dictionary<string, Type> RuntimeTypes =
            new Dictionary<string, Type>(StringComparer.Ordinal);

        private const int MaxSettingInstances = 64;
        private readonly StageAssemblyIndex _index;
        private readonly WorldGenerationProfile _profile;
        private readonly SerializedObject _profileObject;
        private readonly Dictionary<Type, Object[]> _instances = new Dictionary<Type, Object[]>();
        private readonly Dictionary<Object, SerializedObject> _serialized =
            new Dictionary<Object, SerializedObject>();
        private readonly Dictionary<string, ulong> _assetHashes =
            new Dictionary<string, ulong>(StringComparer.Ordinal);

        public StageInputHasher(StageCodeHasher hasher, WorldGenerationProfile profile)
        {
            _index = hasher.Index;
            _profile = profile;
            _profileObject = profile != null ? new SerializedObject(profile) : null;
        }

        public StageInputResult Compute(StageCodeFingerprint code)
        {
            var result = new StageInputResult();
            var assets = new SortedSet<string>(StringComparer.Ordinal);
            StageProfileInputs.Compute(_profileObject, _index, code.Fields, result, assets);
            result.ChainProfileHash = result.ProfileHash;
            // The plan stamps the whole-profile hash, so the stage itself reruns on any profile edit.
            if (StageFieldClassifier.CallsWholeProfile(code.Methods.Keys))
                result.ProfileHash = WorldProfileFingerprints.Compute(_profile);

            var scene = new StableHash64();
            CollectSceneInputs(code.Fields, assets, ref scene);
            var ordered = new List<string>(assets);
            for (var i = 0; i < ordered.Count; i++)
                result.Assets[ordered[i]] = AssetInputHash(ordered[i]);
            scene.Append(HashAssets(ordered, result.Assets));
            result.AssetHash = scene.Finalize();
            return result;
        }

        // Every serialized field a stage reads on a scene component is an input: settings by value, assets by content.
        private void CollectSceneInputs(IReadOnlyList<string> fields, ISet<string> assets, ref StableHash64 scene)
        {
            for (var i = 0; i < fields.Count; i++)
            {
                var field = _index.ResolveField(fields[i]);
                if (!StageFieldClassifier.IsSceneField(_index, field))
                    continue;
                var declaring = FindRuntimeType(field.DeclaringType.FullName);
                if (declaring == null)
                    continue;

                scene.Append(fields[i]);
                AppendInstances(Instances(declaring), StageFieldClassifier.SerializedName(field), assets, ref scene);
            }
        }

        private void AppendInstances(Object[] instances, string name, ISet<string> assets, ref StableHash64 scene)
        {
            // shortcut: a type with many scene instances is generated output, not a setting; upgrade if a setting lives on one.
            if (instances.Length > MaxSettingInstances)
                return;

            var hashes = new List<ulong>(instances.Length);
            for (var j = 0; j < instances.Length; j++)
            {
                var property = Serialized(instances[j]).FindProperty(name);
                if (property == null)
                    continue;
                var value = new StableHash64();
                StageProfileInputs.AppendProperty(ref value, property, assets);
                hashes.Add(value.Finalize());
            }

            // FindObjectsByType has no stable order.
            hashes.Sort();
            for (var j = 0; j < hashes.Count; j++)
                scene.Append(hashes[j]);
        }

        private Object[] Instances(Type type)
        {
            if (_instances.TryGetValue(type, out var found))
                return found;
            found = Object.FindObjectsByType(type, FindObjectsInactive.Include);
            _instances[type] = found;
            return found;
        }

        private SerializedObject Serialized(Object instance)
        {
            if (_serialized.TryGetValue(instance, out var serialized))
                return serialized;
            serialized = new SerializedObject(instance);
            _serialized[instance] = serialized;
            return serialized;
        }

        private ulong AssetInputHash(string path)
        {
            if (_assetHashes.TryGetValue(path, out var cached))
                return cached;

            var dependencies = AssetDatabase.GetDependencies(path, true);
            Array.Sort(dependencies, StringComparer.Ordinal);
            var hasher = new StableHash64();
            for (var i = 0; i < dependencies.Length; i++)
            {
                hasher.Append(dependencies[i]);
                hasher.Append(AssetDatabase.GetAssetDependencyHash(dependencies[i]).ToString());
            }

            var hash = hasher.Finalize();
            _assetHashes[path] = hash;
            return hash;
        }

        private static ulong HashAssets(List<string> ordered, Dictionary<string, ulong> assets)
        {
            if (ordered.Count == 0)
                return 0;

            var hasher = new StableHash64();
            for (var i = 0; i < ordered.Count; i++)
            {
                hasher.Append(ordered[i]);
                hasher.Append(assets[ordered[i]]);
            }

            return hasher.Finalize();
        }

        private static Type FindRuntimeType(string fullName)
        {
            if (string.IsNullOrEmpty(fullName))
                return null;
            if (RuntimeTypes.TryGetValue(fullName, out var cached))
                return cached;

            var name = fullName.Replace('/', '+');
            var assemblies = AppDomain.CurrentDomain.GetAssemblies();
            Type found = null;
            for (var i = 0; i < assemblies.Length && found == null; i++)
                found = assemblies[i].GetType(name, false);
            RuntimeTypes[fullName] = found;
            return found;
        }
    }
}

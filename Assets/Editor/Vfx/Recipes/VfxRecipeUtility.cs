using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace Zombera.Vfx.Editor
{
    /// <summary>Outcome of a Generate run: ok plus every failed check (never a silent success).</summary>
    [Serializable]
    public sealed class VfxGenerationResult
    {
        public bool ok;
        public string error;
        public string[] failedChecks;
        public bool firePack;
        public bool explosionPack;
    }

    /// <summary>Menu entry that regenerates every in-house effect, provider and settings asset in place.</summary>
    public static partial class VfxRecipeUtility
    {
        public const string GeneratedRoot = "Assets/01_Game/00_Framework/Vfx/Generated";
        public const string TextureRoot = GeneratedRoot + "/Textures";
        public const string MaterialRoot = GeneratedRoot + "/Materials";
        public const string PrefabRoot = GeneratedRoot + "/Prefabs";
        public const string DefinitionRoot = GeneratedRoot + "/Definitions";
        public const string SettingsPath = GeneratedRoot + "/Resources/VfxSettings.asset";
        public const string ProviderPath = GeneratedRoot + "/InHouseProvider.asset";
        public const string FireProviderPath = VefectsFireCatalog.ProviderPath;
        public const string FireDefinitionRoot = VefectsFireCatalog.DefinitionRoot;

        [MenuItem("Zombera/VFX/Generate In-House")]
        private static void GenerateInHouseMenu() => GenerateInHouse();

        public static VfxGenerationResult GenerateInHouse()
        {
            if (EditorApplication.isCompiling || EditorApplication.isUpdating)
            {
                return Failure("Editor is compiling or updating; wait for status=ready and retry.");
            }

            var failures = new List<string>();
            EnsureFolders();
            var assets = InHouseAssetBuilder.Build();
            InHouseVerification.Verify(assets, failures);

            var result = new VfxGenerationResult
            {
                ok = failures.Count == 0,
                error = failures.Count == 0 ? null : failures[0],
                failedChecks = failures.ToArray(),
                firePack = assets.FireProvider != null,
                explosionPack = assets.ExplosionProvider != null
            };
            if (result.ok) Debug.Log("[Vfx] In-house recipes regenerated and verified; firePack=" + result.firePack
                                     + " explosionPack=" + result.explosionPack);
            else Debug.LogError("[Vfx] In-house generation verification failed: " + Describe(failures));
            return result;
        }

        public static void EnsureFolders()
        {
            EnsureFolder(GeneratedRoot);
            EnsureFolder(TextureRoot);
            EnsureFolder(MaterialRoot);
            EnsureFolder(PrefabRoot);
            EnsureFolder(DefinitionRoot);
            EnsureFolder(FireDefinitionRoot);
            EnsureFolder(GeneratedRoot + "/Providers");
            EnsureFolder(GeneratedRoot + "/Resources");
        }

        public static void EnsureFolder(string assetFolder)
        {
            var parts = assetFolder.Split('/');
            var current = parts[0];
            for (var i = 1; i < parts.Length; i++)
            {
                var next = current + "/" + parts[i];
                if (!AssetDatabase.IsValidFolder(next)) AssetDatabase.CreateFolder(current, parts[i]);
                current = next;
            }
        }

        public static string AbsolutePath(string assetPath)
        {
            var projectRoot = Directory.GetParent(Application.dataPath).FullName;
            return Path.Combine(projectRoot, assetPath.Replace('/', Path.DirectorySeparatorChar));
        }

        private static VfxGenerationResult Failure(string error)
        {
            return new VfxGenerationResult { ok = false, error = error, failedChecks = new[] { error } };
        }

        private static string Describe(IEnumerable<string> values) => string.Join("; ", values);
    }
}

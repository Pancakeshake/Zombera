// StageLedger.cs
// Records and diffs stable code fingerprints for every World Builder stage.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Editor;
using Zombera.World.CityPipeline.WorldBuilder;
using Zombera.World.Roads;

namespace Zombera.World.CityPipeline.WorldBuilder.StageLedger
{
    /// <summary>Measure-only stage fingerprint ledger; nothing in the pipeline calls it.</summary>
    public static partial class StageLedger
    {
        private const string ArtifactRelativeDir = "artifacts/world-pipeline";
        private const string LedgerFileName = "stage-ledger.json";
        private const string PreviousFileName = "stage-ledger.prev.json";
        private const string DiffFileName = "stage-ledger-diff.txt";
        private const int MaxDiffMethods = 5;
        private const string DefaultProfilePath =
            "Assets/02_Shared/ScriptableObjects/World/WorldGenerationProfile.asset";

        private static StageCodeHasher _hasher;
        private static Dictionary<string, Type> _stageTypes;

        /// <summary>Queues a job that replaces the stored ledger after a good build.</summary>
        public static string QueueRecord() => Queue("stage ledger record", Record);

        /// <summary>Queues a job that compares the current code with the stored ledger.</summary>
        public static string QueueDiff() => Queue("stage ledger diff", Diff);

        private static string Queue(string name, Func<EditorJobResult> work)
        {
            if (EditorJobQueue.TryBegin(name, work, out var error))
                return "QUEUED '" + name + "' -> " + EditorJobQueue.StatusPath;
            return "REFUSED: " + error;
        }

        private static EditorJobResult Record()
        {
            var ledger = Compute();
            var path = LedgerPath;
            var previous = PreviousPath;
            var directory = Path.GetDirectoryName(path);
            if (directory != null)
                Directory.CreateDirectory(directory);

            if (File.Exists(previous))
                File.Delete(previous);
            if (File.Exists(path))
                File.Move(path, previous);

            File.WriteAllText(path, WriteJson(ledger), new UTF8Encoding(false));
            return EditorJobResult.Success(
                "stages=" + ledger.Stages.Count.ToString(CultureInfo.InvariantCulture) +
                " methods=" + ledger.Methods.Count.ToString(CultureInfo.InvariantCulture) +
                " unmapped=" + UnmappedIds(ledger) +
                " ledger=" + path);
        }

        private static EditorJobResult Diff()
        {
            var path = LedgerPath;
            if (!File.Exists(path))
                return EditorJobResult.Failure(
                    "no ledger at " + path + "; run QueueRecord after a good build.");

            var current = Compute();
            var previous = ReadJson(File.ReadAllLines(path));
            var text = BuildDiff(current, previous);
            var diffPath = DiffPath;
            var directory = Path.GetDirectoryName(diffPath);
            if (directory != null)
                Directory.CreateDirectory(directory);

            File.WriteAllText(diffPath, text, new UTF8Encoding(false));
            var newline = text.IndexOf('\n');
            var header = newline >= 0 ? text.Substring(0, newline) : text;
            return EditorJobResult.Success(header + " diff=" + diffPath);
        }

        /// <summary>Synchronous, small proof that closure hashing is stable and sees a known type.</summary>
        public static string SelfCheck()
        {
            try
            {
                var traffic = FindStageType(WorldBuildStageId.GenerateTrafficLights);
                if (traffic == null)
                    return "selfcheck failed: GenerateTrafficLightsStage not found";

                var first = Hasher.Hash(traffic);
                var second = Hasher.Hash(traffic);
                if (first.Hash != second.Hash)
                    return "selfcheck failed: GenerateTrafficLightsStage hash is not deterministic";

                if (!ContainsType(first, "JunctionPropPlanner"))
                    return "selfcheck failed: GenerateTrafficLightsStage closure misses JunctionPropPlanner";

                var inputs = new StageInputHasher(Hasher, ResolveProfile()).Compute(first);
                if (inputs.ProfileFields.Count == 0 && inputs.Assets.Count == 0 && !ReadsSceneField(first))
                    return "selfcheck failed: GenerateTrafficLightsStage has no profile, asset or scene input";

                var reset = FindStageType(WorldBuildStageId.ResetGeneratedWorld);
                if (reset == null)
                    return "selfcheck failed: ResetGeneratedWorldStage not found";

                var resetHash = Hasher.Hash(reset);
                var unexpected = ContainsType(resetHash, "JunctionPropPlanner");
                return "selfcheck ok trafficHash=" + first.Hash +
                       " trafficMethods=" + first.ClosureMethods +
                       " trafficProfileFields=" + inputs.ProfileFields.Count +
                       " trafficAssets=" + inputs.Assets.Count +
                       " resetMethods=" + resetHash.ClosureMethods +
                       (unexpected ? " unexpected=ResetGeneratedWorld reaches JunctionPropPlanner" : string.Empty);
            }
            catch (Exception exception)
            {
                return "selfcheck failed: " + exception.GetType().Name + ": " + exception.Message;
            }
        }

        // Traffic settings live on scene components, so a scene-field read counts as an input even with no world loaded.
        private static bool ReadsSceneField(StageCodeFingerprint code)
        {
            for (var i = 0; i < code.Fields.Count; i++)
            {
                if (StageFieldClassifier.IsSceneField(Hasher.Index, Hasher.Index.ResolveField(code.Fields[i])))
                    return true;
            }

            return false;
        }

        private static LedgerSnapshot Compute()
        {
            var registry = WorldBuildStageRegistry.Default;
            var profile = ResolveProfile();
            var ledger = new LedgerSnapshot
            {
                Utc = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture),
                Seed = WorldPipelineFullRun.RunSeed,
                ProfileHash = WorldProfileFingerprints.Compute(profile)
            };
            var inputs = new StageInputHasher(Hasher, profile);

            for (var i = 0; i < registry.Stages.Count; i++)
            {
                var stage = ComputeStage(registry.Stages[i], ledger, inputs);
                ledger.Stages.Add(stage);
                ledger.StageById[stage.Id] = stage;
                MergeMethods(ledger.Methods, stage.Methods);
            }

            return ledger;
        }

        private static StageSnapshot ComputeStage(
            WorldBuildStageDescriptor descriptor,
            LedgerSnapshot ledger,
            StageInputHasher inputs)
        {
            var stage = new StageSnapshot
            {
                Id = descriptor.Id,
                Seed = ledger.Seed
            };
            var type = FindStageType(descriptor.Id);
            if (type == null)
            {
                stage.Unmapped = true;
                stage.Methods = new Dictionary<string, ulong>(StringComparer.Ordinal);
                SetFingerprints(stage, descriptor, ledger.StageById);
                return stage;
            }

            var code = Hasher.Hash(type);
            stage.CodeHash = code.Hash;
            stage.ClosureMethods = code.ClosureMethods;
            stage.Methods = new Dictionary<string, ulong>(code.Methods, StringComparer.Ordinal);
            var result = inputs.Compute(code);
            stage.ProfileHash = result.ProfileHash;
            stage.AssetHash = result.AssetHash;
            stage.ProfileFields = result.ProfileFields;
            stage.ProfileFieldHashes = result.ProfileFieldHashes;
            stage.Assets = result.Assets;
            stage.ChainProfileHash = result.ChainProfileHash;
            SetFingerprints(stage, descriptor, ledger.StageById);
            return stage;
        }

        private static void SetFingerprints(
            StageSnapshot stage,
            WorldBuildStageDescriptor descriptor,
            Dictionary<WorldBuildStageId, StageSnapshot> computed)
        {
            stage.Fingerprint = Fingerprint(stage, descriptor, computed, stage.ProfileHash);
            // Dependents chain on the stage's real field reads, so the plan's whole-profile stamp does not dirty them.
            stage.ChainFingerprint = Fingerprint(stage, descriptor, computed, stage.ChainProfileHash);
        }

        private static ulong Fingerprint(
            StageSnapshot stage,
            WorldBuildStageDescriptor descriptor,
            Dictionary<WorldBuildStageId, StageSnapshot> computed,
            ulong profileHash)
        {
            var hasher = new StableHash64();
            hasher.Append(stage.CodeHash);
            hasher.Append(profileHash);
            hasher.Append(stage.AssetHash);
            hasher.Append(stage.Seed);
            var prerequisites = descriptor.HardPrerequisites;
            for (var i = 0; i < prerequisites.Count; i++)
            {
                var id = prerequisites[i];
                hasher.Append(computed.TryGetValue(id, out var prerequisite)
                    ? prerequisite.ChainFingerprint
                    : 0UL);
            }

            return hasher.Finalize();
        }

        private static void MergeMethods(Dictionary<string, ulong> union, Dictionary<string, ulong> methods)
        {
            foreach (var pair in methods)
                union[pair.Key] = pair.Value;
        }

        // Mirrors CityPipelineRunnerWindow.BuildEditorContext (worldProfile is null for the full-run
        // window, so it reads service.Profile) without provisioning or dirtying the scene.
        private static WorldGenerationProfile ResolveProfile()
        {
            var builder = UnityEngine.Object.FindFirstObjectByType<CityPrefabRoadNetworkBuilder>(
                FindObjectsInactive.Include);
            var service = builder != null
                ? builder.GetComponentInChildren<WorldBuilderService>(true)
                : null;
            if (service == null)
                service = UnityEngine.Object.FindFirstObjectByType<WorldBuilderService>(
                    FindObjectsInactive.Include);
            if (service != null)
                return service.Profile;

            var profile = AssetDatabase.LoadAssetAtPath<WorldGenerationProfile>(DefaultProfilePath);
            if (profile != null)
                return profile;
            var guids = AssetDatabase.FindAssets("t:WorldGenerationProfile");
            return guids.Length > 0
                ? AssetDatabase.LoadAssetAtPath<WorldGenerationProfile>(
                    AssetDatabase.GUIDToAssetPath(guids[0]))
                : null;
        }

        private static Type FindStageType(WorldBuildStageId id)
        {
            var types = StageTypes;
            // The only stage class that breaks the <Id>Stage convention.
            var name = id == WorldBuildStageId.PlanLandmarks ? "LandmarkPlanningStage" : id + "Stage";
            return types.TryGetValue(name, out var type) ? type : null;
        }

        private static Dictionary<string, Type> StageTypes
        {
            get
            {
                if (_stageTypes != null)
                    return _stageTypes;

                _stageTypes = new Dictionary<string, Type>(StringComparer.Ordinal);
                var derived = TypeCache.GetTypesDerivedFrom<IWorldBuildStage>();
                for (var i = 0; i < derived.Count; i++)
                {
                    var type = derived[i];
                    if (!type.IsAbstract && !_stageTypes.ContainsKey(type.Name))
                        _stageTypes.Add(type.Name, type);
                }

                return _stageTypes;
            }
        }

        private static StageCodeHasher Hasher =>
            _hasher ??= new StageCodeHasher(Path.Combine(ProjectRoot, "Library", "ScriptAssemblies"));

        private static string LedgerPath => Path.Combine(ProjectRoot, ArtifactRelativeDir, LedgerFileName);

        private static string PreviousPath =>
            Path.Combine(ProjectRoot, ArtifactRelativeDir, PreviousFileName);

        private static string DiffPath => Path.Combine(ProjectRoot, ArtifactRelativeDir, DiffFileName);

        private static string ProjectRoot
        {
            get
            {
                var parent = Directory.GetParent(Application.dataPath);
                return parent != null ? parent.FullName : Application.dataPath;
            }
        }

        private static bool ContainsType(StageCodeFingerprint fingerprint, string typeName)
        {
            foreach (var method in fingerprint.Methods.Keys)
            {
                if (method.IndexOf(typeName + "::", StringComparison.Ordinal) >= 0)
                    return true;
            }

            return false;
        }

        private static string UnmappedIds(LedgerSnapshot ledger)
        {
            var builder = new StringBuilder();
            for (var i = 0; i < ledger.Stages.Count; i++)
            {
                if (!ledger.Stages[i].Unmapped)
                    continue;
                if (builder.Length > 0)
                    builder.Append(',');
                builder.Append(ledger.Stages[i].Id);
            }

            return builder.Length > 0 ? builder.ToString() : "none";
        }
    }
}

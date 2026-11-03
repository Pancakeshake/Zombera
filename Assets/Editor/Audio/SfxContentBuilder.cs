using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using UnityEngine.Audio;
using Zombera.Audio;

namespace Zombera.Editor.Audio
{
    /// <summary>
    ///     Copies the pack-relative clips named in sfx-manifest.json into Assets/02_Shared/Audio and imports
    ///     them with v1 settings; a row naming a full Assets/ path is used in place (LoadAssetAtPath, never
    ///     copied, never re-imported). Authors the cues, library and mixer; never writes the source pack.
    /// </summary>
    public static class SfxContentBuilder
    {
        private const string ManifestPath = "Assets/Editor/Audio/sfx-manifest.json";
        private const string PackRoot = "Assets/03_ThirdParty/Universal Sound FX";
        private const string AudioRoot = "Assets/02_Shared/Audio";
        private const string CueRoot = AudioRoot + "/Cues";
        private const string MixerPath = AudioRoot + "/Mixers/Zombera.mixer";
        private const string SummaryPath = "artifacts/sfx/content-build.txt";
        private const float DefaultVolumeJitter = 0.1f;

        /// <summary>Kept at 2 m because it is not a manifest field; the cue asset carries it.</summary>
        public const float DefaultMinDistance = 2f;

        [MenuItem("Zombera/Audio/Build SFX Content")]
        public static void BuildMenu()
        {
            Build(false);
        }

        /// <summary>Validates (dry run) or copies, imports and authors the v1 audio content.</summary>
        public static void Build(bool dryRun)
        {
            if (!File.Exists(ManifestPath))
            {
                Debug.LogError("[SfxContentBuilder] Manifest missing: " + ManifestPath);
                WriteSummary(dryRun, 0, 0, 0, 0, 0, new List<string>(), "manifest-missing");
                return;
            }

            var manifest = JsonUtility.FromJson<SfxManifest>(File.ReadAllText(ManifestPath));
            if (manifest == null || manifest.cues == null)
            {
                Debug.LogError("[SfxContentBuilder] Manifest could not be parsed: " + ManifestPath);
                WriteSummary(dryRun, 0, 0, 0, 0, 0, new List<string>(), "manifest-invalid");
                return;
            }

            var sourceRoot = string.IsNullOrEmpty(manifest.sourceRoot) ? PackRoot : manifest.sourceRoot;
            var copied = 0;
            var inPlace = 0;
            var skipped = 0;
            var clipTotal = 0;
            var missing = new List<string>();
            foreach (var entry in manifest.cues)
            {
                if (entry == null || string.IsNullOrEmpty(entry.cue)) continue;
                var bus = ParseBus(entry.bus);
                var folder = AudioRoot + "/" + BusFolder(bus) + "/" + entry.cue;
                if (!dryRun && NeedsDestinationFolder(entry.clips)) EnsureFolder(folder);
                var clips = CollectClips(entry, sourceRoot, folder, dryRun, ref copied, ref inPlace, ref skipped,
                    ref clipTotal, missing);
                if (!dryRun) CreateOrUpdateCue(entry, bus, clips);
            }

            if (!dryRun) CreateOrUpdateLibrary(manifest.cues);
            var mixerState = dryRun ? "skipped-dry-run" : EnsureMixer();
            if (!dryRun) AssetDatabase.SaveAssets();

            WriteSummary(dryRun, manifest.cues.Length, clipTotal, copied, inPlace, skipped, missing, mixerState);
            var message = "[SfxContentBuilder] cues=" + manifest.cues.Length + " clips=" + clipTotal +
                          " copied=" + copied + " inPlace=" + inPlace + " skipped=" + skipped +
                          " missing=" + missing.Count + " mixer=" + mixerState;
            if (missing.Count > 0) Debug.LogWarning(message);
            else Debug.Log(message);
        }

        /// <summary>
        ///     Resolves one manifest clip: a full project path (starting with Assets/) is used as-is,
        ///     while every pack-relative row still resolves under the manifest's single sourceRoot.
        /// </summary>
        public static string ResolveClipPath(string sourceRoot, string clip)
        {
            if (string.IsNullOrEmpty(clip)) return clip;
            if (IsInPlace(clip)) return clip;
            var root = string.IsNullOrEmpty(sourceRoot) ? PackRoot : sourceRoot;
            return root + "/" + clip;
        }

        /// <summary>True when a manifest clip names a full project path; such a row is used in place.</summary>
        public static bool IsInPlace(string clip) =>
            !string.IsNullOrEmpty(clip) && clip.StartsWith("Assets/", StringComparison.Ordinal);

        /// <summary>
        ///     The copy destination for a clip, or null when the clip is used in place. Pure, so a test can
        ///     prove an in-place row is never copied and therefore never gets importer settings.
        /// </summary>
        public static string PlanDestination(string sourceRoot, string folder, string clip)
        {
            if (IsInPlace(clip)) return null;
            return folder + "/" + Path.GetFileName(ResolveClipPath(sourceRoot, clip));
        }

        /// <summary>
        ///     Relative rows are re-imported (forceToMono, Vorbis quality, loadType); an in-place row is never
        ///     written, so its existing Vefects .meta stays untouched.
        /// </summary>
        public static bool WritesImporterSettings(string clip) => !IsInPlace(clip);

        /// <summary>No cue folder is created when every clip in the row is used in place.</summary>
        public static bool NeedsDestinationFolder(string[] clips)
        {
            if (clips == null) return false;
            foreach (var clip in clips)
                if (!IsInPlace(clip)) return true;
            return false;
        }

        private static List<AudioClip> CollectClips(SfxManifestEntry entry, string sourceRoot, string folder,
            bool dryRun, ref int copied, ref int inPlace, ref int skipped, ref int clipTotal, List<string> missing)
        {
            var clips = new List<AudioClip>();
            if (entry.clips == null) return clips;
            foreach (var relative in entry.clips)
            {
                clipTotal++;
                var source = ResolveClipPath(sourceRoot, relative);
                if (!File.Exists(source))
                {
                    missing.Add(entry.cue + ": " + relative);
                    continue;
                }

                var destination = PlanDestination(sourceRoot, folder, relative);
                if (destination == null)
                {
                    if (!dryRun)
                    {
                        var inPlaceClip = AssetDatabase.LoadAssetAtPath<AudioClip>(source);
                        if (inPlaceClip == null)
                        {
                            missing.Add(entry.cue + ": load failed " + relative);
                            continue;
                        }

                        clips.Add(inPlaceClip);
                    }

                    inPlace++;
                    continue;
                }

                if (dryRun)
                {
                    if (File.Exists(destination)) skipped++;
                    else copied++;
                    continue;
                }

                if (File.Exists(destination))
                {
                    skipped++;
                }
                else
                {
                    if (!AssetDatabase.CopyAsset(source, destination))
                    {
                        missing.Add(entry.cue + ": copy failed " + relative);
                        continue;
                    }

                    copied++;
                }

                if (WritesImporterSettings(relative)) ConfigureImporter(destination, entry.bus, entry.loop);
                var clip = AssetDatabase.LoadAssetAtPath<AudioClip>(destination);
                if (clip != null) clips.Add(clip);
            }

            return clips;
        }

        private static void ConfigureImporter(string path, string busName, bool loop)
        {
            var importer = AssetImporter.GetAtPath(path) as AudioImporter;
            if (importer == null) return;
            var clip = AssetDatabase.LoadAssetAtPath<AudioClip>(path);
            var length = clip != null ? clip.length : 0f;
            var bus = ParseBus(busName);
            importer.forceToMono = bus != SfxBus.Ambient;
            var settings = importer.defaultSampleSettings;
            settings.compressionFormat = AudioCompressionFormat.Vorbis;
            settings.quality = 0.5f;
            settings.loadType = ChooseLoadType(bus, loop, length);
            importer.defaultSampleSettings = settings;
            importer.SaveAndReimport();
        }

        private static AudioClipLoadType ChooseLoadType(SfxBus bus, bool loop, float length)
        {
            if (bus == SfxBus.Ambient || loop) return AudioClipLoadType.Streaming;
            return length < 1f ? AudioClipLoadType.DecompressOnLoad : AudioClipLoadType.CompressedInMemory;
        }

        private static void CreateOrUpdateCue(SfxManifestEntry entry, SfxBus bus, List<AudioClip> clips)
        {
            EnsureFolder(CueRoot);
            var assetPath = CueRoot + "/" + entry.cue + ".asset";
            var cue = AssetDatabase.LoadAssetAtPath<SfxCue>(assetPath);
            if (cue == null)
            {
                cue = ScriptableObject.CreateInstance<SfxCue>();
                AssetDatabase.CreateAsset(cue, assetPath);
            }

            var so = new SerializedObject(cue);
            so.FindProperty("_cueId").stringValue = entry.cue;
            so.FindProperty("_bus").enumValueIndex = (int)bus;
            var jitter = entry.hasVolumeJitter ? entry.volumeJitter : DefaultVolumeJitter;
            so.FindProperty("_volume").floatValue = Mathf.Clamp01(entry.volume);
            so.FindProperty("_volumeJitter").floatValue = Mathf.Clamp(jitter, 0f, 0.5f);
            so.FindProperty("_pitchMin").floatValue = entry.pitchMin;
            so.FindProperty("_pitchMax").floatValue = entry.pitchMax;
            so.FindProperty("_spatialBlend").floatValue = entry.spatial ? 1f : 0f;
            so.FindProperty("_minDistance").floatValue = DefaultMinDistance;
            so.FindProperty("_maxDistance").floatValue = entry.maxDistance;
            so.FindProperty("_maxInstances").intValue = Mathf.Max(1, entry.maxInstances);
            so.FindProperty("_minIntervalSeconds").floatValue = Mathf.Max(0f, entry.minInterval);
            so.FindProperty("_priority").intValue = EffectivePriority(entry.priority);
            so.FindProperty("_loop").boolValue = entry.loop;
            var clipsProperty = so.FindProperty("_clips");
            clipsProperty.arraySize = clips.Count;
            for (var i = 0; i < clips.Count; i++)
                clipsProperty.GetArrayElementAtIndex(i).objectReferenceValue = clips[i];
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(cue);
        }

        /// <summary>Optional manifest priority; absent or non-positive means the existing default 128.</summary>
        public static int EffectivePriority(int manifestPriority)
        {
            return manifestPriority > 0 ? Mathf.Clamp(manifestPriority, 0, 255) : 128;
        }

        private static void CreateOrUpdateLibrary(SfxManifestEntry[] entries)
        {
            EnsureFolder(CueRoot);
            var assetPath = CueRoot + "/SfxCueLibrary.asset";
            var library = AssetDatabase.LoadAssetAtPath<SfxCueLibrary>(assetPath);
            if (library == null)
            {
                library = ScriptableObject.CreateInstance<SfxCueLibrary>();
                AssetDatabase.CreateAsset(library, assetPath);
            }

            var so = new SerializedObject(library);
            foreach (var entry in entries)
            {
                if (entry == null || string.IsNullOrEmpty(entry.cue)) continue;
                var property = so.FindProperty(CueFieldName(entry.cue));
                if (property == null) continue;
                property.objectReferenceValue = AssetDatabase.LoadAssetAtPath<SfxCue>(CueRoot + "/" + entry.cue + ".asset");
            }

            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(library);
        }

        /// <summary>"Melee.Swing" -> "_meleeSwing"; "UI.Click" -> "_uiClick"; "Amb.Day" -> "_ambDay".</summary>
        public static string CueFieldName(string cueName)
        {
            if (string.IsNullOrEmpty(cueName)) return string.Empty;
            var builder = new System.Text.StringBuilder("_");
            var segments = cueName.Split('.');
            for (var i = 0; i < segments.Length; i++)
            {
                var segment = segments[i];
                if (segment.Length == 0) continue;
                if (builder.Length > 1)
                {
                    builder.Append(char.ToUpperInvariant(segment[0])).Append(segment.Substring(1));
                    continue;
                }

                var allCaps = true;
                for (var c = 0; c < segment.Length; c++)
                {
                    if (!char.IsUpper(segment[c])) { allCaps = false; break; }
                }

                if (allCaps) builder.Append(segment.ToLowerInvariant());
                else builder.Append(char.ToLowerInvariant(segment[0])).Append(segment.Substring(1));
            }

            return builder.ToString();
        }

        private static string EnsureMixer()
        {
            if (File.Exists(MixerPath)) return EnsureGroups() ? "existing" : "unavailable";
            try
            {
                var type = FindMixerControllerType();
                if (type == null)
                {
                    Debug.LogWarning("[SfxContentBuilder] AudioMixerController type not found; mixer skipped.");
                    return "unavailable";
                }
                var create = type.GetMethod("CreateMixerControllerAtPath",
                    BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic, null,
                    new[] { typeof(string) }, null);
                if (create == null)
                {
                    Debug.LogWarning("[SfxContentBuilder] CreateMixerControllerAtPath not found; mixer skipped.");
                    return "unavailable";
                }
                var controller = create.Invoke(null, new object[] { MixerPath });
                if (!(controller is AudioMixer)) controller = AssetDatabase.LoadAssetAtPath<AudioMixer>(MixerPath);
                if (!(controller is AudioMixer mixer)) return "unavailable";
                CreateGroups(controller, type, mixer);
                AssetDatabase.SaveAssets();
                AssetDatabase.Refresh();
                return "created";
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[SfxContentBuilder] AudioMixer API unavailable: " + exception.Message);
                return "unavailable";
            }
        }

        private static bool EnsureGroups()
        {
            var mixer = AssetDatabase.LoadAssetAtPath<AudioMixer>(MixerPath);
            if (mixer == null) return false;
            try
            {
                var type = FindMixerControllerType();
                if (type == null)
                {
                    Debug.LogWarning("[SfxContentBuilder] AudioMixerController type not found; groups unchanged.");
                    return false;
                }
                CreateGroups(mixer, type, mixer);
                AssetDatabase.SaveAssets();
                return true;
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[SfxContentBuilder] Could not update mixer groups: " + exception.Message);
                return false;
            }
        }

        private static void CreateGroups(object controller, Type type, AudioMixer mixer)
        {
            if (controller == null || type == null || mixer == null) return;
            var master = ReadMasterGroup(controller, type);
            var createGroup = type.GetMethod("CreateNewGroup",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null,
                new[] { typeof(string), typeof(bool) }, null);
            var addChild = FindTwoArgumentMethod(type, "AddChildToParent");
            if (createGroup == null || addChild == null)
            {
                Debug.LogWarning("[SfxContentBuilder] Mixer group API not found (CreateNewGroup/AddChildToParent); groups skipped.");
                return;
            }
            foreach (var groupName in new[] { "SFX", "Ambient", "UI" })
            {
                if (mixer.FindMatchingGroups(groupName).Length > 0) continue;
                var group = createGroup.Invoke(controller, new object[] { groupName, true });
                if (group != null) addChild.Invoke(controller, new[] { group, master });
            }
        }

        private static object ReadMasterGroup(object controller, Type type)
        {
            var property = type.GetProperty("masterGroup",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (property != null) return property.GetValue(controller);
            var field = type.GetField("masterGroup",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            return field != null ? field.GetValue(controller) : null;
        }

        private static MethodInfo FindTwoArgumentMethod(Type type, string name)
        {
            foreach (var method in type.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
            {
                if (method.Name == name && method.GetParameters().Length == 2) return method;
            }

            return null;
        }

        private static Type FindMixerControllerType()
        {
            var type = Type.GetType("UnityEditor.Audio.AudioMixerController, UnityEditor.CoreModule") ??
                       Type.GetType("UnityEditor.Audio.AudioMixerController, UnityEditor");
            if (type != null) return type;
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                type = assembly.GetType("UnityEditor.Audio.AudioMixerController");
                if (type != null) return type;
            }

            return null;
        }

        private static SfxBus ParseBus(string busName)
        {
            if (string.Equals(busName, "Ambient", StringComparison.OrdinalIgnoreCase)) return SfxBus.Ambient;
            if (string.Equals(busName, "UI", StringComparison.OrdinalIgnoreCase)) return SfxBus.Ui;
            return SfxBus.Sfx;
        }

        private static string BusFolder(SfxBus bus)
        {
            switch (bus)
            {
                case SfxBus.Ambient: return "Ambience";
                case SfxBus.Ui: return "UI";
                default: return "SFX";
            }
        }

        private static void EnsureFolder(string folder)
        {
            if (AssetDatabase.IsValidFolder(folder)) return;
            var parent = Path.GetDirectoryName(folder)?.Replace('\\', '/');
            if (string.IsNullOrEmpty(parent)) return;
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(folder));
        }

        private static void WriteSummary(bool dryRun, int cueCount, int clipTotal, int copied, int inPlace,
            int skipped, List<string> missing, string mixerState)
        {
            var lines = new List<string>
            {
                "SfxContentBuilder " + DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture),
                "dryRun=" + dryRun,
                "cues=" + cueCount,
                "clips=" + clipTotal,
                "copied=" + copied,
                "inPlace=" + inPlace,
                "skippedExisting=" + skipped,
                "missing=" + missing.Count,
                "mixer=" + mixerState
            };
            foreach (var item in missing) lines.Add("missing: " + item);
            try
            {
                var directory = Path.GetDirectoryName(Path.GetFullPath(SummaryPath));
                if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
                File.WriteAllLines(SummaryPath, lines);
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[SfxContentBuilder] Could not write summary: " + exception.Message);
            }
        }

        // JsonUtility populates these by reflection; the compiler cannot see the writes.
#pragma warning disable 0649
        [Serializable]
        private sealed class SfxManifest
        {
            public string sourceRoot;
            public SfxManifestEntry[] cues;
        }

        [Serializable]
        private sealed class SfxManifestEntry
        {
            public string cue;
            public string bus;
            public bool loop;
            public bool spatial;
            public int maxInstances;
            public float minInterval;
            public float volume;
            public float volumeJitter;
            public bool hasVolumeJitter;
            public float pitchMin;
            public float pitchMax;
            public float maxDistance;
            public int priority;
            public string[] clips;
        }
#pragma warning restore 0649
    }
}

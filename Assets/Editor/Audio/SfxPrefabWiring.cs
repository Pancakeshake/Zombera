using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Audio;
using Zombera.Audio;

namespace Zombera.Editor.Audio
{
    /// <summary>
    ///     Wires the v1 audio components into the [GameManager] prefab without opening a scene. Every run is
    ///     idempotent: one Audio child, one of each component, and refs only written when they differ.
    /// </summary>
    public static class SfxPrefabWiring
    {
        private const string PrefabPath =
            "Assets/02_Shared/Prefabs/Systems/GameManager/[GameManager].prefab";
        private const string LibraryPath = "Assets/02_Shared/Audio/Cues/SfxCueLibrary.asset";
        private const string MixerPath = "Assets/02_Shared/Audio/Mixers/Zombera.mixer";
        private const string SummaryPath = "artifacts/sfx/prefab-wire.txt";
        private const string AudioChildName = "Audio";

        [MenuItem("Zombera/Audio/Wire GameManager Prefab")]
        public static void WireMenu()
        {
            Wire(false);
        }

        /// <summary>Wires the prefab in place; a dry run reports the same changes but never saves.</summary>
        public static void Wire(bool dryRun)
        {
            var report = new List<string>
            {
                "SfxPrefabWiring " + DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture),
                "dryRun=" + dryRun,
                "prefab=" + PrefabPath
            };
            var changed = false;
            var saved = false;
            GameObject root = null;
            try
            {
                if (!File.Exists(PrefabPath))
                {
                    report.Add("prefabExists=False");
                    report.Add("error=prefab not found");
                }
                else
                {
                    report.Add("prefabExists=True");
                    root = PrefabUtility.LoadPrefabContents(PrefabPath);
                    changed = WireContents(root, report);
                    if (changed && !dryRun)
                    {
                        PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
                        saved = true;
                    }
                }
            }
            catch (Exception exception)
            {
                report.Add("error=" + exception.GetType().Name + ": " + exception.Message);
                Debug.LogError("[SfxPrefabWiring] " + exception);
            }
            finally
            {
                if (root != null) PrefabUtility.UnloadPrefabContents(root);
            }

            report.Add("changed=" + changed);
            report.Add("saved=" + saved);
            WriteSummary(report);
        }

        private static bool WireContents(GameObject root, List<string> report)
        {
            if (root == null)
            {
                report.Add("rootFound=False");
                return false;
            }

            report.Add("rootFound=True root=" + root.name + " children=" + root.transform.childCount);
            var changed = false;
            var audio = FindOrCreateAudioChild(root, report, ref changed);
            var service = FindOrAdd<SfxService>(root, audio, report, ref changed);
            var ambient = FindOrAdd<SfxAmbientController>(root, audio, report, ref changed);
            var bridge = FindOrAdd<SfxGameplayBridge>(root, audio, report, ref changed);
            var vocals = FindOrAdd<SfxZombieVocalTracker>(root, audio, report, ref changed);
            var footsteps = FindOrAdd<SfxFootstepTracker>(root, audio, report, ref changed);
            var engines = FindOrAdd<SfxVehicleEngineTracker>(root, audio, report, ref changed);

            var listener = WireListener(root, report, ref changed);

            var library = LoadLibrary(report);
            var mixer = AssetDatabase.LoadAssetAtPath<AudioMixer>(MixerPath);
            report.Add("mixer=" + (mixer != null ? MixerPath : "missing (mixer groups stay null)"));
            var sfxGroup = FindGroup(mixer, "SFX");
            var ambientGroup = FindGroup(mixer, "Ambient");
            var uiGroup = FindGroup(mixer, "UI");
            report.Add("groups=SFX:" + GroupState(sfxGroup) + " Ambient:" + GroupState(ambientGroup) +
                       " UI:" + GroupState(uiGroup));

            changed |= AssignBridge(bridge, library, service, ambient, report);
            changed |= AssignService(service, sfxGroup, ambientGroup, uiGroup, report);
            changed |= AssignAmbient(ambient, ambientGroup, library, report);
            changed |= AssignTrackers(vocals, footsteps, engines, library, service, listener, report);
            return changed;
        }

        private static GameObject FindOrCreateAudioChild(GameObject root, List<string> report, ref bool changed)
        {
            var existing = root.transform.Find(AudioChildName);
            if (existing != null)
            {
                report.Add("existingAudioChild=True");
                return existing.gameObject;
            }

            var audio = new GameObject(AudioChildName);
            audio.transform.SetParent(root.transform, false);
            changed = true;
            report.Add("existingAudioChild=False added=Audio child");
            return audio;
        }

        private static T FindOrAdd<T>(GameObject root, GameObject audio, List<string> report, ref bool changed)
            where T : Component
        {
            var components = root.GetComponentsInChildren<T>(true);
            if (components.Length > 0)
            {
                var host = components[0].gameObject.name;
                report.Add("existing=" + typeof(T).Name + " on " + host + " count=" + components.Length);
                if (components.Length > 1)
                    report.Add("warning=duplicate " + typeof(T).Name + " count=" + components.Length +
                               "; reusing first, not adding another");
                return components[0];
            }

            var added = audio.AddComponent<T>();
            changed = true;
            report.Add("added=" + typeof(T).Name + " on " + audio.name);
            return added;
        }

        private static Transform WireListener(GameObject root, List<string> report, ref bool changed)
        {
            var listeners = root.GetComponentsInChildren<AudioListener>(true);
            AudioListener enabled = null;
            for (var i = 0; i < listeners.Length; i++)
            {
                if (!listeners[i].enabled) continue;
                enabled = listeners[i];
                break;
            }

            if (enabled == null)
            {
                report.Add("listener=missing (no enabled AudioListener)");
                return null;
            }

            var host = enabled.gameObject.name;
            report.Add("listener=" + host + " enabledCount=" + CountEnabled(listeners) +
                       " totalCount=" + listeners.Length);
            if (enabled.gameObject.GetComponent<AudioListenerFollow>() == null)
            {
                enabled.gameObject.AddComponent<AudioListenerFollow>();
                changed = true;
                report.Add("added=AudioListenerFollow on " + host);
            }
            else
            {
                report.Add("existing=AudioListenerFollow on " + host);
            }

            return enabled.transform;
        }

        private static int CountEnabled(AudioListener[] listeners)
        {
            var count = 0;
            for (var i = 0; i < listeners.Length; i++)
                if (listeners[i].enabled) count++;
            return count;
        }

        private static SfxCueLibrary LoadLibrary(List<string> report)
        {
            var library = AssetDatabase.LoadAssetAtPath<SfxCueLibrary>(LibraryPath);
            if (library != null)
            {
                report.Add("library=" + LibraryPath);
                return library;
            }

            var guids = AssetDatabase.FindAssets("t:SfxCueLibrary");
            if (guids != null && guids.Length > 0)
            {
                var path = AssetDatabase.GUIDToAssetPath(guids[0]);
                library = AssetDatabase.LoadAssetAtPath<SfxCueLibrary>(path);
                report.Add("library=" + path + " (fallback search, count=" + guids.Length + ")");
                return library;
            }

            report.Add("library=MISSING (" + LibraryPath + ")");
            return null;
        }

        private static AudioMixerGroup FindGroup(AudioMixer mixer, string name)
        {
            if (mixer == null) return null;
            var groups = mixer.FindMatchingGroups(name);
            return groups != null && groups.Length > 0 ? groups[0] : null;
        }

        private static string GroupState(AudioMixerGroup group)
        {
            return group != null ? group.name : "null";
        }

        private static bool AssignBridge(SfxGameplayBridge bridge, SfxCueLibrary library, SfxService service,
            SfxAmbientController ambient, List<string> report)
        {
            if (bridge == null) return false;
            var so = new SerializedObject(bridge);
            var changed = AssignRef(so, "_library", library, "bridge._library", report);
            changed |= AssignRef(so, "_service", service, "bridge._service", report);
            changed |= AssignRef(so, "_ambient", ambient, "bridge._ambient", report);
            if (changed) so.ApplyModifiedPropertiesWithoutUndo();
            return changed;
        }

        private static bool AssignService(SfxService service, AudioMixerGroup sfxGroup,
            AudioMixerGroup ambientGroup, AudioMixerGroup uiGroup, List<string> report)
        {
            if (service == null) return false;
            var so = new SerializedObject(service);
            var changed = AssignRef(so, "_sfxGroup", sfxGroup, "service._sfxGroup", report);
            changed |= AssignRef(so, "_ambientGroup", ambientGroup, "service._ambientGroup", report);
            changed |= AssignRef(so, "_uiGroup", uiGroup, "service._uiGroup", report);
            if (changed) so.ApplyModifiedPropertiesWithoutUndo();
            return changed;
        }

        private static bool AssignAmbient(SfxAmbientController ambient, AudioMixerGroup ambientGroup,
            SfxCueLibrary library, List<string> report)
        {
            if (ambient == null) return false;
            var so = new SerializedObject(ambient);
            var changed = AssignRef(so, "_ambientGroup", ambientGroup, "ambient._ambientGroup", report);
            changed |= AssignRef(so, "_dayCue", library != null ? library.AmbDay : null, "ambient._dayCue", report);
            changed |= AssignRef(so, "_nightCue", library != null ? library.AmbNight : null,
                "ambient._nightCue", report);
            changed |= AssignRef(so, "_windCue", library != null ? library.AmbWind : null,
                "ambient._windCue", report);
            if (changed) so.ApplyModifiedPropertiesWithoutUndo();
            return changed;
        }

        private static bool AssignTrackers(SfxZombieVocalTracker vocals, SfxFootstepTracker footsteps,
            SfxVehicleEngineTracker engines, SfxCueLibrary library, SfxService service, Transform listener,
            List<string> report)
        {
            var changed = AssignTrackerRefs(vocals, library, service, listener, "vocal", report);
            changed |= AssignTrackerRefs(footsteps, library, service, listener, "footstep", report);
            changed |= AssignTrackerRefs(engines, library, service, listener, "engine", report);
            return changed;
        }

        private static bool AssignTrackerRefs(Component tracker, SfxCueLibrary library, SfxService service,
            Transform listener, string label, List<string> report)
        {
            if (tracker == null) return false;
            var so = new SerializedObject(tracker);
            var changed = AssignRef(so, "_library", library, label + "._library", report);
            changed |= AssignRef(so, "_service", service, label + "._service", report);
            changed |= AssignRef(so, "_listener", listener, label + "._listener", report);
            if (changed) so.ApplyModifiedPropertiesWithoutUndo();
            return changed;
        }

        private static bool AssignRef(SerializedObject so, string propertyName, UnityEngine.Object value,
            string label, List<string> report)
        {
            var property = so.FindProperty(propertyName);
            if (property == null)
            {
                report.Add(label + "=MISSING PROPERTY");
                return false;
            }

            var before = property.objectReferenceValue;
            var changed = before != value;
            if (changed) property.objectReferenceValue = value;
            report.Add(label + "=" + Describe(value) + (changed ? " (set)" : " (unchanged)"));
            return changed;
        }

        private static string Describe(UnityEngine.Object value)
        {
            if (value == null) return "null";
            var path = AssetDatabase.GetAssetPath(value);
            return string.IsNullOrEmpty(path) ? value.name : value.name + " <" + path + ">";
        }

        private static void WriteSummary(List<string> lines)
        {
            try
            {
                var path = Path.GetFullPath(SummaryPath);
                var directory = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
                File.WriteAllLines(path, lines);
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[SfxPrefabWiring] Could not write summary: " + exception.Message);
            }

            Debug.Log("[SfxPrefabWiring] " + string.Join("; ", lines.ToArray()));
        }
    }
}

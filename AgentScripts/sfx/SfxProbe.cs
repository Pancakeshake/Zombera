// SfxProbe.cs - in-play probe for `unity command run_script`; one entry per call.
// Smoke plays every non-null library cue once (2D, tag probe.smoke).
// Dump writes artifacts/sfx/playback-log.txt (header + SfxPlaybackLog.Shared.WriteReport) and returns the header.
// Outside Assets/ on purpose; it compiles against the staged Zombera.Audio assemblies. ASCII only.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Audio;

public static class SfxProbe
{
    private const string LibraryPath = "Assets/02_Shared/Audio/Cues/SfxCueLibrary.asset";
    private const string SmokeTag = "probe.smoke";
    private const string LogPath = "artifacts/sfx/playback-log.txt";

    /// <summary>Plays every non-null cue in the library once through SfxService.Instance.</summary>
    public static string Smoke()
    {
        var library = FindLibrary();
        var service = SfxService.Instance;
        var cues = ListCues(library);
        var sb = new StringBuilder();
        sb.Append("SfxProbe.Smoke playMode=").Append(EditorApplication.isPlaying);
        sb.Append(" service=").Append(service != null ? "present" : "MISSING");
        sb.Append(" library=").Append(library != null ? AssetDatabase.GetAssetPath(library) : "MISSING");
        sb.Append(" cues=").Append(cues.Count);

        if (!EditorApplication.isPlaying)
        {
            sb.Append(" played=0 skipped=").Append(cues.Count).Append(" reason=not in play mode");
            return sb.ToString();
        }

        if (service == null)
        {
            sb.Append(" played=0 skipped=").Append(cues.Count).Append(" reason=SfxService.Instance missing");
            return sb.ToString();
        }

        var played = 0;
        var skipped = new List<string>();
        foreach (var cue in cues)
        {
            if (cue == null) continue;
            if (cue.ClipCount == 0)
            {
                skipped.Add(cue.CueId + ": no clips");
                continue;
            }

            if (service.Play2D(cue, SmokeTag)) played++;
            else skipped.Add(cue.CueId + ": Play2D rejected");
        }

        sb.Append(" played=").Append(played).Append(" skipped=").Append(skipped.Count);
        sb.Append(" tag=").Append(SmokeTag);
        if (skipped.Count == 0) return sb.ToString();

        sb.AppendLine();
        foreach (var reason in skipped) sb.Append("skipped ").Append(reason).AppendLine();
        return sb.ToString().TrimEnd();
    }

    /// <summary>Writes the playback log plus a header and returns that header.</summary>
    public static string Dump()
    {
        var service = SfxService.Instance;
        var listener = FindEnabledListener(out var listenerCount);
        var camera = Camera.main;
        var ambient = UnityEngine.Object.FindFirstObjectByType<SfxAmbientController>();
        var buffer = new SfxPlaybackEntry[SfxPlaybackLog.Capacity];
        var entries = SfxPlaybackLog.Shared.CopyRecent(buffer);
        var tags = CountTags(buffer, entries);

        var sb = new StringBuilder();
        sb.AppendLine("SfxProbe.Dump utc=" + DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture));
        sb.AppendLine("playMode=" + EditorApplication.isPlaying);
        sb.AppendLine("service=" + (service != null ? "present" : "MISSING"));
        sb.AppendLine("voices=" + VoiceCount(service));
        sb.AppendLine("listeners=" + listenerCount);
        sb.AppendLine("listener=" + DescribeListener(listener));
        sb.AppendLine("cameraMain=" + DescribeCamera(camera));
        sb.AppendLine("listenerDistance=" + Distance(listener, camera));
        sb.AppendLine("ambientNight=" + (ambient != null ? ambient.IsNight.ToString() : "n/a"));
        sb.AppendLine("logEntries=" + entries);
        sb.AppendLine("tags=" + DescribeTags(tags));
        var path = PlaybackLogPath();
        sb.AppendLine("file=" + path);
        WritePlaybackLog(path, sb.ToString());
        return sb.ToString().TrimEnd();
    }

    private static SfxCueLibrary FindLibrary()
    {
        var library = AssetDatabase.LoadAssetAtPath<SfxCueLibrary>(LibraryPath);
        if (library != null) return library;
        var guids = AssetDatabase.FindAssets("t:SfxCueLibrary");
        if (guids == null || guids.Length == 0) return null;
        return AssetDatabase.LoadAssetAtPath<SfxCueLibrary>(AssetDatabase.GUIDToAssetPath(guids[0]));
    }

    private static List<SfxCue> ListCues(SfxCueLibrary library)
    {
        var cues = new List<SfxCue>();
        if (library == null) return cues;
        var seen = new HashSet<EntityId>();
        var so = new SerializedObject(library);
        var property = so.GetIterator();
        var enterChildren = true;
        while (property.NextVisible(enterChildren))
        {
            enterChildren = false;
            if (property.propertyType != SerializedPropertyType.ObjectReference) continue;
            if (!(property.objectReferenceValue is SfxCue cue)) continue;
            if (seen.Add(cue.GetEntityId())) cues.Add(cue);
        }

        return cues;
    }

    private static AudioListener FindEnabledListener(out int count)
    {
        var listeners = UnityEngine.Object.FindObjectsByType<AudioListener>(
            FindObjectsInactive.Include, FindObjectsSortMode.None);
        count = listeners.Length;
        foreach (var listener in listeners)
            if (listener.enabled)
                return listener;
        return null;
    }

    private static int VoiceCount(SfxService service)
    {
        if (service == null) return 0;
        var field = typeof(SfxService).GetField("_sources", BindingFlags.Instance | BindingFlags.NonPublic);
        return field != null && field.GetValue(service) is Array voices ? voices.Length : 0;
    }

    private static string DescribeListener(AudioListener listener)
    {
        if (listener == null) return "MISSING";
        return listener.gameObject.name + " pos=" + Format(listener.transform.position);
    }

    private static string DescribeCamera(Camera camera)
    {
        return camera != null ? camera.name + " pos=" + Format(camera.transform.position) : "MISSING";
    }

    private static string Distance(AudioListener listener, Camera camera)
    {
        if (listener == null || camera == null) return "n/a";
        return Vector3.Distance(listener.transform.position, camera.transform.position)
            .ToString("0.00", CultureInfo.InvariantCulture);
    }

    private static string Format(Vector3 value)
    {
        return "(" + value.x.ToString("0.00", CultureInfo.InvariantCulture) + "," +
               value.y.ToString("0.00", CultureInfo.InvariantCulture) + "," +
               value.z.ToString("0.00", CultureInfo.InvariantCulture) + ")";
    }

    private static Dictionary<string, int> CountTags(SfxPlaybackEntry[] buffer, int entries)
    {
        var tags = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < entries; i++)
        {
            var tag = buffer[i].SourceTag ?? "(null)";
            tags.TryGetValue(tag, out var current);
            tags[tag] = current + 1;
        }

        return tags;
    }

    private static string DescribeTags(Dictionary<string, int> tags)
    {
        if (tags.Count == 0) return "none";
        var keys = new List<string>(tags.Keys);
        keys.Sort(StringComparer.Ordinal);
        var sb = new StringBuilder();
        for (var i = 0; i < keys.Count; i++)
        {
            if (i > 0) sb.Append(' ');
            sb.Append(keys[i]).Append('=').Append(tags[keys[i]]);
        }

        return sb.ToString();
    }

    private static string PlaybackLogPath()
    {
        return Path.Combine(Directory.GetCurrentDirectory(), LogPath.Replace('/', Path.DirectorySeparatorChar));
    }

    private static void WritePlaybackLog(string path, string header)
    {
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
        using (var writer = new StreamWriter(path, false))
        {
            writer.Write(header);
            if (!header.EndsWith("\n", StringComparison.Ordinal)) writer.WriteLine();
            writer.WriteLine("--- SfxPlaybackLog ---");
            SfxPlaybackLog.Shared.WriteReport(writer);
        }
    }
}

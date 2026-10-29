using System.Globalization;
using System.IO;
using UnityEngine;

namespace Zombera.Audio
{
    /// <summary>One recorded play. Strings are the existing references; nothing is formatted here.</summary>
    public struct SfxPlaybackEntry
    {
        public float Time;
        public string CueId;
        public string ClipName;
        public Vector3 Position;
        public string SourceTag;

        /// <summary>Multiplier applied to the cue's picked volume (1 for a normal play, 0.5 for a graze).</summary>
        public float VolumeScale;
    }

    /// <summary>
    ///     Fixed 256-entry ring buffer of recent plays, for diagnosing "what actually played".
    ///     Recording allocates nothing; formatting happens only in <see cref="WriteReport" />.
    /// </summary>
    public sealed class SfxPlaybackLog
    {
        public const int Capacity = 256;

        public static readonly SfxPlaybackLog Shared = new SfxPlaybackLog();

        private readonly SfxPlaybackEntry[] _entries = new SfxPlaybackEntry[Capacity];
        private int _next;
        private int _count;

        public int Count => _count;

        public void Record(float time, string cueId, string clipName, Vector3 position, string sourceTag,
            float volumeScale = 1f)
        {
            _entries[_next].Time = time;
            _entries[_next].CueId = cueId;
            _entries[_next].ClipName = clipName;
            _entries[_next].Position = position;
            _entries[_next].SourceTag = sourceTag;
            _entries[_next].VolumeScale = volumeScale;
            _next = (_next + 1) % Capacity;
            if (_count < Capacity) _count++;
        }

        public void Clear()
        {
            _next = 0;
            _count = 0;
        }

        /// <summary>Copies oldest-to-newest. When the destination is smaller, the newest entries are kept.</summary>
        public int CopyRecent(SfxPlaybackEntry[] destination)
        {
            if (destination == null || destination.Length == 0 || _count == 0) return 0;
            var copy = _count < destination.Length ? _count : destination.Length;
            var start = (_next - copy + Capacity) % Capacity;
            for (var i = 0; i < copy; i++) destination[i] = _entries[(start + i) % Capacity];
            return copy;
        }

        public void WriteReport(TextWriter writer)
        {
            if (writer == null) return;
            writer.Write("SfxPlaybackLog entries=");
            writer.WriteLine(_count.ToString(CultureInfo.InvariantCulture));
            for (var i = 0; i < _count; i++)
            {
                var index = (_next - _count + i + Capacity) % Capacity;
                var entry = _entries[index];
                writer.Write('[');
                writer.Write(i.ToString(CultureInfo.InvariantCulture));
                writer.Write("] t=");
                writer.Write(entry.Time.ToString("0.000", CultureInfo.InvariantCulture));
                writer.Write(" cue=");
                writer.Write(entry.CueId);
                writer.Write(" clip=");
                writer.Write(entry.ClipName);
                writer.Write(" pos=(");
                writer.Write(entry.Position.x.ToString("0.0", CultureInfo.InvariantCulture));
                writer.Write(',');
                writer.Write(entry.Position.y.ToString("0.0", CultureInfo.InvariantCulture));
                writer.Write(',');
                writer.Write(entry.Position.z.ToString("0.0", CultureInfo.InvariantCulture));
                writer.Write(") tag=");
                writer.Write(entry.SourceTag);
                writer.Write(" vol=");
                writer.WriteLine(entry.VolumeScale.ToString("0.00", CultureInfo.InvariantCulture));
            }
        }
    }
}

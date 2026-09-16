using System.Collections.Generic;
using System.Text;

namespace Zombera.World.Crest
{
    /// <summary>
    /// Per-part timings for one inland-water rebuild, so a slow <c>BuildWaterSurfaces</c> can be ATTRIBUTED
    /// instead of guessed at.
    /// <para>
    /// WHY: that stage measures anywhere from 0.8 s to 37 s with no change to its own code, which means the cost
    /// is state-dependent rather than inherent. Reading the code gives candidates - a forced scene render per
    /// depth-cache populate, and a DestroyImmediate of the whole inland hierarchy - but candidates are not
    /// evidence. These notes name which part actually took the time.
    /// </para>
    /// <para>
    /// Record-only: writes nothing, changes no behaviour, and allocates a handful of strings per build.
    /// </para>
    /// </summary>
    public static class CrestWaterDiagnostics
    {
        private static readonly List<string> _notes = new(8);
        private static long _totalMs;

        /// <summary>Turn off to make the hook free.</summary>
        public static bool Enabled { get; set; } = true;

        public static void Reset()
        {
            _notes.Clear();
            _totalMs = 0L;
        }

        public static void Note(string part, long ms)
        {
            if (Enabled)
                _notes.Add(part + "=" + ms + "ms");
        }

        public static void SetTotal(long ms) => _totalMs = ms;

        public static string Describe()
        {
            if (_notes.Count == 0)
                return "(no inland-water rebuild recorded)";

            var builder = new StringBuilder();
            builder.Append("total=").Append(_totalMs).Append("ms ");
            for (var i = 0; i < _notes.Count; i++)
            {
                if (i > 0)
                    builder.Append(' ');
                builder.Append(_notes[i]);
            }

            return builder.ToString();
        }
    }
}

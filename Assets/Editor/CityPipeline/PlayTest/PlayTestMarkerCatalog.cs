#if UNITY_EDITOR
// PlayTestMarkerCatalog.cs
// Resolves a human marker label to the name the engine actually registered.
//
// WHY THIS IS NOT A LOOKUP. A profiler marker's catalogue name is NOT the string a caller passes to
// Profiler.BeginSample. Measured from a live session (PlayTestMarkerDiagnose, 12,124 markers):
//
//   label "Zombera.Systems::ZombieManager.Update()"
//     catalogue "Zombera.World.dll!Zombera.Systems::ZombieManager.Update() [Invoke]"
//
//   label "ZAC: OnEnable"          -> 0 loose matches, the scope was not in the catalogue at all
//
// So a label is a QUERY. Exact match wins; otherwise a UNIQUE case-insensitive substring match is accepted.
// An ambiguous label resolves to null and is reported, because guessing a name is what produced a report of
// 20 identical rows on the first live run of the sampler.
//
// The catalogue only contains REGISTERED markers. A marker whose scope has never executed may legitimately be
// absent, so a miss is reported as "not found", never as a measurement of zero.

using System;
using System.Collections.Generic;
using Unity.Profiling.LowLevel.Unsafe;

namespace Zombera.Editor.PlayTest
{
    /// <summary>Enumerates the engine's live profiler markers and resolves labels against them.</summary>
    internal static class PlayTestMarkerCatalog
    {
        private const int EnumerationCapacity = 16384;

        /// <summary>Every marker name the engine currently exposes, ordinal-sorted. Empty on failure.</summary>
        public static List<string> Enumerate()
        {
            var names = new List<string>(EnumerationCapacity);

            try
            {
                var handles = new List<ProfilerRecorderHandle>(EnumerationCapacity);
                ProfilerRecorderHandle.GetAvailable(handles);

                for (var i = 0; i < handles.Count; i++)
                {
                    if (!handles[i].Valid)
                        continue;

                    var name = Describe(handles[i]).Name;
                    if (!string.IsNullOrEmpty(name))
                        names.Add(name);
                }
            }
            catch (Exception)
            {
                // A failed enumeration degrades to "nothing resolved", which the report states plainly.
            }

            names.Sort(StringComparer.Ordinal);
            return names;
        }

        /// <summary>
        ///     Resolves a label to a catalogue name: exact first, then a UNIQUE substring match. Returns null
        ///     when nothing matches or when several do.
        /// </summary>
        public static string Resolve(string label, List<string> catalogue)
        {
            if (string.IsNullOrEmpty(label) || catalogue == null)
                return null;

            for (var i = 0; i < catalogue.Count; i++)
            {
                if (string.Equals(catalogue[i], label, StringComparison.Ordinal))
                    return catalogue[i];
            }

            string match = null;
            var matches = 0;

            for (var i = 0; i < catalogue.Count; i++)
            {
                if (catalogue[i].IndexOf(label, StringComparison.OrdinalIgnoreCase) < 0)
                    continue;

                matches++;
                if (matches > 1)
                    return null;

                match = catalogue[i];
            }

            return matches == 1 ? match : null;
        }

        /// <summary>All catalogue names containing <paramref name="label" />, for reporting a near miss.</summary>
        public static List<string> Loose(string label, List<string> catalogue, int limit)
        {
            var found = new List<string>();

            if (string.IsNullOrEmpty(label) || catalogue == null)
                return found;

            for (var i = 0; i < catalogue.Count && found.Count < limit; i++)
            {
                if (catalogue[i].IndexOf(label, StringComparison.OrdinalIgnoreCase) >= 0)
                    found.Add(catalogue[i]);
            }

            return found;
        }

        /// <summary>
        ///     The description of one handle. It is a STATIC method taking the handle, not an instance method -
        ///     reading it as an instance call is a compile error (CS7036), which is how it was found.
        /// </summary>
        public static ProfilerRecorderDescription Describe(ProfilerRecorderHandle handle)
        {
            try
            {
                return ProfilerRecorderHandle.GetDescription(handle);
            }
            catch (Exception)
            {
                return default;
            }
        }
    }
}
#endif

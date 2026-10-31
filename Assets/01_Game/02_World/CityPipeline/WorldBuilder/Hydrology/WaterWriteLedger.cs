using System.Collections.Generic;
using System.Text;
using UnityEngine;
using Zombera.Debugging;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    /// Records which pass left each water height and each water level, and reports when a LATER pass overwrites an
    /// earlier one.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     WHY THIS EXISTS. Four separate defects in one session had the same shape: a pass computed the right answer,
    ///     and a later pass wrote over it. The lake bowl was filled by the shore seal, then again by a re-seal in the
    ///     stage tail; the river channel was re-interpreted by the heightmap overlay; and the river's lake-end level was
    ///     lifted back up by the repair loop. Each was found by bisecting renders and guessing, and each took far longer
    ///     than it should have because the symptom - terrain that looks wrong - says nothing about which of a dozen
    ///     passes is responsible.
    ///     </para>
    ///     <para>
    ///     BRACKET THE PASS, DO NOT INSTRUMENT THE WRITES. The obvious design is a `Note(writer, index)` call at every
    ///     write site, and it is the wrong one twice over: there are dozens of sites, and a pass that forgets to call it
    ///     becomes invisible - which is the same failure mode as a seal that logs nothing when it is disabled. Taking a
    ///     snapshot before and after and diffing it cannot be forgotten by a pass, because the pass is not asked to
    ///     participate at all.
    ///     </para>
    ///     <para>
    ///     CONFLICT MEANS "TWO DIFFERENT PASSES", NOT "CHANGED TWICE". A pass that rewrites its own cells across
    ///     several repair iterations is normal and must not be reported; only a difference in OWNER is interesting. That
    ///     distinction is what keeps the report short enough to read, which is what makes it worth having.
    ///     </para>
    ///     <para>
    ///     COST: one array copy and one array scan per bracketed pass, over the planning grid. Ten passes over 641,601
    ///     cells is a few milliseconds and about 5 MB held for the duration of the build, which is nothing next to the
    ///     alternative of finding the fifth one by eye.
    ///     </para>
    /// </remarks>
    public static class WaterWriteLedger
    {
        /// <summary>Conflicts recorded since the last <see cref="Reset" />, newest first is not guaranteed.</summary>
        private sealed class Conflict
        {
            public string Earlier;
            public string Later;
            public int Count;
            public int ExampleIndex;
            public float Before;
            public float After;
            public bool IsLevel;
        }

        private static readonly List<Conflict> _conflicts = new();
        private static readonly Dictionary<string, int> _indexByOwner = new();

        private static int[] _heightOwner;
        private static float[] _heightValue;
        private static int[] _levelOwner;
        private static float[] _levelValue;

        private static float[] _heightBefore;
        private static float[] _levelBefore;

        private static string _currentOwner;
        private static int _currentId;
        private static int _nextId = 1;
        private static bool _inPass;
        private static bool _enabled = true;

        /// <summary>Turned off wholesale if a build ever needs the memory back. On by default - a silent guard is no guard.</summary>
        public static bool Enabled
        {
            get => _enabled;
            set => _enabled = value;
        }

        /// <summary>How many cross-pass conflicts the build has recorded.</summary>
        public static int ConflictCount => _conflicts.Count;

        /// <summary>Clears everything. Call once at the start of a build.</summary>
        public static void Reset()
        {
            _conflicts.Clear();
            _indexByOwner.Clear();
            _heightOwner = null;
            _heightValue = null;
            _levelOwner = null;
            _levelValue = null;
            _heightBefore = null;
            _levelBefore = null;
            _currentOwner = null;
            _currentId = 0;
            _nextId = 1;
            _inPass = false;
        }

        /// <summary>Snapshots the current heights and levels. Pair with <see cref="EndPass" />.</summary>
        public static void BeginPass(string owner, LandformField field, HydrologyPlan plan)
        {
            if (!_enabled || field == null)
                return;

            using (PerfTrace.Measure("Carve.Ledger.Begin"))
            {
                _currentOwner = owner;
                _currentId = ResolveOwnerId(owner);
                _inPass = true;

                var count = field.WorldHeights.Length;
                _heightBefore ??= new float[count];
                if (_heightBefore.Length != count)
                    _heightBefore = new float[count];
                System.Array.Copy(field.WorldHeights, _heightBefore, count);

                if (plan?.SurfaceWorldY == null)
                {
                    _levelBefore = null;
                    return;
                }

                var levels = plan.SurfaceWorldY.Length;
                _levelBefore ??= new float[levels];
                if (_levelBefore.Length != levels)
                    _levelBefore = new float[levels];
                System.Array.Copy(plan.SurfaceWorldY, _levelBefore, levels);
            }
        }

        /// <summary>Diffs against the snapshot and records any cell or level another pass had already left.</summary>
        public static void EndPass(LandformField field, HydrologyPlan plan)
        {
            if (!_enabled || !_inPass || field == null)
                return;

            using (PerfTrace.Measure("Carve.Ledger.End"))
            {
                _inPass = false;
                var count = field.WorldHeights.Length;
                _heightOwner ??= new int[count];
                _heightValue ??= new float[count];
                if (_heightOwner.Length != count)
                {
                    _heightOwner = new int[count];
                    _heightValue = new float[count];
                }

                for (var i = 0; i < count; i++)
                {
                    var now = field.WorldHeights[i];
                    if (Mathf.Approximately(now, _heightBefore[i]))
                        continue;

                    Note(i, _heightOwner[i], _heightValue[i], now, false);
                    _heightOwner[i] = _currentId;
                    _heightValue[i] = now;
                }

                if (plan?.SurfaceWorldY == null || _levelBefore == null)
                    return;

                var levels = Mathf.Min(plan.SurfaceWorldY.Length, _levelBefore.Length);
                _levelOwner ??= new int[levels];
                _levelValue ??= new float[levels];
                if (_levelOwner.Length != levels)
                {
                    _levelOwner = new int[levels];
                    _levelValue = new float[levels];
                }

                for (var i = 0; i < levels; i++)
                {
                    var now = plan.SurfaceWorldY[i];
                    if (Mathf.Approximately(now, _levelBefore[i]))
                        continue;

                    Note(i, _levelOwner[i], _levelValue[i], now, true);
                    _levelOwner[i] = _currentId;
                    _levelValue[i] = now;
                }
            }
        }

        private static void Note(int index, int previousOwner, float before, float after, bool isLevel)
        {
            // An unclaimed slot, or this same pass touching it again - both are normal and neither is a conflict.
            if (previousOwner == 0 || previousOwner == _currentId)
                return;

            // AGREEMENT IS NOT AN OVERWRITE. Without this the largest entry in the first report was
            // "LakeBowl overwrote SealLakeShores on 2582 cell(s)   112.90 -> 112.90" - a pass writing exactly the
            // value the earlier pass left, which is the two agreeing, not one undoing the other. Reporting it buries
            // the entries that matter under the one category that never does.
            if (Mathf.Approximately(after, before))
                return;

            var earlier = NameOf(previousOwner);
            for (var i = 0; i < _conflicts.Count; i++)
            {
                var existing = _conflicts[i];
                if (existing.Earlier == earlier && existing.Later == _currentOwner && existing.IsLevel == isLevel)
                {
                    existing.Count++;
                    return;
                }
            }

            _conflicts.Add(new Conflict
            {
                Earlier = earlier,
                Later = _currentOwner,
                Count = 1,
                ExampleIndex = index,
                Before = before,
                After = after,
                IsLevel = isLevel
            });
        }

        /// <summary>
        ///     The report, or an empty string when nothing crossed. Ordered by how many cells each conflict covers, so
        ///     the systemic ones are read first.
        /// </summary>
        public static string Report()
        {
            if (_conflicts.Count == 0)
                return string.Empty;

            _conflicts.Sort((a, b) => b.Count.CompareTo(a.Count));

            var text = new StringBuilder();
            text.Append("[WaterWriteLedger] ").Append(_conflicts.Count)
                .Append(" cross-pass conflict(s) - a LATER pass overwrote a value an EARLIER pass had already left:")
                .AppendLine();
            for (var i = 0; i < _conflicts.Count && i < 12; i++)
            {
                var c = _conflicts[i];
                text.Append("  ").Append(c.Later).Append(" overwrote ").Append(c.Earlier)
                    .Append(" on ").Append(c.Count).Append(c.IsLevel ? " level(s)" : " cell(s)")
                    .Append("   e.g. index ").Append(c.ExampleIndex)
                    .Append(": ").Append(c.Before.ToString("F2")).Append(" -> ").Append(c.After.ToString("F2"))
                    .AppendLine();
            }

            if (_conflicts.Count > 12)
                text.Append("  (+").Append(_conflicts.Count - 12).Append(" more)").AppendLine();

            text.Append(
                "  A conflict is not automatically a bug - some passes are meant to correct earlier ones - but every " +
                "defect of this shape in this project appeared here first.");
            return text.ToString();
        }

        private static int ResolveOwnerId(string owner)
        {
            if (_indexByOwner.TryGetValue(owner, out var existing))
                return existing;

            var id = _nextId++;
            _indexByOwner[owner] = id;
            return id;
        }

        private static string NameOf(int id)
        {
            foreach (var pair in _indexByOwner)
            {
                if (pair.Value == id)
                    return pair.Key;
            }

            return "unknown";
        }
    }
}

#if UNITY_EDITOR
// UmaBodyHidePaint.cs
// The pure merge half of keeping hand-painted MeshHide triangles across a pipeline rebuild. It knows
// nothing about Unity types: live bits and computed indices go in, the final bits and the user's
// delta come out. The stage reads the live BitArray before MeshHideAsset.Initialize().
//
// The written record stores the FINAL bits (computed plus user paint), because the next rebuild turns
// live XOR written into the paint applied since this build. The user record is a delta against that
// baseline, not a second copy of the painted mesh.

using System;
using System.Collections.Generic;
using System.IO;

namespace Zombera.Editor
{
    /// <summary>One slot of <c>&lt;Item&gt;_bodyhide.written.json</c>: what the pipeline last wrote.</summary>
    public sealed class UmaBodyHideWrittenSlot
    {
        public UmaBodyHideWrittenSlot(string slotName, int triangleCount, int[] hidden)
        {
            SlotName = slotName ?? string.Empty;
            TriangleCount = triangleCount;
            Hidden = UmaBodyHidePaint.SortedCopy(hidden);
        }

        public string SlotName { get; }

        public int TriangleCount { get; }

        public int[] Hidden { get; }
    }

    /// <summary>One slot of <c>&lt;Item&gt;_bodyhide.user.json</c>: the paint as a delta.</summary>
    public sealed class UmaBodyHideUserSlot
    {
        public UmaBodyHideUserSlot(string slotName, int triangleCount, int[] added, int[] removed)
        {
            SlotName = slotName ?? string.Empty;
            TriangleCount = triangleCount;
            Added = UmaBodyHidePaint.SortedCopy(added);
            Removed = UmaBodyHidePaint.SortedCopy(removed);
        }

        public string SlotName { get; }

        public int TriangleCount { get; }

        public int[] Added { get; }

        public int[] Removed { get; }

        public int Count => Added.Length + Removed.Length;
    }

    /// <summary>One live MeshHideAsset's bits, read before bootstrap decides what to record.</summary>
    public sealed class UmaBodyHideBootstrapLiveSlot
    {
        public UmaBodyHideBootstrapLiveSlot(string slotName, int triangleCount, bool[] liveBits)
        {
            SlotName = slotName ?? string.Empty;
            TriangleCount = triangleCount;
            LiveBits = liveBits == null ? null : (bool[])liveBits.Clone();
        }

        public string SlotName { get; }

        public int TriangleCount { get; }

        public bool[] LiveBits { get; }
    }

    /// <summary>Everything one slot's apply needs to report and persist.</summary>
    public sealed class UmaBodyHidePaintOutcome
    {
        public UmaBodyHidePaintOutcome(
            bool[] finalBits,
            int[] added,
            int[] removed,
            bool triangleCountChanged)
        {
            FinalBits = finalBits;
            Added = added;
            Removed = removed;
            TriangleCountChanged = triangleCountChanged;
        }

        public bool[] FinalBits { get; }

        public int[] Added { get; }

        public int[] Removed { get; }

        public bool TriangleCountChanged { get; }

        public int HiddenCount => UmaBodyHidePaint.CountHidden(FinalBits);

        public bool HasPaint => Added.Length + Removed.Length > 0;
    }

    /// <summary>Pure merge and delta operations for body-hide paint.</summary>
    public static class UmaBodyHidePaint
    {
        /// <summary>The one-line status the stage prints for every slot.</summary>
        public static string FormatSlotLog(string slotName, int added, int removed)
        {
            if (added == 0 && removed == 0)
                return "no user paint";
            return "user paint kept " + slotName + ": +" + added + " / -" + removed;
        }

        /// <summary>
        ///     Applies one slot. <paramref name="liveBits" /> is the pre-Initialize asset state, or null when
        ///     there is no readable asset. A triangle-count change drops the delta and composes as a fresh
        ///     build; the caller is responsible for archiving the old user file.
        /// </summary>
        public static UmaBodyHidePaintOutcome Apply(
            string slotName,
            int triangleCount,
            int[] computedHidden,
            bool[] liveBits,
            UmaBodyHideWrittenSlot written,
            UmaBodyHideUserSlot user)
        {
            var writtenChanged = written != null && written.TriangleCount != triangleCount;
            var userChanged = user != null && user.TriangleCount != triangleCount;

            if (writtenChanged || userChanged)
            {
                return new UmaBodyHidePaintOutcome(
                    ComposeFinal(triangleCount, computedHidden, null, null),
                    Array.Empty<int>(),
                    Array.Empty<int>(),
                    true);
            }

            var added = user == null ? Array.Empty<int>() : user.Added;
            var removed = user == null ? Array.Empty<int>() : user.Removed;
            if (written != null && liveBits != null && liveBits.Length == triangleCount)
            {
                var writtenBits = ToBits(triangleCount, written.Hidden);
                DetectNewPaint(liveBits, writtenBits, out var newAdded, out var newRemoved);
                MergeDeltas(added, removed, newAdded, newRemoved, out added, out removed);
            }

            return new UmaBodyHidePaintOutcome(
                ComposeFinal(triangleCount, computedHidden, added, removed),
                added,
                removed,
                false);
        }

        /// <summary>
        ///     An existing asset without a write-ahead record cannot be applied safely: its live bits may be
        ///     pre-landing paint. A brand-new slot (no asset) is allowed and gets its first record here.
        /// </summary>
        public static bool CanApplyExistingAsset(
            string itemName,
            bool assetExists,
            UmaBodyHideWrittenSlot written,
            out string error)
        {
            if (assetExists && written == null)
            {
                error = "no paint record for " + itemName + "; run UmaBodyHidePaintBootstrap first";
                return false;
            }

            error = null;
            return true;
        }

        /// <summary>The exact one-line status for a bootstrap slot.</summary>
        public static string FormatBootstrapLog(string itemName, string slotName, int added, int removed)
        {
            if (added == 0 && removed == 0)
                return "bootstrap " + itemName + " " + slotName + ": no paint";
            return "bootstrap " + itemName + " " + slotName + ": live differs from baseline by +" +
                   added + " / -" + removed;
        }

        /// <summary>
        ///     Writes the missing write-ahead record for one item from its baseline mask. The record stores
        ///     the BASELINE bits, not the live bits, so the next stage sees live XOR baseline as the user's
        ///     pre-landing paint. Only the written json is touched; DryRun touches nothing.
        /// </summary>
        public static bool TryBootstrapItem(
            string itemName,
            string baselineMaskPath,
            string writtenPath,
            IReadOnlyList<UmaBodyHideBootstrapLiveSlot> liveSlots,
            bool dryRun,
            List<string> lines,
            out string error)
        {
            if (File.Exists(writtenPath))
            {
                lines.Add("skip " + itemName + ": already has " + writtenPath);
                error = null;
                return true;
            }

            if (liveSlots == null || liveSlots.Count == 0)
            {
                lines.Add("skip " + itemName + ": no live MeshHideAsset");
                error = null;
                return true;
            }

            if (!UmaBodyHideMask.TryRead(baselineMaskPath, out var mask, out error))
                return false;
            if (mask.Slots.Count == 0)
            {
                lines.Add("skip " + itemName + ": baseline mask has no slots");
                error = null;
                return true;
            }

            var live = new Dictionary<string, UmaBodyHideBootstrapLiveSlot>(StringComparer.Ordinal);
            for (var i = 0; i < liveSlots.Count; i++)
                live[liveSlots[i].SlotName] = liveSlots[i];

            var records = new List<UmaBodyHideWrittenSlot>(mask.Slots.Count);
            var slotLines = new List<string>(mask.Slots.Count);
            for (var i = 0; i < mask.Slots.Count; i++)
            {
                if (!TryAppendBootstrapSlot(itemName, mask.Slots[i], live, records, slotLines))
                {
                    lines.AddRange(slotLines);
                    error = null;
                    return true;
                }
            }

            if (!dryRun && !UmaBodyHidePaintFile.TryWriteWritten(writtenPath, records, out error))
                return false;

            lines.AddRange(slotLines);
            error = null;
            return true;
        }

        private static bool TryAppendBootstrapSlot(
            string itemName,
            UmaBodyHideSlot baseline,
            Dictionary<string, UmaBodyHideBootstrapLiveSlot> live,
            List<UmaBodyHideWrittenSlot> records,
            List<string> lines)
        {
            if (!live.TryGetValue(baseline.SlotName, out var liveSlot))
            {
                lines.Add("skip " + itemName + " " + baseline.SlotName + ": no live asset");
                return false;
            }

            if (liveSlot.TriangleCount != baseline.TriangleCount)
            {
                lines.Add("skip " + itemName + " " + baseline.SlotName + ": triangle count live " +
                          liveSlot.TriangleCount + " != baseline " + baseline.TriangleCount);
                return false;
            }

            if (liveSlot.LiveBits == null || liveSlot.LiveBits.Length != baseline.TriangleCount)
            {
                var length = liveSlot.LiveBits == null ? "missing" : liveSlot.LiveBits.Length.ToString();
                lines.Add("skip " + itemName + " " + baseline.SlotName + ": live bit array " + length +
                          " != baseline " + baseline.TriangleCount);
                return false;
            }

            var baselineBits = ToBits(baseline.TriangleCount, baseline.Hidden);
            DetectNewPaint(liveSlot.LiveBits, baselineBits, out var added, out var removed);
            lines.Add(FormatBootstrapLog(itemName, baseline.SlotName, added.Length, removed.Length));
            records.Add(new UmaBodyHideWrittenSlot(baseline.SlotName, baseline.TriangleCount, baseline.Hidden));
            return true;
        }

        /// <summary>Paint since the last build: bits the user added and bits the user removed.</summary>
        public static void DetectNewPaint(bool[] live, bool[] written, out int[] added, out int[] removed)
        {
            var additions = new List<int>();
            var removals = new List<int>();
            var count = Math.Min(live == null ? 0 : live.Length, written == null ? 0 : written.Length);
            for (var i = 0; i < count; i++)
            {
                if (live[i] && !written[i])
                    additions.Add(i);
                else if (!live[i] && written[i])
                    removals.Add(i);
            }

            added = additions.ToArray();
            removed = removals.ToArray();
        }

        /// <summary>Merges the newer paint into the old delta; the newer value wins on every triangle.</summary>
        public static void MergeDeltas(
            int[] existingAdded,
            int[] existingRemoved,
            int[] newerAdded,
            int[] newerRemoved,
            out int[] added,
            out int[] removed)
        {
            var mergedAdded = new HashSet<int>(existingAdded ?? Array.Empty<int>());
            var mergedRemoved = new HashSet<int>(existingRemoved ?? Array.Empty<int>());
            if (newerAdded != null)
            {
                for (var i = 0; i < newerAdded.Length; i++)
                {
                    mergedRemoved.Remove(newerAdded[i]);
                    mergedAdded.Add(newerAdded[i]);
                }
            }

            if (newerRemoved != null)
            {
                for (var i = 0; i < newerRemoved.Length; i++)
                {
                    mergedAdded.Remove(newerRemoved[i]);
                    mergedRemoved.Add(newerRemoved[i]);
                }
            }

            added = SortedCopy(mergedAdded);
            removed = SortedCopy(mergedRemoved);
        }

        /// <summary>Final bits = (computed hidden union added) minus removed.</summary>
        public static bool[] ComposeFinal(int triangleCount, int[] computedHidden, int[] added, int[] removed)
        {
            var bits = new bool[triangleCount];
            SetBits(bits, computedHidden, true);
            SetBits(bits, added, true);
            SetBits(bits, removed, false);
            return bits;
        }

        public static bool[] ToBits(int triangleCount, int[] indices)
        {
            var bits = new bool[triangleCount];
            SetBits(bits, indices, true);
            return bits;
        }

        public static int[] ToIndices(bool[] bits)
        {
            if (bits == null)
                return Array.Empty<int>();

            var indices = new List<int>();
            for (var i = 0; i < bits.Length; i++)
            {
                if (bits[i])
                    indices.Add(i);
            }

            return indices.ToArray();
        }

        public static int CountHidden(bool[] bits)
        {
            var count = 0;
            if (bits == null)
                return count;
            for (var i = 0; i < bits.Length; i++)
            {
                if (bits[i])
                    count++;
            }

            return count;
        }

        public static int[] SortedCopy(IEnumerable<int> values)
        {
            if (values == null)
                return Array.Empty<int>();
            var copy = new List<int>(values);
            copy.Sort();
            return copy.ToArray();
        }

        private static void SetBits(bool[] bits, int[] indices, bool value)
        {
            if (indices == null)
                return;
            for (var i = 0; i < indices.Length; i++)
            {
                var index = indices[i];
                if (index >= 0 && index < bits.Length)
                    bits[index] = value;
            }
        }
    }
}
#endif

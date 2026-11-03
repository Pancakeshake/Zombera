#if UNITY_EDITOR
// UmaBodyHideStage.Paint.cs
// The stage's record bookkeeping. The merge itself is UmaBodyHidePaint; this class loads the two
// item-level JSON files, turns their union with the computed mask into work slots, validates that every
// existing live asset has a record before anything is applied, and saves the post-apply records.

using System;
using System.Collections.Generic;
using System.IO;
using UMA;
using UnityEditor;

namespace Zombera.Editor
{
    internal sealed class UmaBodyHidePaintSession
    {
        private readonly Dictionary<string, UmaBodyHideWrittenSlot> _written;
        private readonly Dictionary<string, UmaBodyHideUserSlot> _user;
        private readonly string _writtenPath;
        private readonly string _userPath;
        private readonly string _stalePath;
        private bool _staleChecked;
        private bool _staleArchived;

        private UmaBodyHidePaintSession(
            Dictionary<string, UmaBodyHideWrittenSlot> written,
            Dictionary<string, UmaBodyHideUserSlot> user,
            string maskPath)
        {
            _written = written;
            _user = user;
            _writtenPath = UmaBodyHidePaintFile.WrittenPath(maskPath);
            _userPath = UmaBodyHidePaintFile.UserPath(maskPath);
            _stalePath = UmaBodyHidePaintFile.StaleUserPath(maskPath);
        }

        public static bool TryLoad(
            string maskPath,
            UmaBodyHideMask mask,
            out UmaBodyHidePaintSession session,
            out List<UmaBodyHideSlot> slots,
            out string error)
        {
            session = null;
            slots = null;
            if (!UmaBodyHidePaintFile.TryReadWritten(
                    UmaBodyHidePaintFile.WrittenPath(maskPath), out var written, out error) ||
                !UmaBodyHidePaintFile.TryReadUser(
                    UmaBodyHidePaintFile.UserPath(maskPath), out var user, out error))
                return false;

            session = new UmaBodyHidePaintSession(written, user, maskPath);
            slots = BuildSlots(mask, user);
            return true;
        }

        public UmaBodyHideWrittenSlot Written(string slotName)
        {
            _written.TryGetValue(slotName, out var slot);
            return slot;
        }

        public UmaBodyHideUserSlot User(string slotName)
        {
            _user.TryGetValue(slotName, out var slot);
            return slot;
        }

        /// <summary>
        ///     Preflight: an existing live asset without a slot record fails the whole item before any
        ///     asset is created, initialized or dirtied. New slots (no asset yet) are allowed through.
        /// </summary>
        public bool TryValidateExistingAssets(
            UmaContentContext context,
            IReadOnlyList<UmaBodyHideSlot> slots,
            out string error)
        {
            for (var i = 0; i < slots.Count; i++)
            {
                if (_written.ContainsKey(slots[i].SlotName))
                    continue;

                var folder = context.ItemFolder + "/" +
                             UmaContentPipelineRegistry.UmaSubfolderName(context.ItemName);
                var path = folder + "/" + context.ItemName + "_Hide_" + slots[i].SlotName + ".asset";
                if (AssetDatabase.LoadAssetAtPath<MeshHideAsset>(path) == null)
                    continue;

                return UmaBodyHidePaint.CanApplyExistingAsset(context.ItemName, true, null, out error);
            }

            error = null;
            return true;
        }

        /// <summary>
        ///     Triangle counts disagreed with the new live slot. Archive the original user file once, drop
        ///     this slot's delta, and give the stage the warning it must print.
        /// </summary>
        public bool TryDropChangedSlot(
            string slotName,
            int writtenCount,
            int userCount,
            int triangleCount,
            out string warning,
            out string error)
        {
            warning = null;
            if (!_staleChecked)
            {
                _staleChecked = true;
                if (!UmaBodyHidePaintFile.TryArchiveUserFile(
                        _userPath, _stalePath, out _staleArchived, out error))
                    return false;
            }

            _user.Remove(slotName);
            warning = "WARNING user paint dropped " + slotName + ": triangle count changed (written=" +
                      CountText(writtenCount) + ", user=" + CountText(userCount) + ", current=" +
                      CountText(triangleCount) + "); " +
                      (_staleArchived ? "old user json kept as " + _stalePath : "no old user json to keep");
            error = null;
            return true;
        }

        public void Record(string slotName, int triangleCount, UmaBodyHidePaintOutcome outcome)
        {
            _written[slotName] = new UmaBodyHideWrittenSlot(
                slotName, triangleCount, UmaBodyHidePaint.ToIndices(outcome.FinalBits));
            if (outcome.HasPaint)
            {
                _user[slotName] = new UmaBodyHideUserSlot(
                    slotName, triangleCount, outcome.Added, outcome.Removed);
            }
            else
            {
                _user.Remove(slotName);
            }
        }

        /// <summary>Drops write-ahead records for slots the rebuilt recipe no longer contains.</summary>
        public void KeepWrittenFor(IReadOnlyList<UmaBodyHideSlot> slots)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            for (var i = 0; i < slots.Count; i++)
                names.Add(slots[i].SlotName);

            var stale = new List<string>();
            foreach (var name in _written.Keys)
            {
                if (!names.Contains(name))
                    stale.Add(name);
            }

            for (var i = 0; i < stale.Count; i++)
                _written.Remove(stale[i]);
        }

        public bool TrySave(out string error)
        {
            if (!UmaBodyHidePaintFile.TryWriteWritten(_writtenPath, _written.Values, out error))
                return false;
            if (_user.Count > 0)
                return UmaBodyHidePaintFile.TryWriteUser(_userPath, _user.Values, out error);

            if (!File.Exists(_userPath))
            {
                error = null;
                return true;
            }

            try
            {
                File.Delete(_userPath);
                error = null;
                return true;
            }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException)
            {
                error = "could not remove empty user record " + _userPath + ": " + exception.Message;
                return false;
            }
        }

        private static List<UmaBodyHideSlot> BuildSlots(
            UmaBodyHideMask mask,
            Dictionary<string, UmaBodyHideUserSlot> user)
        {
            var slots = new List<UmaBodyHideSlot>(mask.Slots);
            var names = new HashSet<string>(StringComparer.Ordinal);
            for (var i = 0; i < mask.Slots.Count; i++)
                names.Add(mask.Slots[i].SlotName);

            foreach (var pair in user)
            {
                if (!names.Add(pair.Key))
                    continue;
                slots.Add(new UmaBodyHideSlot(pair.Value.SlotName, pair.Value.TriangleCount, Array.Empty<int>()));
            }

            slots.Sort((left, right) => string.CompareOrdinal(left.SlotName, right.SlotName));
            return slots;
        }

        private static string CountText(int value)
        {
            return value < 0 ? "none" : value.ToString();
        }
    }
}
#endif

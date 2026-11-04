// Result line and post-save roof guard for regenerate-in-place. The report carries the stable seed so a bad
// roll can be reproduced; the guard refuses an "ok" line when a house with rooms lost its Roof children.

#if UNITY_EDITOR
using System;
using UnityEditor;
using UnityEngine;
using Zombera.Interiors;
using Zombera.World.City;

namespace Zombera.Editor
{
    public static partial class ModularSingleLevelHouseGeneratorTool
    {
        private static string ClassifyGenerated(
            string path, string guidBefore, string guidAfter, ResolvedHouse house, string generated,
            int seed, out RegenerateOutcome outcome)
        {
            if (generated == null)
            {
                outcome = RegenerateOutcome.Failed;
                return FormatReportLine(path, guidBefore, guidAfter,
                    house.Template.DisplayName, house.Floors, seed, "FAIL generate-null");
            }

            if (!string.Equals(guidBefore, guidAfter, StringComparison.OrdinalIgnoreCase))
            {
                outcome = RegenerateOutcome.Failed;
                return FormatReportLine(path, guidBefore, guidAfter,
                    house.Template.DisplayName, house.Floors, seed, "FAIL guid-changed");
            }

            if (!TryCheckHouseName(path, out var nameReason))
            {
                outcome = RegenerateOutcome.Failed;
                return FormatReportLine(path, guidBefore, guidAfter,
                    house.Template.DisplayName, house.Floors, seed, "FAIL " + nameReason);
            }

            if (!TryCheckDoorYaw(path, out var doorReason))
            {
                outcome = RegenerateOutcome.Failed;
                return FormatReportLine(path, guidBefore, guidAfter,
                    house.Template.DisplayName, house.Floors, seed, "FAIL " + doorReason);
            }

            if (!TryCheckRoofPresent(path, out var roofReason))
            {
                outcome = RegenerateOutcome.Failed;
                return FormatReportLine(path, guidBefore, guidAfter,
                    house.Template.DisplayName, house.Floors, seed, "FAIL " + roofReason);
            }

            outcome = RegenerateOutcome.Ok;
            return FormatReportLine(path, guidBefore, guidAfter,
                house.Template.DisplayName, house.Floors, seed, "ok");
        }

        /// <summary>
        ///     P4 assert: the overwritten asset keeps the path stem the saved home keys on. A rename would
        ///     register a different archetype and silently lose the home even at the same position.
        /// </summary>
        private static bool TryCheckHouseName(string path, out string reason)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (prefab == null)
            {
                reason = "name-check-no-prefab";
                return false;
            }

            var expected = System.IO.Path.GetFileNameWithoutExtension(path.Replace('\\', '/'));
            var mismatch = HousePlacementPinPolicy.NameMismatchReason(expected, prefab.name);
            if (mismatch == null)
            {
                reason = null;
                return true;
            }

            reason = mismatch;
            return false;
        }

        /// <summary>
        ///     P3 guard: the regenerated prefab's BuildingDoorAnchor must still report the pinned yaw. A
        ///     mismatch is a failed house, not a warning: placement would face the door at another side.
        /// </summary>
        private static bool TryCheckDoorYaw(string path, out string reason)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (prefab == null)
            {
                reason = "door-yaw-check-no-prefab";
                return false;
            }

            var table = HousePlacementPins.Table;
            var stem = System.IO.Path.GetFileNameWithoutExtension(path.Replace('\\', '/'));
            if (table == null || !table.TryGet(stem, out var pin))
            {
                reason = "door-yaw-changed pinned=missing";
                return false;
            }

            var anchor = prefab.GetComponent<BuildingDoorAnchor>();
            var mismatch = HousePlacementPinPolicy.DoorYawMismatchReason(
                anchor != null && anchor.hasDoor,
                anchor != null ? anchor.doorYawOffset : 0f,
                pin.DoorYawDegrees);
            if (mismatch == null)
            {
                reason = null;
                return true;
            }

            reason = mismatch;
            return false;
        }

        /// <summary>
        ///     C1 guard: a saved house with a non-empty Rooms group must have at least one Roof child. This is the
        ///     backstop that turns a silently roofless regeneration into a failed report line.
        /// </summary>
        private static bool TryCheckRoofPresent(string path, out string reason)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (prefab == null)
            {
                reason = "roof-check-no-prefab";
                return false;
            }

            var rooms = prefab.transform.Find("Rooms");
            var hasRooms = rooms != null && rooms.childCount > 0;
            var roof = prefab.transform.Find("Roof");
            var roofChildren = roof != null ? roof.childCount : 0;
            if (!HouseRegenerationPolicy.IsRoofMissingForRooms(hasRooms, roofChildren))
            {
                reason = null;
                return true;
            }

            reason = "roof-missing rooms=" + (rooms != null ? rooms.childCount : 0)
                     + " roofChildren=" + roofChildren;
            return false;
        }

        private static string FormatReportLine(
            string path, string guidBefore, string guidAfter, string template, int floors, int seed,
            string result) =>
            "path=" + path + " guidBefore=" + guidBefore + " guidAfter=" + guidAfter
            + " template=" + template + " floors=" + floors + " seed=" + seed + " result=" + result;
    }
}
#endif

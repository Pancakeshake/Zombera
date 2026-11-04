// P1/P4 pin-table glue for regenerate: load the table and read the pinned door side. Split from
// the main Regenerate file so the 500-line rule is kept; the gate lives in Regenerate.RunRegeneration.

#if UNITY_EDITOR
using System.IO;
using Zombera.Interiors;
using Zombera.World.City;

namespace Zombera.Editor
{
    public static partial class ModularSingleLevelHouseGeneratorTool
    {
        private static bool TryRequirePinTable(out HousePlacementPinTable pins, out string error)
        {
            pins = HousePlacementPins.Table;
            if (pins == null)
            {
                error = "placement pin table missing or invalid (" + HousePlacementPins.PinAssetPath + ")";
                return false;
            }

            if (pins.Entries.Count < HousePlacementPinTable.ExpectedEntryCount)
            {
                error = "placement pin table has " + pins.Entries.Count + " of "
                        + HousePlacementPinTable.ExpectedEntryCount + " houses";
                return false;
            }

            error = null;
            return true;
        }

        /// <summary>Pinned door side for this house, or -1 when the name has no entry (the gate prevents that).</summary>
        private static float ResolvePinnedDoorYaw(string path)
        {
            var table = HousePlacementPins.Table;
            return table != null && table.TryGet(Path.GetFileNameWithoutExtension(path), out var pin)
                ? pin.DoorYawDegrees
                : -1f;
        }
    }
}
#endif

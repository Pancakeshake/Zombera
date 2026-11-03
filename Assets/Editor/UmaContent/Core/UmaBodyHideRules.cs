#if UNITY_EDITOR
// UmaBodyHideRules.cs
// The Decide table for the body-hide stage. Pure static: a bool, a parsed mask and strings in; an
// action and one report line out. No Unity object appears in the signature, so every row is exercised
// by the offline tests without an editor.

using System;
using System.Text;

namespace Zombera.Editor
{
    /// <summary>What a stage should do with the mask decision.</summary>
    public enum UmaBodyHideAction
    {
        None,
        Apply,
        Fail
    }

    /// <summary>The result of the Decide table: one action and the report line that explains it.</summary>
    public sealed class UmaBodyHideDecision
    {
        public UmaBodyHideDecision(UmaBodyHideAction action, string message)
        {
            Action = action;
            Message = message;
        }

        public UmaBodyHideAction Action { get; }

        public string Message { get; }
    }

    /// <summary>
    ///     The Decide table from the approved design. Pure static: the inputs are a bool, the parsed mask and
    ///     strings, so every row is exercised by the offline tests without a Unity object.
    /// </summary>
    public static class UmaBodyHideRules
    {
        public static UmaBodyHideDecision Decide(
            bool listed,
            UmaBodyHideMask mask,
            bool inItemsHidingTorso,
            string wardrobeSlot,
            string itemName,
            string maskPath)
        {
            if (inItemsHidingTorso && mask != null)
            {
                return new UmaBodyHideDecision(UmaBodyHideAction.Fail,
                    itemName + " is in ItemsHidingTorso and also has a mask file (" + maskPath +
                    "); the whole-slot hide and the per-triangle hide must not both apply.");
            }

            if (listed && mask == null)
            {
                return new UmaBodyHideDecision(UmaBodyHideAction.Fail,
                    itemName + " is listed in BodyHideRequired.txt but its mask file is missing: " + maskPath);
            }

            if (mask == null)
            {
                if (string.Equals(wardrobeSlot, "Chest", StringComparison.OrdinalIgnoreCase))
                {
                    return new UmaBodyHideDecision(UmaBodyHideAction.None,
                        "WARNING " + itemName + " occupies Chest, is not listed in BodyHideRequired.txt and " +
                        "has no mask file (" + maskPath + "); building as today.");
                }

                return new UmaBodyHideDecision(UmaBodyHideAction.None,
                    "skip: " + itemName + " (wardrobe slot " + wardrobeSlot +
                    ") has no mask file; no body hide.");
            }

            if (mask.IsEmpty)
            {
                return new UmaBodyHideDecision(UmaBodyHideAction.Apply,
                    "mask=" + maskPath + " is empty (slots={}); it hides nothing." +
                    (listed ? string.Empty : " The item is not listed in BodyHideRequired.txt."));
            }

            return new UmaBodyHideDecision(UmaBodyHideAction.Apply,
                "mask=" + maskPath + " (" +
                (listed ? "listed in BodyHideRequired.txt" : "NOT listed in BodyHideRequired.txt") +
                ") slots=" + mask.Slots.Count + " (" + SlotNames(mask) + "); applying the per-triangle hide.");
        }

        private static string SlotNames(UmaBodyHideMask mask)
        {
            var builder = new StringBuilder();
            for (var i = 0; i < mask.Slots.Count; i++)
            {
                if (i > 0)
                    builder.Append(',');
                builder.Append(mask.Slots[i].SlotName);
            }

            return builder.ToString();
        }
    }
}
#endif

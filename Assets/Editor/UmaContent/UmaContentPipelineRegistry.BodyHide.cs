#if UNITY_EDITOR
// UmaContentPipelineRegistry.BodyHide.cs
// One read-only accessor for the per-item Torso-hide opt-in that lives in
// UmaContentPipelineRegistry.cs. A partial file keeps the already-long registry from growing, and keeps
// the set's contents unchanged.
//
// The accessor is the stage's only view of ItemsHidingTorso: the set itself stays private, so nothing can
// add an item at runtime.

namespace Zombera.Editor
{
    public static partial class UmaContentPipelineRegistry
    {
        /// <summary>True when the item opted in to hiding the body's Torso region by name.</summary>
        public static bool HidesTorso(string itemName) =>
            !string.IsNullOrEmpty(itemName) && ItemsHidingTorso.Contains(itemName);
    }
}
#endif

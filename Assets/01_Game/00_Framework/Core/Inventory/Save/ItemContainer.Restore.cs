namespace Zombera.Inventory
{
    /// <summary>
    /// Save-only restore hooks for <see cref="ItemContainer"/>. Kept in one partial so the save
    /// layer can mark a restored entry touched without widening the runtime API.
    /// </summary>
    public sealed partial class ItemContainer
    {
        /// <summary>
        /// A container present in the save document is touched by definition. A generation record
        /// or restored items already make it touched; an empty, never-generated entry must still
        /// stay touched so the next save writes it back and it cannot regenerate.
        /// </summary>
        internal void MarkTouchedForRestore()
        {
            if (_generation == null && _version == 0)
            {
                BumpVersion();
            }
        }
    }
}

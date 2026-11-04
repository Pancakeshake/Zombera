namespace Zombera.Vfx
{
    /// <summary>Read-only, allocation-free view of the registered wheel sources.</summary>
    public interface IVfxWheelSourceCollection
    {
        int Count { get; }

        /// <summary>Returns null when <paramref name="index" /> is outside the live range.</summary>
        IVfxWheelSource Get(int index);
    }
}

using System;

namespace Zombera.Vfx
{
    /// <summary>The parts of a long-lived effect the director currently allows.</summary>
    [Flags]
    public enum VfxGrant
    {
        None = 0,
        Visual = 1,
        Light = 2,
        All = Visual | Light
    }
}

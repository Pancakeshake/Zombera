namespace Zombera.Perception
{
    /// <summary>The one active portal provider (null = no portals: every solid hit blocks sight).</summary>
    public static class SightPortalRegistry
    {
        public static ISightPortalSet Current { get; set; }
    }
}

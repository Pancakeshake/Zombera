namespace Zombera.Perception
{
    /// <summary>Answers whether a WORLD point on a sight-blocking surface lies in a sight portal (window / open doorway).</summary>
    public interface ISightPortalSet
    {
        bool TryGetSightPortal(float worldX, float worldY, float worldZ, out float sightTransmission01);
    }
}

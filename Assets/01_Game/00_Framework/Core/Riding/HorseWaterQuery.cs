// Unity-free seam from the horse terrain probe to whatever water query the world has registered.
namespace Zombera.Riding
{
    /// <summary>Depth query the riding bridge supplies; no UnityEngine so the offline tests can link it.</summary>
    public interface IHorseWaterQuery
    {
        /// <summary>Water depth at an XZ point, or zero when no body covers it.</summary>
        float WaterDepthAt(float x, float z);
    }

    /// <summary>
    ///     Process-wide water seam. The water assembly owns the real query and registers a bridge from its
    ///     own assembly, so <c>Zombera.World</c> never needs a direct reference to <c>Zombera.World.Water</c>.
    /// </summary>
    public static class HorseWaterQuery
    {
        private static IHorseWaterQuery _query;

        /// <summary>True when a world has registered a water probe for this session.</summary>
        public static bool HasQuery => _query != null;

        /// <summary>Installs the session's probe; a null clears it.</summary>
        public static void SetQuery(IHorseWaterQuery query)
        {
            _query = query;
        }

        /// <summary>Depth at an XZ point, or zero when no query is registered or it reports no water.</summary>
        public static float WaterDepthAt(float x, float z)
        {
            return _query != null ? _query.WaterDepthAt(x, z) : 0f;
        }
    }
}

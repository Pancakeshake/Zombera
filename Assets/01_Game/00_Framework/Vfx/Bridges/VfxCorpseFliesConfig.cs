using System;

namespace Zombera.Vfx.Bridges
{
    /// <summary>
    ///     Tunables for corpse flies. Serialized on the bridge; the table copies the values when it is constructed,
    ///     so an inspector edit only takes effect on the next enable.
    /// </summary>
    [Serializable]
    public sealed class VfxCorpseFliesConfig
    {
        public float delay = 20f;
        public float radius = 30f;
        public float hysteresis = 10f;
        public int maxLive = 6;
        public float lifetime = 240f;
    }
}

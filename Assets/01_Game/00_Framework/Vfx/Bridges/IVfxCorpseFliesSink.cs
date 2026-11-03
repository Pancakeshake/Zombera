using UnityEngine;

namespace Zombera.Vfx.Bridges
{
    /// <summary>Receives the table's start/stop decisions; the bridge turns them into ambient.flies handles.</summary>
    public interface IVfxCorpseFliesSink
    {
        void Start(int id, Vector3 position);

        void Stop(int id);
    }
}

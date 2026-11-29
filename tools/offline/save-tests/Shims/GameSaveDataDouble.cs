// Stand-in for the real GameSaveData, whose fields pull in most of the game. SaveSystem only
// clones and serializes it, so the shape it needs is metadata plus what SaveMigrationService touches.

using System;
using System.Collections.Generic;

namespace Zombera.Core
{
    [Serializable]
    public sealed class GameSaveData
    {
        public SaveMetadata metadata = new();
        public ProceduralWorldSaveData proceduralWorld = new();
        public HouseOwnershipSaveData houseOwnership = new();
    }

    [Serializable]
    public sealed class ProceduralWorldSaveData
    {
        public WorldStatePayloadSaveData worldState = new();
        public List<ChunkProceduralDeltaSaveData> chunkDeltas = new();
    }

    [Serializable]
    public sealed class WorldStatePayloadSaveData { }

    [Serializable]
    public sealed class ChunkProceduralDeltaSaveData { }
}

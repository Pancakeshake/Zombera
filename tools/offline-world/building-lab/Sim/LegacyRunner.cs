// LegacyRunner.cs — §10 (K1): 158 BuildPiece chunk proxies + 12 player pieces.
using System.Collections.Generic;
using Zombera.Building;

namespace Zombera.BuildingLab.Sim
{
    internal static class LegacyRunner
    {
        public static void Run(LabScenario scenario, LabRunResult result, MetricBag metrics)
        {
            LegacyDef def = scenario.Legacy;
            var objects = new List<LegacySceneObject>(def.ChunkObjects + def.PlayerPieces);
            for (int i = 0; i < def.ChunkObjects; i++)
                objects.Add(new LegacySceneObject("chunk-proxy-" + i, true, false, true));
            for (int i = 0; i < def.PlayerPieces; i++)
                objects.Add(new LegacySceneObject("player-piece-" + i, true, true, false));

            LegacySelectionResult selection = LegacySaveSelection.Select(objects);
            int legacyPlayers = 0;
            int legacyChunks = 0;
            foreach (int index in selection.Legacy)
            {
                LegacySceneObject item = objects[index];
                if (item.HasPlayerStructureMarker && !item.UnderStreamerRoot) legacyPlayers++;
                if (item.UnderStreamerRoot) legacyChunks++;
            }
            int fixedChunks = 0;
            int fixedPlayers = 0;
            foreach (int index in selection.Fixed)
            {
                LegacySceneObject item = objects[index];
                if (item.UnderStreamerRoot) fixedChunks++;
                if (item.HasPlayerStructureMarker && !item.UnderStreamerRoot) fixedPlayers++;
            }

            metrics.Add("k1.documentedBug", "legacy BuildPiece scan also selects streamed chunk proxies");
            metrics.Add("legacy.totalObjects", objects.Count);
            metrics.Add("legacy.count", selection.Legacy.Length);
            metrics.Add("legacy.playerOnly", legacyPlayers);
            metrics.Add("legacy.chunkProxies", legacyChunks);
            metrics.Add("legacy.expectedWithBug", def.ChunkObjects + def.PlayerPieces);
            metrics.Add("fixed.count", selection.Fixed.Length);
            metrics.Add("fixed.playerPieces", fixedPlayers);
            metrics.Add("fixed.streamerRootCount", fixedChunks);
            metrics.Add("fixed.allPlayer", selection.Fixed.Length == def.PlayerPieces && fixedPlayers == def.PlayerPieces);
            metrics.Add("fixed.underStreamerRoots", fixedChunks);
            metrics.Add("scenario.expectedPlayerPieces", def.PlayerPieces);
            metrics.Add("scenario.expectedChunkObjects", def.ChunkObjects);
        }
    }
}

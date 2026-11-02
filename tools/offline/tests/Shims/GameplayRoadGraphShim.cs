// Shim for the passive GameplayRoadGraph container. The container itself is not under test (it is five
// list assignments); PolylineRoadGraphBuilder - the code under test - is linked unchanged from the
// worktree. Linking the real file is impossible offline: it derives from ScriptableObject, whose
// constructor throws without the Unity runtime, and an uninitialised stand-in then compares equal to
// null through UnityEngine.Object.operator==, so PolylineRoadGraphBuilder.PopulateGraph's
// `if (graph == null ...) return;` guard would early-return on every case.
//
// Field names and ReplaceData semantics are copied from:
//   Assets/01_Game/02_World/CityPipeline/Roads/Scripts/GameplayRoadGraph.cs:5-184 and :190-211

using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.Roads
{
    public enum GameplayRoadType
    {
        Highway,
        Arterial,
        Local,
        DirtTrack,
        ServiceRoad,
        Footpath
    }

    public sealed class RoadGraphNode
    {
        public string id = string.Empty;
        public Vector3 position;
    }

    public sealed class RoadGraphSegment
    {
        public string id = string.Empty;
        public string startNodeId = string.Empty;
        public string endNodeId = string.Empty;
        public GameplayRoadType roadType = GameplayRoadType.Local;
        public bool supportsVehicles;
        public int laneCount = 2;
        public float laneWidthMeters = 3f;
        public bool supportsSidewalks;
        public float sidewalkWidthMeters = 1.5f;
        public float widthMeters = 6f;
        public List<Vector3> controlPoints = new();
    }

    public sealed class RoadSpawnPoint
    {
        public string id = string.Empty;
    }

    public sealed class RoadTownConnection
    {
        public string townId = string.Empty;
        public string nodeId = string.Empty;
    }

    public sealed class GameplayRoadGraph
    {
        private List<RoadGraphNode> nodes = new();
        private List<RoadGraphSegment> segments = new();
        private List<RoadSpawnPoint> spawnPoints = new();
        private List<RoadTownConnection> townConnections = new();

        public IReadOnlyList<RoadGraphNode> Nodes => nodes;
        public IReadOnlyList<RoadGraphSegment> Segments => segments;
        public IReadOnlyList<RoadSpawnPoint> SpawnPoints => spawnPoints;
        public IReadOnlyList<RoadTownConnection> TownConnections => townConnections;

        public void ReplaceData(
            List<RoadGraphNode> newNodes,
            List<RoadGraphSegment> newSegments,
            List<RoadSpawnPoint> newSpawnPoints,
            List<RoadTownConnection> newTownConnections)
        {
            nodes = newNodes ?? new List<RoadGraphNode>();
            segments = newSegments ?? new List<RoadGraphSegment>();
            spawnPoints = newSpawnPoints ?? new List<RoadSpawnPoint>();
            townConnections = newTownConnections ?? new List<RoadTownConnection>();
        }
    }
}

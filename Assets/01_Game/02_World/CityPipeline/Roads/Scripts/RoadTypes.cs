using System;
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.Roads
{
    /// <summary>
    ///     Selects which system produces authoritative paved-road polylines for gameplay and EasyRoads.
    /// </summary>
    public enum RoadLayoutSource
    {
        /// <summary>Seed-based world map graph (ring, spokes, city grids) shared by preview and runtime.</summary>
        MathematicalWorldMap = 0,

        /// <summary>Legacy: MapMagic graph Spline Output drives road layout.</summary>
        MapMagicSplinesLegacy = 1
    }

    public enum RoadClass
    {
        Highway,
        Arterial,
        Local
    }

    public enum TownType
    {
        Hamlet,
        Village,
        Town,
        City,
        Industrial,
        Military
    }

    [Serializable]
    public sealed class RoadPolyline
    {
        public int id;
        public RoadClass roadClass;
        public float widthMeters;

        /// <summary>When true, keep extracted XZ on the source spline (no horizontal nudge/smooth).</summary>
        public bool preserveWorldPath;

        /// <summary>When true, EasyRoads uses rounded spline markers (arterial corner arcs).</summary>
        public bool curvedMarkers;

        /// <summary>Local road selected to bridge a river during organic city planning.</summary>
        public bool isOrganicRiverBridge;

        /// <summary>Local road that serves the harbor district along the dry shoreline.</summary>
        public bool isOrganicHarborAccess;

        /// <summary>Short shore access spur kept as a footprint when the terrain bed is too steep.</summary>
        public bool isShoreAccess;

        /// <summary>Unpaved wilderness access with its own road surface.</summary>
        public bool isDirtTrack;

        /// <summary>Narrow paved regional link that shares highway construction and crossing infrastructure.</summary>
        public bool isRegionalConnector;

        /// <summary>WB-FIX 17: over the hard grade but kept because its lots have no other road.</summary>
        public bool isGradeKeptForAccess;

        /// <summary>WB-FIX 17 round 3: an over-cap street kept as a narrow lane for its lots.</summary>
        public bool isStreetGradeLane;

        /// <summary>Lane or service row serving lots, not a street: regional roads never weld to it.</summary>
        public bool isServiceLane;

        /// <summary>Radius of a paved turnaround at the final point, or zero for a normal street.</summary>
        public float turnaroundRadiusMeters;

        public List<Vector2> pointsXZ = new();

        /// <summary>Designed bed heights, aligned with <see cref="pointsXZ" /> when the ground model fills them.</summary>
        public List<float> profileY;

        public Rect BoundsXZ
        {
            get
            {
                if (pointsXZ == null || pointsXZ.Count == 0) return default;
                var min = pointsXZ[0];
                var max = pointsXZ[0];
                for (var i = 1; i < pointsXZ.Count; i++)
                {
                    var p = pointsXZ[i];
                    min = Vector2.Min(min, p);
                    max = Vector2.Max(max, p);
                }

                return Rect.MinMaxRect(min.x, min.y, max.x, max.y);
            }
        }
    }
}

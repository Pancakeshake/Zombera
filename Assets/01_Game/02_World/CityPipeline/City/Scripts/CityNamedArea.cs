using System;
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.City
{
    [Serializable]
    public sealed class CityNamedArea
    {
        public int id;
        public const string HarborClusterName = "Harbor";
        public string displayName = "Residential";
        public string clusterName = string.Empty;
        public int gridX;
        public int gridZ;
        public CityDistrictType districtType = CityDistrictType.Residential;
        public Rect boundsXZ;
        public Vector2 centerXZ;
        public float areaSquareMeters;
        public CityBlockCornerMask roundedCorners = CityBlockCornerMask.None;
        public float arterialCornerRadiusMeters;
        public Vector2[] outlineXZ = Array.Empty<Vector2>();

        internal IReadOnlyList<(Vector2 Start, Vector2 End)> ExteriorStreetEdges { get; set; }
        internal Vector2[] OpenFrontage { get; set; }
        internal float LotSizeScale { get; set; }
        /// <summary>The layout chose the lot scale by ring; the residential densifier must not re-scale it.</summary>
        public bool lotScaleExplicit;
        /// <summary>One row of lots on the street side only; the back edge is open land.</summary>
        public bool frontageOnly;
        /// <summary>P16 R23: arterial points this block's shop strip faces; lots fronting them become shops. Null: none.</summary>
        [NonSerialized] public List<Vector2> highStreetPoints;
        internal bool IsResidentialFrontage { get; set; }
        /// <summary>Block came from the street-first grid and gets perimeter frontage lots.</summary>
        public bool streetFirst;
        /// <summary>A street-first edge block whose open side reaches the river bank.</summary>
        public bool riverfront;
        /// <summary>One lot of a tested suburb piece: its polygon is already the parcel.</summary>
        public bool templateLot;
        /// <summary>Design pad height of the piece, and the real ground the piece is anchored to.</summary>
        public float templatePadZ;
        public float templatePadBaseY;

        /// <summary>City center this block belongs to — commercial blocks open toward it.</summary>
        public Vector2 cityCenterXZ;

        public Vector3 WorldCenter(float groundY)
        {
            return new Vector3(centerXZ.x, groundY, centerXZ.y);
        }

        public bool HasRoundedOutline =>
            roundedCorners != CityBlockCornerMask.None && outlineXZ != null && outlineXZ.Length >= 3;
    }
}

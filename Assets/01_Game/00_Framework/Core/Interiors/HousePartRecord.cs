// Input records for HousePlanExtractor: a flat, Unity-free snapshot of one building hierarchy.
// The editor walker feeds these (one HousePartRecord per GameObject under the building root); the extractor
// never touches a Transform, so the whole mapping is testable offline.

using System.Collections.Generic;
using UnityEngine;

namespace Zombera.Interiors
{
    /// <summary>One GameObject under the building root, with its transform resolved into root-local space.</summary>
    public struct HousePartRecord
    {
        /// <summary>'/'-separated path relative to the building root, e.g. "Walls/External/Wall_L0_03_Door".</summary>
        public string path;

        /// <summary>Position in building-root local space.</summary>
        public Vector3 localPosition;

        /// <summary>Rotation in building-root local space.</summary>
        public Quaternion localRotation;

        /// <summary>True when this GameObject (usually a door leaf child) carries a DoorController.</summary>
        public bool hasDoorController;
    }

    /// <summary>One RoomVolume component, with its bounds resolved into building-root local space.</summary>
    public struct HouseRoomRecord
    {
        public string roomName;
        public int floorIndex;
        public Vector3 boundsMin;
        public Vector3 boundsMax;
    }

    /// <summary>Extraction output: the plan, how many parts could not be classified, and capped diagnostics.</summary>
    public sealed class HousePlanExtractResult
    {
        public HousePlanData plan;
        public int unmatchedParts;
        public List<string> warnings = new();
    }
}

using System;
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.Editor
{
    /// <summary>Off-plan kit settings. Only the two folder fields are read while planning.</summary>
    public sealed class BuildingKitConfig : ScriptableObject
    {
        public string kitFolder = ModularSingleLevelHouseGeneratorTool.DefaultKitFolder;
        public string outputFolder = ModularSingleLevelHouseGeneratorTool.DefaultOutputFolder;
    }

    /// <summary>Off-plan prop catalogue; only used as a reference type here.</summary>
    public sealed class InteriorPropConfig : ScriptableObject
    {
    }

    /// <summary>The Unity window is sliced out; this stand-in exists only for references.</summary>
    public sealed class ModularSingleLevelHouseGeneratorWindow
    {
        public static void ShowWindow() => throw new NotSupportedException(nameof(ShowWindow));
    }

    /// <summary>Off-plan prefab reskinning; throws so a lab run can never take a Unity path.</summary>
    public static class BuildingSkinReskinTool
    {
        public static bool ReskinRoot(GameObject root, Zombera.Data.BuildingSkin skin) =>
            throw new NotSupportedException(nameof(ReskinRoot));
    }
}

namespace Zombera.Data
{
    /// <summary>Off-plan hand-authored room layout. Never loaded by the lab.</summary>
    public sealed class RoomLayoutSet : MonoBehaviour
    {
        public int cellsX = 1;
        public int cellsZ = 1;
    }

    /// <summary>Off-plan floor material configuration; only used as a reference type.</summary>
    public sealed class RoomFloorSkinConfig : ScriptableObject
    {
    }

    /// <summary>Off-plan skin catalogue. Every consuming call throws.</summary>
    public sealed class BuildingSkinTable : ScriptableObject
    {
        public RoomFloorSkinConfig roomFloorSkinConfig;
        public SkinSet fallback;
        public List<ZoneSkinSet> zones = new();

        public SkinSet PickSkin(string zoneName, string condition = "") =>
            throw new NotSupportedException(nameof(PickSkin));
    }

    public sealed class ZoneSkinSet
    {
        public string zoneName;
        public List<SkinSet> defaultSkins = new();
    }

    public sealed class SkinSet
    {
        public string name;
        public float weight = 1f;

        public BuildingSkin BuildBuildingSkin(System.Random rng) =>
            throw new NotSupportedException(nameof(BuildBuildingSkin));
    }

    public sealed class BuildingSkin
    {
        public string Name;
        public Material Default;
        public Material WallExterior;
    }

    /// <summary>Runtime room label type. Only its fields are referenced by the generator model.</summary>
    public sealed class RoomVolume : MonoBehaviour
    {
        public string roomName;
        public int floorIndex;
        public Vector3 boundsMin;
        public Vector3 boundsMax;
    }
}

namespace Zombera.World.City.Editor.Interiors
{
    /// <summary>Off-plan interior editor namespace required by the generator's using directive.</summary>
    internal static class LabInteriorNamespaceMarker
    {
    }
}

// DTOs for the civilian profile sidecar written by UmaCivilianBaker, and for the zombie twin
// sidecar written next to each twin bake (civilian fields + twinOfGuid/bodyId/lookVersion/lookHash).
// Public fields only, so JsonUtility (Unity) and System.Text.Json with IncludeFields map the same
// shapes. Colours are a plain {r,g,b,a} class rather than UnityEngine.Color, so the offline harness
// needs no Unity converter and no Unity shim.

using System;

namespace Zombera.Editor
{
    /// <summary>RGBA colour exactly as the sidecar JSON stores it.</summary>
    [Serializable]
    public sealed class SidecarColor
    {
        public float r;
        public float g;
        public float b;
        public float a = 1f;
    }

    /// <summary>One UMA DNA value, named the way the UMA recipe names it.</summary>
    [Serializable]
    public sealed class SidecarDnaValue
    {
        public string dnaName;
        public float dnaValue;
    }

    /// <summary>A direct recipe pick inside the appearance profile.</summary>
    [Serializable]
    public sealed class SidecarWardrobeSelectionEntry
    {
        public string slotName;
        public string recipeName;
    }

    /// <summary>The profile's wardrobe picks, kept for the human-readable slot/name view.</summary>
    [Serializable]
    public sealed class SidecarWardrobeSelection
    {
        public SidecarWardrobeSelectionEntry[] entries;
    }

    /// <summary>The captured appearance identity. The seed is only a reproduction hint.</summary>
    [Serializable]
    public sealed class CivilianProfileData
    {
        public string raceName;
        public SidecarDnaValue[] bodyValues;
        public SidecarWardrobeSelection wardrobeSelection;
        public SidecarColor skinColor;
        public SidecarColor hairColor;
        public SidecarColor eyeColor;
    }

    /// <summary>
    ///     One worn recipe recorded by ASSET (GUID and project path) as well as by name, which is what
    ///     lets a reader disambiguate two recipes that share a name.
    /// </summary>
    [Serializable]
    public sealed class SidecarWardrobeAsset
    {
        public string slotName;
        public string recipeName;
        public string guid;
        public string path;
    }

    /// <summary>The shape of <c>Civilian_&lt;race&gt;_&lt;seed&gt;.profile.json</c>.</summary>
    [Serializable]
    public class CivilianSidecar
    {
        public string race;
        public int seed;
        public int atlasSize;
        public CivilianProfileData profile;
        public SidecarWardrobeAsset[] wardrobe;
    }

    /// <summary>
    ///     The shape of <c>Zombie_&lt;race&gt;_&lt;seed&gt;.zombie.json</c>: the civilian sidecar flattened
    ///     plus the twin identity and the look that produced it. <c>profile</c> holds the twin's BAKED
    ///     output colours; the civilian's originals are kept in the <c>civilian*Color</c> fields.
    /// </summary>
    [Serializable]
    public sealed class ZombieSidecar : CivilianSidecar
    {
        /// <summary>GUID of the civilian prefab this body is the twin of. Empty for a zombie extra.</summary>
        public string twinOfGuid;

        /// <summary>Catalog id: <c>&lt;race&gt;_&lt;seed&gt;</c>.</summary>
        public string bodyId;

        /// <summary>Version of the look settings that baked the twin.</summary>
        public int lookVersion;

        /// <summary>Hash of the look settings that baked the twin.</summary>
        public string lookHash;

        /// <summary>The civilian's original skin, kept beside the twin's baked output in <c>profile</c>.</summary>
        public SidecarColor civilianSkinColor;

        /// <summary>The civilian's original hair, kept beside the twin's baked output in <c>profile</c>.</summary>
        public SidecarColor civilianHairColor;

        /// <summary>The civilian's original iris, kept beside the twin's baked output in <c>profile</c>.</summary>
        public SidecarColor civilianEyeColor;
    }
}

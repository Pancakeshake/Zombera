using Zombera.Vfx;
using Zombera.Vfx.Runtime;

namespace Zombera.Vfx.Editor
{
    /// <summary>One Vefects Free Fire provider row. Pure data; the builder only loads the named pack prefabs.</summary>
    public readonly struct VefectsFireEntry
    {
        public VefectsFireEntry(string keyId, string name, string nearPrefab, string midPrefab, OverdrawClass overdraw)
        {
            KeyId = keyId;
            Name = name;
            NearPrefab = nearPrefab;
            MidPrefab = midPrefab;
            Overdraw = overdraw;
        }

        public string KeyId { get; }

        public string Name { get; }

        public string NearPrefab { get; }

        public string MidPrefab { get; }

        public OverdrawClass Overdraw { get; }

        public VfxCategory Category => VfxCategory.Fire;

        public bool LongLived => true;

        public string NearPath => VefectsFireCatalog.PackFolder + "/" + NearPrefab + ".prefab";

        public string MidPath => VefectsFireCatalog.PackFolder + "/" + MidPrefab + ".prefab";

        public string DefinitionPath => VefectsFireCatalog.DefinitionRoot + "/" + Name + ".asset";
    }

    /// <summary>The eight fire keys, in provider order. Near is the full pack prefab; Mid is its _Simple LOD.</summary>
    public static class VefectsFireCatalog
    {
        public const string PackFolder = "Assets/Vefects/Free Fire VFX URP/Particles";
        public const string ProviderId = "VefectsFire";
        public const string DefinitionRoot = "Assets/01_Game/00_Framework/Vfx/Generated/Definitions/Fire";
        public const string ProviderPath = "Assets/01_Game/00_Framework/Vfx/Generated/Providers/VefectsFireProvider.asset";

        public static readonly VefectsFireEntry[] All =
        {
            new VefectsFireEntry("fire.small", "FireSmall", "VFX_Fire_01_Small", "VFX_Fire_01_Small_Simple", OverdrawClass.Medium),
            new VefectsFireEntry("fire.medium", "FireMedium", "VFX_Fire_01_Medium", "VFX_Fire_01_Medium_Simple", OverdrawClass.Medium),
            new VefectsFireEntry("fire.big", "FireBig", "VFX_Fire_01_Big", "VFX_Fire_01_Big_Simple", OverdrawClass.Large),
            new VefectsFireEntry("fire.small.smoke", "FireSmallSmoke", "VFX_Fire_01_Small_Smoke", "VFX_Fire_01_Small_Simple", OverdrawClass.Medium),
            new VefectsFireEntry("fire.medium.smoke", "FireMediumSmoke", "VFX_Fire_01_Medium_Smoke", "VFX_Fire_01_Medium_Simple", OverdrawClass.Medium),
            new VefectsFireEntry("fire.big.smoke", "FireBigSmoke", "VFX_Fire_01_Big_Smoke", "VFX_Fire_01_Big_Simple", OverdrawClass.Medium),
            new VefectsFireEntry("fire.floor.01", "FireFloor01", "VFX_Fire_Floor_01", "VFX_Fire_Floor_01_Simple", OverdrawClass.Medium),
            new VefectsFireEntry("fire.floor.02", "FireFloor02", "VFX_Fire_Floor_02", "VFX_Fire_Floor_02_Simple", OverdrawClass.Medium)
        };
    }
}

#if UNITY_EDITOR
using UnityEngine;
#if !LARGE_PROGRAM
using UnityEditor;
#endif

namespace Zombera.Editor
{
    public static partial class ModularSingleLevelHouseGeneratorTool
    {
        /// <summary>The supermarket fixture catalogue: prefab kind, project path and meta GUID.</summary>
        internal static readonly (string Kind, string Path, string Guid)[] SupermarketFixturePrefabs =
        {
            ("Shelf3m_URP Variant",
                "Assets/02_Shared/Prefabs/Props Library/Shelves/Shelf3m_URP Variant.prefab",
                "fd31aa4274dea0c4cbc6f32378f1ac17"),
            ("Shelf1m_URP Variant",
                "Assets/02_Shared/Prefabs/Props Library/Shelves/Shelf1m_URP Variant.prefab",
                "13781609b1ca7494ebaab4bb9fa611bc"),
            ("Refrigerator_093x093x185_White",
                "Assets/02_Shared/Prefabs/Props_Per_Room/Kitchen/Refrigerator_093x093x185_White.prefab",
                "cd4199ccc375bdf448a3657265959402"),
            ("Refrigerator_093x098x185_White",
                "Assets/02_Shared/Prefabs/Props_Per_Room/Kitchen/Refrigerator_093x098x185_White.prefab",
                "e3c9ef38d7f7c5d4aa35baeebff2b03b"),
            ("SM_Desk",
                "Assets/03_ThirdParty/GameReady3D/Post_Apocalyptic_Asset_Pack/Prefabs/SM_Desk.prefab",
                "b7052a38bd42d7b429593bf311e2225c"),
            ("SM_Kiosk Variant Variant",
                "Assets/02_Shared/Prefabs/Props Library/Kiosk/SM_Kiosk Variant Variant.prefab",
                "fa2104cade0465b45b2e4a3bae8b9451"),
            ("Table20",
                "Assets/02_Shared/Prefabs/Props Library/Tables/Table20.prefab",
                "6d93daa4a577dbd45802498b5f3f5322"),
            ("CabinetBase_E01_042x060x092_White",
                "Assets/02_Shared/Prefabs/Props_Per_Room/Kitchen/CabinetBase_E01_042x060x092_White.prefab",
                "fec02892bb3e93843861d4933d9e6abc")
        };

#if !LARGE_PROGRAM
        internal static GameObject SupermarketFixturePrefab(string kind)
        {
            foreach (var entry in SupermarketFixturePrefabs)
                if (entry.Kind == kind)
                    return AssetDatabase.LoadAssetAtPath<GameObject>(entry.Path);
            return null;
        }
#endif
    }
}
#endif

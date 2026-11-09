#if UNITY_EDITOR
using System;
using System.Collections.Generic;

namespace Zombera.Editor
{
    public static partial class ModularSingleLevelHouseGeneratorTool
    {
        /// <summary>Restaurant-only prefab kinds: the live InteriorPropConfig has no entry for them.</summary>
        internal static readonly Dictionary<string, RetailPrefab> RestaurantPrefabs =
            new(StringComparer.Ordinal)
            {
                ["SM_Bench"] = new("SM_Bench", "SM_Bench",
                    "Assets/03_ThirdParty/GameReady3D/Post_Apocalyptic_Asset_Pack/Prefabs/SM_Bench.prefab",
                    "069d33320e4bfbe48992cf1f7c87ba46", 0.4f, 0.4f, 0f),
                ["Table20"] = new("Table20", "Table20",
                    "Assets/02_Shared/Prefabs/Props Library/Tables/Table20.prefab",
                    "6d93daa4a577dbd45802498b5f3f5322", 0.4f, 0.4f, 0f),
                ["Table24"] = new("Table24", "Table24",
                    "Assets/02_Shared/Prefabs/Props Library/Tables/Table24.prefab",
                    "c2079f25333fe0d44b008ca90a24a104", 0.4f, 0.4f, 0f),
                ["Table25"] = new("Table25", "Table25",
                    "Assets/02_Shared/Prefabs/Props Library/Tables/Table25.prefab",
                    "ba60f91ad5f1a8a40a8c2f9f86e485b8", 0.4f, 0.4f, 0f),
                ["Table11 Variant"] = new("Table11 Variant", "Table11 Variant",
                    "Assets/02_Shared/Prefabs/Props_Per_Room/Dining/Table11 Variant.prefab",
                    "ff95bb2aac1040d4dbbaf1cf9619916e", 0.4f, 0.4f, 0f),
                ["SM_Desk"] = new("SM_Desk", "SM_Desk",
                    "Assets/03_ThirdParty/GameReady3D/Post_Apocalyptic_Asset_Pack/Prefabs/SM_Desk.prefab",
                    "b7052a38bd42d7b429593bf311e2225c", 0.4f, 0.4f, 0f),
                ["SM_Bench01 Variant Variant"] = new("SM_Bench01 Variant Variant",
                    "SM_Bench01 Variant Variant",
                    "Assets/02_Shared/Prefabs/Props Library/Benches/Broken/SM_Bench01 Variant Variant.prefab",
                    "9ebae7b08be96864795a2b15b2405a23", 0.4f, 0.4f, 0f),
                ["CabinetBase_E01_042x060x092_White"] = new("CabinetBase_E01_042x060x092_White",
                    "CabinetBase_E01_042x060x092_White",
                    "Assets/02_Shared/Prefabs/Props_Per_Room/Kitchen/CabinetBase_E01_042x060x092_White.prefab",
                    "fec02892bb3e93843861d4933d9e6abc", 0.4f, 0.4f, 0f),
                ["KitchenOven_066x047x070_White"] = new("KitchenOven_066x047x070_White",
                    "KitchenOven_066x047x070_White",
                    "Assets/02_Shared/Prefabs/Props_Per_Room/Kitchen/KitchenOven_066x047x070_White.prefab",
                    "6670c5f1a52137a4a9ec1f951daa7b92", 0.4f, 0.4f, 0f),
                ["CabinetBase_E03_042x060x092_White"] = new("CabinetBase_E03_042x060x092_White",
                    "CabinetBase_E03_042x060x092_White",
                    "Assets/02_Shared/Prefabs/Props_Per_Room/Kitchen/CabinetBase_E03_042x060x092_White.prefab",
                    "7aa8fe0923ae50a479438ac383c8b99a", 0.4f, 0.4f, 0f),
                ["CabinetBase_E04_042x060x092_White"] = new("CabinetBase_E04_042x060x092_White",
                    "CabinetBase_E04_042x060x092_White",
                    "Assets/02_Shared/Prefabs/Props_Per_Room/Kitchen/CabinetBase_E04_042x060x092_White.prefab",
                    "a7a5b0821d065b24c80ea4f0269be552", 0.4f, 0.4f, 0f),
                ["CabinetBase_ECorner01_078x078x092_White"] = new(
                    "CabinetBase_ECorner01_078x078x092_White", "CabinetBase_ECorner01_078x078x092_White",
                    "Assets/02_Shared/Prefabs/Props_Per_Room/Kitchen/CabinetBase_ECorner01_078x078x092_White.prefab",
                    "1dab43d512453564187e35ad455f1628", 0.4f, 0.4f, 0f),
                ["CabinetBase_E02_042x060x092_White"] = new("CabinetBase_E02_042x060x092_White",
                    "CabinetBase_E02_042x060x092_White",
                    "Assets/02_Shared/Prefabs/Props_Per_Room/Kitchen/CabinetBase_E02_042x060x092_White.prefab",
                    "11bea080fddb90540a28e27fa687c49c", 0.4f, 0.4f, 0f),
                ["Shelf3m_URP Variant"] = new("Shelf3m_URP Variant", "Shelf3m_URP Variant",
                    "Assets/02_Shared/Prefabs/Props Library/Shelves/Shelf3m_URP Variant.prefab",
                    "fd31aa4274dea0c4cbc6f32378f1ac17", 0.4f, 0.4f, 0f),
                ["SM_Bar_Stool"] = new("SM_Bar_Stool", "SM_Bar_Stool",
                    "Assets/03_ThirdParty/GameReady3D/Post_Apocalyptic_Asset_Pack/Prefabs/SM_Bar_Stool.prefab",
                    "3667eca4922f56d43982f075993e9580", 0.4f, 0.4f, 0f),
                ["SM_Chair_A Variant"] = new("SM_Chair_A Variant", "SM_Chair_A Variant",
                    "Assets/02_Shared/Prefabs/Props Library/Chair/SM_Chair_A Variant.prefab",
                    "4a17aa9dd26593a48a4b4da286cfc5b3", 0.4f, 0.4f, 0f),
                ["Shelf1m_URP Variant"] = new("Shelf1m_URP Variant", "Shelf1m_URP Variant",
                    "Assets/02_Shared/Prefabs/Props Library/Shelves/Shelf1m_URP Variant.prefab",
                    "13781609b1ca7494ebaab4bb9fa611bc", 0.4f, 0.4f, 0f),
                ["Sink_094x045x113_Black"] = new("Sink_094x045x113_Black", "Sink_094x045x113_Black",
                    "Assets/02_Shared/Prefabs/Props_Per_Room/Kitchen/Sink_094x045x113_Black.prefab",
                    "e0c25afe0995fdb49a4176c21ee41397", 0.4f, 0.4f, 0f),
                ["Locker01Closed_URP Variant"] = new("Locker01Closed_URP Variant",
                    "Locker01Closed_URP Variant",
                    "Assets/02_Shared/Prefabs/Props Library/Lockers/Locker01Closed_URP Variant.prefab",
                    "5c1a59b70711f89419f30d16cae660d7", 0.4f, 0.4f, 0f),
                ["Table43"] = new("Table43", "Table43",
                    "Assets/02_Shared/Prefabs/Props Library/Tables/Table43.prefab",
                    "d42f7afbade538c46a9fefe6d134f5d1", 0.4f, 0.4f, 0f)
            };
    }
}
#endif

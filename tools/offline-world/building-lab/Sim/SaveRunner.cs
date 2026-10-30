// SaveRunner.cs — §6: 3 tiles / 20 structures / fortifications / 2 bases, binary round-trip + rejection.
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using Zombera.Building;

namespace Zombera.BuildingLab.Sim
{
    internal static class SaveRunner
    {
        private static readonly string[][] TileDefs =
        {
            new[] { "wall", "foundation", "workbench", "storage_crate", "spike_trap", "door_barricade", "wall_plate" },
            new[] { "wall", "wall", "floor", "campfire", "storage_shelf", "window_boards", "gate_small" },
            new[] { "foundation", "workbench", "wall", "forge", "barricade_planks", "barricade_sandbag" }
        };

        public static void Run(LabScenario scenario, LabRunResult result, MetricBag metrics)
        {
            StructureTileStore store = BuildStore(out int structures, out int fortifications, out int bases);
            byte[] first = store.Serialize();
            StructureTileStore loaded = StructureTileStore.Deserialize(first);
            byte[] second = loaded.Serialize();
            bool identical = BytesEqual(first, second);

            byte[] corrupt = (byte[])first.Clone();
            BinaryPrimitives.WriteInt32LittleEndian(corrupt.AsSpan(4, 4), 99);
            bool rejected = false;
            string rejection = "";
            try
            {
                StructureTileStore.Deserialize(corrupt);
            }
            catch (InvalidDataException exception)
            {
                rejected = true;
                rejection = exception.Message;
            }

            metrics.Add("save.tileCount", store.Count);
            metrics.Add("save.structureCount", structures);
            metrics.Add("save.fortificationCount", fortifications);
            metrics.Add("save.baseCount", bases);
            metrics.Add("save.roundtripBytes", first.Length);
            metrics.Add("save.roundtripIdentical", identical);
            metrics.Add("save.reloadedStructureCount", CountStructures(loaded));
            metrics.Add("save.reloadedTileCount", loaded.Count);
            metrics.Add("save.corruptVersionRejected", rejected);
            metrics.Add("save.corruptVersion", 99);
            metrics.Add("save.corruptMessage", rejection);
            metrics.Add("save.storeMagic", StructureTileStore.StoreMagic);
            metrics.Add("save.formatVersion", StructureTileRecord.CurrentFormatVersion);

            for (int x = 0; x < 2; x++)
            {
                for (int z = 0; z < 2; z++)
                {
                    int count = 0;
                    if (store.TryGet(x, z, out StructureTileRecord tile)) count = tile.Structures.Count;
                    metrics.Add("save.tile." + x + "_" + z + ".structures", count);
                }
            }
        }

        private static StructureTileStore BuildStore(out int structures, out int fortifications, out int bases)
        {
            var store = new StructureTileStore();
            var claims = new BaseClaims();
            claims.TryClaim(new StructureId(90), new Vec3(10f, 5f, 10f), out BaseClaim first);
            claims.TryClaim(new StructureId(91), new Vec3(55f, 5f, 40f), out BaseClaim second);
            bases = claims.Count;

            int structureId = 0;
            for (int tileX = 0; tileX < 2; tileX++)
            {
                for (int tileZ = 0; tileZ < 2; tileZ++)
                {
                    if (tileX == 1 && tileZ == 1) continue;
                    var tile = new StructureTileRecord(tileX, tileZ, 59);
                    string[] defs = TileDefs[tileX * 2 + tileZ];
                    for (int i = 0; i < defs.Length; i++)
                    {
                        structureId++;
                        BuildPieceDef def = BuildCatalog.Get(defs[i]);
                        int tier = def.MaxTier >= def.MinTier + 1 ? def.MinTier + 1 : def.MinTier;
                        tile.Structures.Add(MakeRecord(structureId, def, tier, tileX, tileZ, i, claims));
                    }
                    store.Add(tile);
                }
            }
            structures = structureId;

            fortifications = 0;
            int[] tileXs = { 0, 0, 0, 1, 1, 1 };
            int[] tileZs = { 0, 0, 0, 0, 0, 0 };
            OpeningKind[] kinds = { OpeningKind.Door, OpeningKind.Window, OpeningKind.WallSegment,
                OpeningKind.Door, OpeningKind.Window, OpeningKind.WallSegment };
            for (int i = 0; i < kinds.Length; i++)
            {
                store.TryGet(tileXs[i], tileZs[i], out StructureTileRecord tile);
                tile.Fortifications.Add(new FortificationRecord(
                    "house-" + (i + 1), kinds[i], i, new StructureId(200 + i), (byte)(1 + (i % 3)), 90f + i));
                fortifications++;
            }
            return store;
        }

        private static StructureRecord MakeRecord(int id, BuildPieceDef def, int tier, int tileX, int tileZ,
            int index, BaseClaims claims)
        {
            var pos = new Vec3(tileX * 100f + index * 3f, 12f + index, tileZ * 100f + index * 3f);
            StructureState state = index == 3 ? StructureState.Building : StructureState.Complete;
            if (index == 5) state = StructureState.Broken;
            float progress = state == StructureState.Complete ? 1f : 0.4f;
            bool consumed = state != StructureState.Building;
            ItemCost[] reserved = consumed ? Array.Empty<ItemCost>() : def.CostAt(tier);
            BaseId? baseId = claims.FindBaseAt(pos);
            if (baseId.HasValue && baseId.Value.IsNone) baseId = null;
            string container = def.ContainerTypeId != null ? "bld:" + id : null;
            string station = def.StationTypeId != null ? "stn:" + id : null;
            bool opened = def.Id == "gate_small";

            return new StructureRecord(new StructureId(id), def.Id, (byte)tier, pos, index * 15f,
                def.MaxHpAt(tier) * (state == StructureState.Broken ? 0f : 0.75f), state, progress, consumed,
                reserved, container, station, baseId, opened);
        }

        private static int CountStructures(StructureTileStore store)
        {
            int count = 0;
            StructureTileRecord[] tiles = store.GetTiles();
            for (int i = 0; i < tiles.Length; i++) count += tiles[i].Structures.Count;
            return count;
        }

        private static bool BytesEqual(byte[] a, byte[] b)
        {
            if (a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++)
            {
                if (a[i] != b[i]) return false;
            }
            return true;
        }
    }
}

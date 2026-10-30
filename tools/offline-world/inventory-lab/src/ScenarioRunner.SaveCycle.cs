using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Zombera.Inventory;

namespace Zombera.InventoryLab
{
    internal static partial class ScenarioRunner
    {
        private const int SaveCycleContainers = 50;
        private const int SaveCycleTouched = 20;

        private static ScenarioResult Run9(LabData data, int[] seeds)
        {
            var inspected = 0;
            var restored = 0;
            var regenerated = 0;
            var touched = 0;
            var untouched = 0;
            for (var s = 0; s < seeds.Length; s++)
            {
                var seed = (uint)seeds[s];
                inspected += SaveCycleContainers;
                var failure = RunSaveCycleSeed(
                    data,
                    seed,
                    ref restored,
                    ref regenerated,
                    ref touched,
                    ref untouched);
                if (failure != null)
                {
                    return Fail("S9", "Save cycle", "touched restore byte-identically; untouched regenerate identically",
                        failure);
                }
            }

            return Pass("S9", "Save cycle", "touched restore byte-identically; untouched regenerate identically",
                "containers=" + inspected + ", touched=" + touched + ", untouched=" + untouched +
                ", restored=" + restored + "/" + touched + ", regenerated=" + regenerated + "/" + untouched);
        }

        private static string RunSaveCycleSeed(
            LabData data,
            uint seed,
            ref int restored,
            ref int regenerated,
            ref int touched,
            ref int untouched)
        {
            var ids = new ItemInstanceIdAllocator();
            var sourceRegistry = new ContainerRegistry();
            var records = new List<ContainerRecord>();
            var sources = new List<LabContainer>();
            for (var i = 0; i < SaveCycleContainers; i++)
            {
                var fixture = CreateSaveContainer(data, seed, i, ids);
                sourceRegistry.Register(fixture.Record);
                records.Add(fixture.Record);
                sources.Add(fixture);
            }

            TouchContainers(sources, data);
            var save = InventorySaveRestore.Capture(ids, records, null);
            touched += SaveCycleTouched;
            untouched += SaveCycleContainers - SaveCycleTouched;
            if (save.containers.Length != SaveCycleTouched)
            {
                return "seed " + seed + " wrote " + save.containers.Length + " containers, expected " +
                       SaveCycleTouched;
            }

            var restoreIds = new ItemInstanceIdAllocator();
            var targetRegistry = new ContainerRegistry();
            var targets = new List<LabContainer>();
            for (var i = 0; i < SaveCycleContainers; i++)
            {
                var fixture = CreateSaveContainer(data, seed, i, restoreIds);
                targetRegistry.Register(fixture.Record);
                targets.Add(fixture);
            }

            var context = new InventoryRestoreContext(data.Catalog, restoreIds, targetRegistry);
            var applied = InventorySaveRestore.Apply(save, context);
            if (context.SkippedItems != 0 || applied != CountItems(save))
            {
                return "seed " + seed + " restore mismatch: applied=" + applied +
                       ", expected=" + CountItems(save) + ", skipped=" + context.SkippedItems;
            }

            var failure = CompareTouched(sources, targets, ref restored);
            if (failure != null)
            {
                return "seed " + seed + " " + failure;
            }

            failure = CompareUntouched(sources, targets, data, ref regenerated);
            if (failure != null)
            {
                return "seed " + seed + " " + failure;
            }

            return null;
        }

        private static LabContainer CreateSaveContainer(
            LabData data,
            uint seed,
            int index,
            ItemInstanceIdAllocator ids)
        {
            var kind = SaveKindFor(index);
            var id = "s9:" + seed + ":" + index;
            return LabFixtures.Create(
                data,
                id,
                kind,
                SaveOwnerFor(seed, index),
                seed,
                new WorldPoint(index * 3f, 0f, seed),
                RoomFor(kind),
                "Save",
                "lab",
                0,
                ids);
        }

        private static void TouchContainers(List<LabContainer> sources, LabData data)
        {
            for (var i = 0; i < SaveCycleTouched; i++)
            {
                var fixture = sources[i];
                LabFixtures.Generate(fixture, data, OutbreakStage.Outbreak, 1);
                if (i % 4 == 3)
                {
                    fixture.Container.RemoveAll(null);
                    continue;
                }

                var key = new ItemStackKey("mat_nails", (byte)ItemQuality.Common, 0L);
                fixture.Container.TryAdd(in key, 1 + (i % 3));
            }
        }

        private static string CompareTouched(
            List<LabContainer> sources,
            List<LabContainer> targets,
            ref int restored)
        {
            for (var i = 0; i < SaveCycleTouched; i++)
            {
                var source = sources[i];
                var target = targets[i];
                if (!target.Container.Touched)
                {
                    return "touched " + source.Record.ContainerId + " restored as untouched";
                }

                if (FullSignature(source.Container) != FullSignature(target.Container))
                {
                    return "contents differ for " + source.Record.ContainerId;
                }

                if (!SameGeneration(source.Container.Generation, target.Container.Generation))
                {
                    return "generation differs for " + source.Record.ContainerId;
                }

                if (source.Record.Owner != target.Record.Owner)
                {
                    return "owner differs for " + source.Record.ContainerId;
                }

                restored++;
            }

            return null;
        }

        private static string CompareUntouched(
            List<LabContainer> sources,
            List<LabContainer> targets,
            LabData data,
            ref int regenerated)
        {
            for (var i = SaveCycleTouched; i < SaveCycleContainers; i++)
            {
                var source = sources[i];
                var target = targets[i];
                if (target.Container.Touched || target.Container.Generation != null)
                {
                    return "untouched " + source.Record.ContainerId + " came back with state";
                }

                var sourceRecord = LabFixtures.Generate(source, data, OutbreakStage.Outbreak, 1);
                var targetRecord = LabFixtures.Generate(target, data, OutbreakStage.Outbreak, 1);
                if (!SameGeneration(sourceRecord, targetRecord))
                {
                    return "regenerated record differs for " + source.Record.ContainerId;
                }

                if (ContentSignature(source.Container) != ContentSignature(target.Container))
                {
                    return "regenerated contents differ for " + source.Record.ContainerId;
                }

                regenerated++;
            }

            return null;
        }

        private static int CountItems(InventorySaveDataV2 save)
        {
            var total = 0;
            for (var i = 0; i < save.containers.Length; i++)
            {
                var items = save.containers[i].items;
                if (items != null)
                {
                    total += items.Length;
                }
            }

            return total;
        }

        private static ContainerKind SaveKindFor(int index)
        {
            switch (index % 5)
            {
                case 0:
                    return ContainerKind.Crate;
                case 1:
                    return ContainerKind.Wardrobe;
                case 2:
                    return ContainerKind.Fridge;
                case 3:
                    return ContainerKind.Corpse;
                default:
                    return ContainerKind.Bulk;
            }
        }

        private static ItemOwner SaveOwnerFor(uint seed, int index)
        {
            return index % 2 == 0
                ? ItemOwner.None
                : ItemOwner.Household("house-s9-" + seed + "-" + index);
        }

        private static bool SameGeneration(
            ContainerGenerationRecord left,
            ContainerGenerationRecord right)
        {
            if (left == null || right == null)
            {
                return ReferenceEquals(left, right);
            }

            if (left.ContainerId != right.ContainerId)
            {
                return false;
            }

            if (left.Seed != right.Seed)
            {
                return false;
            }

            if (left.Stage != right.Stage)
            {
                return false;
            }

            if (left.WealthTier != right.WealthTier)
            {
                return false;
            }

            if (left.TableId != right.TableId)
            {
                return false;
            }

            return left.TableVersion == right.TableVersion;
        }

        private static string FullSignature(ItemContainer container)
        {
            var builder = new StringBuilder();
            for (var i = 0; i < container.Contents.Count; i++)
            {
                if (i > 0)
                {
                    builder.Append('|');
                }

                AppendItem(builder, container.Contents[i], true);
            }

            return builder.ToString();
        }

        private static string ContentSignature(ItemContainer container)
        {
            var builder = new StringBuilder();
            for (var i = 0; i < container.Contents.Count; i++)
            {
                if (i > 0)
                {
                    builder.Append('|');
                }

                AppendItem(builder, container.Contents[i], false);
            }

            return builder.ToString();
        }

        private static void AppendItem(StringBuilder builder, ItemInstance item, bool withId)
        {
            if (withId)
            {
                builder.Append(item.InstanceId).Append(':');
            }

            builder.Append(item.DefId).Append(':')
                .Append(item.Quantity).Append(':')
                .Append((byte)item.Quality).Append(':')
                .Append(Exact(item.Condition)).Append(':')
                .Append(Exact(item.MaxCondition)).Append(':')
                .Append(item.LoadedRounds).Append(':')
                .Append(item.StolenFromOwnerKey).Append(':')
                .Append((int)item.Flags);
        }

        private static string Exact(float value)
        {
            return value.ToString("R", CultureInfo.InvariantCulture);
        }
    }
}

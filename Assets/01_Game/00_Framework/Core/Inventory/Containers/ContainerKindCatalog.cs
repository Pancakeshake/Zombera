using System;
using System.Collections.Generic;

namespace Zombera.Inventory
{
    public sealed class ContainerKindCatalog
    {
        private static readonly string[] _noTags = Array.Empty<string>();
        private static readonly string[] _bulkTags = { "bulk" };

        private readonly Dictionary<ContainerKind, ContainerKindDef> _defs =
            new Dictionary<ContainerKind, ContainerKindDef>();
        private readonly List<ContainerKindDef> _all = new List<ContainerKindDef>();

        public ContainerKindCatalog(IEnumerable<ContainerKindDef> defs)
        {
            if (defs == null)
            {
                return;
            }

            foreach (var def in defs)
            {
                Add(def);
            }
        }

        public IReadOnlyList<ContainerKindDef> All { get { return _all; } }

        public bool TryGet(ContainerKind kind, out ContainerKindDef def)
        {
            return _defs.TryGetValue(kind, out def);
        }

        public ContainerKindDef Get(ContainerKind kind)
        {
            if (_defs.TryGetValue(kind, out var def))
            {
                return def;
            }

            throw new KeyNotFoundException("Unknown container kind: " + kind);
        }

        public IReadOnlyList<string> Validate()
        {
            var problems = new List<string>();
            foreach (var def in _all)
            {
                AddProblems(def, problems);
            }

            if (!_defs.ContainsKey(ContainerKind.None))
            {
                problems.Add("Container kind table has no None fallback.");
            }

            return problems;
        }

        public static ContainerKindCatalog CreateDefault()
        {
            return new ContainerKindCatalog(new[]
            {
                Def(ContainerKind.None, 0f, 1f, 0f, string.Empty, _noTags),
                Def(ContainerKind.Fridge, 320f, 2.5f, 2.0f, "fridge_food", _noTags),
                Def(ContainerKind.Freezer, 200f, 3.0f, 2.0f, "freezer_food", _noTags),
                Def(ContainerKind.KitchenCupboard, 150f, 2.0f, 2.0f, "cupboard_kitchen", _noTags),
                Def(ContainerKind.Pantry, 400f, 3.0f, 2.0f, "pantry_dry", _noTags),
                Def(ContainerKind.Wardrobe, 500f, 3.5f, 2.0f, "wardrobe_clothes", _noTags),
                Def(ContainerKind.Dresser, 180f, 2.0f, 2.0f, "dresser_clothes", _noTags),
                Def(ContainerKind.Desk, 120f, 2.5f, 2.0f, "desk_office", _noTags),
                Def(ContainerKind.BathroomCabinet, 60f, 1.5f, 1.5f, "bathroom_misc", _noTags),
                Def(ContainerKind.MedicineCabinet, 40f, 2.0f, 1.5f, "medical_cabinet", _noTags),
                Def(ContainerKind.Bookshelf, 120f, 3.0f, 2.0f, "bookshelf_misc", _noTags),
                Def(ContainerKind.Toolbox, 40f, 2.0f, 2.0f, "tools_small", _noTags),
                Def(ContainerKind.Workbench, 150f, 3.0f, 3.0f, "workbench_tools", _noTags),
                Def(ContainerKind.Crate, 300f, 4.0f, 4.0f, "crate_general", _noTags),
                Def(ContainerKind.Locker, 250f, 4.0f, 4.5f, "locker_personal", _noTags),
                Def(ContainerKind.Safe, 40f, 6.0f, 3.0f, "safe_valuables", _noTags),
                Def(ContainerKind.Trash, 80f, 1.0f, 2.0f, "trash_junk", _noTags),
                Def(ContainerKind.Stash, 200f, 3.0f, 2.5f, "stash_general", _noTags),
                Def(ContainerKind.Corpse, 120f, 2.0f, 2.0f, "corpse_body", _noTags),
                Def(ContainerKind.Evidence, 200f, 4.0f, 3.5f, "evidence_seized", _noTags),
                Def(ContainerKind.Bulk, 2000f, 5.0f, 5.0f, "bulk_material", _bulkTags)
            });
        }

        private void Add(ContainerKindDef def)
        {
            if (def == null)
            {
                throw new ArgumentNullException(nameof(def));
            }

            if (_defs.ContainsKey(def.Kind))
            {
                throw new InvalidOperationException("Duplicate container kind: " + def.Kind);
            }

            _defs.Add(def.Kind, def);
            _all.Add(def);
        }

        private static ContainerKindDef Def(
            ContainerKind kind,
            float volumeL,
            float searchSeconds,
            float noiseRadius,
            string table,
            string[] filters)
        {
            return new ContainerKindDef(kind, volumeL, searchSeconds, noiseRadius, table, filters);
        }

        private static void AddProblems(ContainerKindDef def, List<string> problems)
        {
            if (def.VolumeL < 0f)
            {
                problems.Add("Container kind " + def.Kind + " has negative volume.");
            }

            if (def.BaseSearchSeconds <= 0f)
            {
                problems.Add("Container kind " + def.Kind + " has non-positive search time.");
            }

            if (def.NoiseRadiusM < 0f)
            {
                problems.Add("Container kind " + def.Kind + " has negative noise radius.");
            }
        }
    }
}

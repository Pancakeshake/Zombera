// Salvage keys (PLAN.md §11): defId first, else item tag, else house-prop role. Pure data.
using System;
using System.Collections.Generic;

namespace Zombera.Crafting
{
    public struct SalvageLine
    {
        public string OutputDefId;
        public int Min;
        public int Max;

        public static SalvageLine Create(string outputDefId, int min, int max)
        {
            return new SalvageLine { OutputDefId = outputDefId, Min = min, Max = max };
        }
    }

    public enum SalvageSourceKind
    {
        None,
        DefId,
        Tag,
        Role
    }

    public sealed partial class SalvageTable
    {
        private readonly Dictionary<string, List<SalvageLine>> _byDefId =
            new Dictionary<string, List<SalvageLine>>(StringComparer.Ordinal);

        private readonly Dictionary<string, List<SalvageLine>> _byTag =
            new Dictionary<string, List<SalvageLine>>(StringComparer.Ordinal);

        private readonly Dictionary<string, List<SalvageLine>> _byRole =
            new Dictionary<string, List<SalvageLine>>(StringComparer.Ordinal);

        public int DefEntryCount
        {
            get { return _byDefId.Count; }
        }

        public int TagEntryCount
        {
            get { return _byTag.Count; }
        }

        public int RoleEntryCount
        {
            get { return _byRole.Count; }
        }

        /// <summary>Sorted defId keys, for the C5 salvage list; the caller owns the buffer.</summary>
        public int CopyDefKeys(List<string> into)
        {
            if (into == null)
            {
                return 0;
            }

            into.Clear();
            foreach (var key in _byDefId.Keys)
            {
                into.Add(key);
            }

            return into.Count;
        }

        public void AddDef(string defId, params SalvageLine[] lines)
        {
            Add(_byDefId, defId, lines);
        }

        public void AddTag(string tag, params SalvageLine[] lines)
        {
            Add(_byTag, tag, lines);
        }

        public void AddRole(string role, params SalvageLine[] lines)
        {
            Add(_byRole, role, lines);
        }

        public bool TryGetDef(string defId, out List<SalvageLine> lines)
        {
            return Lookup(_byDefId, defId, out lines);
        }

        public bool TryGetTag(string tag, out List<SalvageLine> lines)
        {
            return Lookup(_byTag, tag, out lines);
        }

        public bool TryGetRole(string role, out List<SalvageLine> lines)
        {
            return Lookup(_byRole, role, out lines);
        }

        /// <summary>Resolves defId -> tag -> prop role, reporting which key matched.</summary>
        public bool TryResolve(
            string defId,
            IReadOnlyList<string> tags,
            string propRole,
            out SalvageSourceKind kind,
            out List<SalvageLine> lines)
        {
            if (Lookup(_byDefId, defId, out lines))
            {
                kind = SalvageSourceKind.DefId;
                return true;
            }

            if (tags != null)
            {
                for (var i = 0; i < tags.Count; i++)
                {
                    if (Lookup(_byTag, tags[i], out lines))
                    {
                        kind = SalvageSourceKind.Tag;
                        return true;
                    }
                }
            }

            if (Lookup(_byRole, propRole, out lines))
            {
                kind = SalvageSourceKind.Role;
                return true;
            }

            kind = SalvageSourceKind.None;
            lines = null;
            return false;
        }

        private static void Add(
            Dictionary<string, List<SalvageLine>> table,
            string key,
            SalvageLine[] lines)
        {
            if (string.IsNullOrEmpty(key))
            {
                return;
            }

            table[key] = lines == null
                ? new List<SalvageLine>()
                : new List<SalvageLine>(lines);
        }

        private static bool Lookup(
            Dictionary<string, List<SalvageLine>> table,
            string key,
            out List<SalvageLine> lines)
        {
            if (!string.IsNullOrEmpty(key) && table.TryGetValue(key, out lines))
            {
                return true;
            }

            lines = null;
            return false;
        }
    }
}

// butchery.json: carcass id to any number of outputs, parsed through SocialJson with bad rows reported.
// The old meat/hide pair is still accepted and becomes two ordinary outputs.
using System;
using System.Collections.Generic;
using Zombera.Social;

namespace Zombera.Farming
{
    public readonly struct ButcheryOutput
    {
        public ButcheryOutput(string itemId, int qty)
        {
            ItemId = itemId ?? string.Empty;
            Qty = qty;
        }

        public string ItemId { get; }

        public int Qty { get; }
    }

    public sealed class ButcheryRow
    {
        private readonly ButcheryOutput[] _outputs;

        public ButcheryRow(string carcassItemId, ButcheryOutput[] outputs)
        {
            CarcassItemId = carcassItemId ?? string.Empty;
            _outputs = outputs ?? Array.Empty<ButcheryOutput>();
        }

        public string CarcassItemId { get; }

        public IReadOnlyList<ButcheryOutput> Outputs
        {
            get { return _outputs; }
        }

        public int Count
        {
            get { return _outputs.Length; }
        }
    }

    public sealed class ButcheryTable
    {
        private readonly List<ButcheryRow> _all = new List<ButcheryRow>();
        private readonly Dictionary<string, ButcheryRow> _byId = new Dictionary<string, ButcheryRow>(StringComparer.Ordinal);

        public IReadOnlyList<ButcheryRow> All
        {
            get { return _all; }
        }

        public int Count
        {
            get { return _all.Count; }
        }

        public bool TryGet(string id, out ButcheryRow row)
        {
            if (string.IsNullOrEmpty(id))
            {
                row = null;
                return false;
            }

            return _byId.TryGetValue(id, out row);
        }

        public static ButcheryTable Parse(string json, List<string> errors)
        {
            var table = new ButcheryTable();
            var errorList = errors ?? new List<string>();

            SocialJsonValue root;
            string parseError;
            if (!SocialJson.TryParse(json, out root, out parseError))
            {
                errorList.Add("butchery: " + parseError);
                return table;
            }

            var rows = ReadRows(root, errorList);
            if (rows == null)
            {
                return table;
            }

            for (var i = 0; i < rows.Count; i++)
            {
                table.AddRow(rows[i], i, errorList);
            }

            return table;
        }

        private static List<SocialJsonValue> ReadRows(SocialJsonValue root, List<string> errors)
        {
            if (root == null)
            {
                errors.Add("butchery: root is null");
                return null;
            }

            if (root.Kind == SocialJsonKind.Array)
            {
                return root.Items;
            }

            if (root.Kind != SocialJsonKind.Object)
            {
                errors.Add("butchery: root must be an object or array");
                return null;
            }

            var carcasses = root.Get("carcasses");
            if (carcasses == null || carcasses.Kind != SocialJsonKind.Array)
            {
                errors.Add("butchery: missing 'carcasses' array");
                return null;
            }

            return carcasses.Items;
        }

        private void AddRow(SocialJsonValue row, int index, List<string> errors)
        {
            var prefix = "carcasses[" + index + "]: ";
            if (row == null || row.Kind != SocialJsonKind.Object)
            {
                errors.Add(prefix + "must be an object");
                return;
            }

            var carcassItemId = row.GetString("carcassItemId", null);
            if (string.IsNullOrEmpty(carcassItemId))
            {
                errors.Add(prefix + "carcassItemId is required");
                return;
            }

            if (_byId.ContainsKey(carcassItemId))
            {
                errors.Add(prefix + "duplicate carcassItemId '" + carcassItemId + "'");
                return;
            }

            var outputs = ReadOutputs(row, prefix, errors);
            if (outputs == null)
            {
                return;
            }

            var def = new ButcheryRow(carcassItemId, outputs);
            _byId.Add(def.CarcassItemId, def);
            _all.Add(def);
        }

        private static ButcheryOutput[] ReadOutputs(SocialJsonValue row, string prefix, List<string> errors)
        {
            var node = row.Get("outputs");
            if (node != null)
            {
                return ReadOutputArray(node, prefix, errors);
            }

            if (!LooksLikeOldForm(row))
            {
                errors.Add(prefix + "outputs or meatItemId is required");
                return null;
            }

            return ReadOldForm(row, prefix, errors);
        }

        private static bool LooksLikeOldForm(SocialJsonValue row)
        {
            return row.Has("meatItemId") || row.Has("meatQty") || row.Has("hideItemId") || row.Has("hideQty");
        }

        private static ButcheryOutput[] ReadOutputArray(SocialJsonValue node, string prefix, List<string> errors)
        {
            if (node.Kind != SocialJsonKind.Array)
            {
                errors.Add(prefix + "outputs must be an array");
                return null;
            }

            if (node.Items == null || node.Items.Count == 0)
            {
                errors.Add(prefix + "outputs must not be empty");
                return null;
            }

            var outputs = new ButcheryOutput[node.Items.Count];
            for (var i = 0; i < outputs.Length; i++)
            {
                var entry = node.Items[i];
                if (entry == null || entry.Kind != SocialJsonKind.Object)
                {
                    errors.Add(prefix + "outputs[" + i + "]: must be an object");
                    return null;
                }

                var itemId = entry.GetString("itemId", null);
                if (string.IsNullOrEmpty(itemId))
                {
                    errors.Add(prefix + "outputs[" + i + "]: itemId is required");
                    return null;
                }

                if (!TryReadInt(entry, "qty", out var qty) || qty < 1)
                {
                    errors.Add(prefix + "outputs[" + i + "]: qty must be one or greater");
                    return null;
                }

                outputs[i] = new ButcheryOutput(itemId, qty);
            }

            return outputs;
        }

        private static ButcheryOutput[] ReadOldForm(SocialJsonValue row, string prefix, List<string> errors)
        {
            var meatItemId = row.GetString("meatItemId", null);
            if (string.IsNullOrEmpty(meatItemId))
            {
                errors.Add(prefix + "meatItemId is required");
                return null;
            }

            if (!TryReadInt(row, "meatQty", out var meatQty) || meatQty < 0)
            {
                errors.Add(prefix + "meatQty must be zero or greater");
                return null;
            }

            var hideItemId = row.GetString("hideItemId", string.Empty);
            if (!TryReadInt(row, "hideQty", out var hideQty))
            {
                hideQty = 0;
            }

            if (hideQty < 0)
            {
                errors.Add(prefix + "hideQty must be zero or greater");
                return null;
            }

            if (hideQty > 0 && string.IsNullOrEmpty(hideItemId))
            {
                errors.Add(prefix + "hideItemId is required when hideQty is positive");
                return null;
            }

            var outputs = BuildOldOutputs(meatItemId, meatQty, hideItemId, hideQty);
            if (outputs.Length == 0)
            {
                errors.Add(prefix + "outputs must not be empty");
                return null;
            }

            return outputs;
        }

        private static ButcheryOutput[] BuildOldOutputs(string meatItemId, int meatQty, string hideItemId, int hideQty)
        {
            var count = (meatQty > 0 ? 1 : 0) + (hideQty > 0 ? 1 : 0);
            var outputs = new ButcheryOutput[count];
            var index = 0;
            if (meatQty > 0)
            {
                outputs[index] = new ButcheryOutput(meatItemId, meatQty);
                index++;
            }

            if (hideQty > 0)
            {
                outputs[index] = new ButcheryOutput(hideItemId, hideQty);
            }

            return outputs;
        }

        private static bool TryReadInt(SocialJsonValue row, string key, out int value)
        {
            value = 0;
            var node = row.Get(key);
            if (node == null || node.Kind != SocialJsonKind.Number)
            {
                return false;
            }

            value = node.AsInt(0);
            return true;
        }
    }
}

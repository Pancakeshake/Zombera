// Loads tools/offline-crafting/data/item-tags.proposed.json: the PROPOSED defId -> tag map the lab
// uses to resolve tag inputs. Inventory Storage authors the real defs later.
using System;
using System.Collections.Generic;
using Zombera.Crafting;

namespace Zombera.OfflineCrafting.Lab
{
    public sealed class ItemTagInfo
    {
        public string DefId = "";
        public string Kind = "";
        public List<string> Tags = new List<string>();
        public bool HasToolTier;
        public int ToolTier;
        public string Note = "";
    }

    public sealed class ItemTagCatalog
    {
        private readonly Dictionary<string, ItemTagInfo> _byDefId =
            new Dictionary<string, ItemTagInfo>(StringComparer.Ordinal);

        private readonly HashSet<string> _allTags = new HashSet<string>(StringComparer.Ordinal);

        public string Status { get; private set; }
        public string TagNotation { get; private set; }
        public List<ItemTagInfo> Items { get; private set; }
        public List<string> Errors { get; private set; }

        public int Count
        {
            get { return Items.Count; }
        }

        public int TagCount
        {
            get { return _allTags.Count; }
        }

        public static ItemTagCatalog Load(string path)
        {
            var catalog = new ItemTagCatalog
            {
                Status = "",
                TagNotation = "",
                Items = new List<ItemTagInfo>(),
                Errors = new List<string>()
            };

            string text;
            var readErrors = new List<string>();
            var root = JsonAccess.Object(JsonAccess.ParseFile(path, out readErrors, out text));
            catalog.Errors = readErrors;
            if (root == null)
            {
                return catalog;
            }

            catalog.Status = JsonAccess.String(root, "status", "");
            catalog.TagNotation = JsonAccess.String(root, "tagNotation", "");
            var array = JsonAccess.Array(Value(root, "items"));
            if (array == null)
            {
                catalog.Errors.Add("item-tags.proposed.json: missing 'items' array");
                return catalog;
            }

            for (var i = 0; i < array.Count; i++)
            {
                var entry = JsonAccess.Object(array[i]);
                var info = ReadItem(entry, i, catalog.Errors);
                if (info == null)
                {
                    continue;
                }

                if (catalog._byDefId.ContainsKey(info.DefId))
                {
                    catalog.Errors.Add("item-tags.proposed.json: duplicate defId '" + info.DefId + "'");
                    continue;
                }

                catalog._byDefId[info.DefId] = info;
                catalog.Items.Add(info);
                for (var t = 0; t < info.Tags.Count; t++)
                {
                    catalog._allTags.Add(info.Tags[t]);
                }
            }

            return catalog;
        }

        public bool TryGet(string defId, out ItemTagInfo info)
        {
            if (!string.IsNullOrEmpty(defId) && _byDefId.TryGetValue(defId, out info))
            {
                return true;
            }

            info = null;
            return false;
        }

        public IReadOnlyList<string> TagsOf(string defId)
        {
            ItemTagInfo info;
            return _byDefId.TryGetValue(defId, out info) ? info.Tags : EmptyTags;
        }

        private static readonly List<string> EmptyTags = new List<string>();

        public bool HasTag(string defId, string tag)
        {
            var tags = TagsOf(defId);
            for (var i = 0; i < tags.Count; i++)
            {
                if (string.Equals(tags[i], tag, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }

        public bool TagExists(string tag)
        {
            return !string.IsNullOrEmpty(tag) && _allTags.Contains(tag);
        }

        public bool HasBookTag(string defId)
        {
            return HasTag(defId, "book_recipe");
        }

        private static ItemTagInfo ReadItem(Dictionary<string, object> entry, int index, List<string> errors)
        {
            if (entry == null)
            {
                errors.Add("item-tags.proposed.json: items[" + index + "] must be an object");
                return null;
            }

            var defId = JsonAccess.String(entry, "defId", "");
            if (string.IsNullOrEmpty(defId))
            {
                errors.Add("item-tags.proposed.json: items[" + index + "] has no defId");
                return null;
            }

            var info = new ItemTagInfo
            {
                DefId = defId,
                Kind = JsonAccess.String(entry, "kind", ""),
                Note = JsonAccess.String(entry, "note", "")
            };
            var tags = Value(entry, "tags");
            var tagArray = JsonAccess.Array(tags);
            if (tagArray != null)
            {
                for (var i = 0; i < tagArray.Count; i++)
                {
                    var tag = tagArray[i] as string;
                    if (string.IsNullOrEmpty(tag))
                    {
                        errors.Add("item-tags.proposed.json: " + defId + " has a non-string tag at index " + i);
                        continue;
                    }

                    info.Tags.Add(tag);
                }
            }

            object rawTier;
            if (entry.TryGetValue("toolTier", out rawTier) && rawTier is double)
            {
                info.HasToolTier = true;
                info.ToolTier = (int)Math.Round((double)rawTier, MidpointRounding.AwayFromZero);
            }

            return info;
        }

        private static object Value(Dictionary<string, object> obj, string key)
        {
            object raw;
            return obj != null && obj.TryGetValue(key, out raw) ? raw : null;
        }
    }
}

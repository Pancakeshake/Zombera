// The four crafting item folders M1/M1b/M4 author into. Folder GUIDs are deterministic md5 seeds,
// exactly like item GUIDs, so the lab can rewrite any folder meta idempotently.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace Zombera.OfflineCrafting.Lab
{
    public sealed class CraftingItemFolder
    {
        public string Name;
        public string RelativeDir;
        public string GuidSeed;

        public string DiskDir
        {
            get { return Path.Combine(LabPaths.RepoRoot, RelativeDir.Replace('/', Path.DirectorySeparatorChar)); }
        }

        public string MetaDiskPath
        {
            get { return DiskDir + ".meta"; }
        }

        public string RelativeMetaPath
        {
            get { return RelativeDir + ".meta"; }
        }
    }

    public static class ItemFolders
    {
        public const string Materials = "Materials";
        public const string Tools = "Tools";
        public const string Medical = "Medical";
        public const string Traps = "Traps";

        private const string CraftingRoot = "Assets/02_Shared/ScriptableObjects/Items/Crafting";

        public static readonly CraftingItemFolder[] All =
        {
            new CraftingItemFolder
            {
                Name = Materials,
                RelativeDir = CraftingRoot + "/Materials",
                GuidSeed = "zombera.crafting.items.materials"
            },
            new CraftingItemFolder
            {
                Name = Tools,
                RelativeDir = CraftingRoot + "/Tools",
                GuidSeed = "zombera.crafting.items.tools"
            },
            new CraftingItemFolder
            {
                Name = Medical,
                RelativeDir = CraftingRoot + "/Medical",
                GuidSeed = "zombera.crafting.items.medical"
            },
            new CraftingItemFolder
            {
                Name = Traps,
                RelativeDir = CraftingRoot + "/Traps",
                GuidSeed = "zombera.crafting.items.traps"
            }
        };

        /// <summary>Empty folder means Materials (M1 rows predate the field). Unknown names return null.</summary>
        public static CraftingItemFolder For(string name)
        {
            var wanted = string.IsNullOrEmpty(name) ? Materials : name;
            for (var i = 0; i < All.Length; i++)
            {
                if (string.Equals(All[i].Name, wanted, StringComparison.Ordinal))
                {
                    return All[i];
                }
            }

            return null;
        }

        public static string GuidFor(CraftingItemFolder folder)
        {
            return Md5Hex(folder.GuidSeed);
        }

        public static string Md5Hex(string text)
        {
            using (var md5 = MD5.Create())
            {
                var hash = md5.ComputeHash(Encoding.UTF8.GetBytes(text));
                var builder = new StringBuilder(hash.Length * 2);
                for (var i = 0; i < hash.Length; i++)
                {
                    builder.Append(hash[i].ToString("x2", CultureInfo.InvariantCulture));
                }

                return builder.ToString();
            }
        }

        public static List<CraftingItemFolder> UsedBy(IEnumerable<CraftingItem> items)
        {
            var used = new HashSet<string>(StringComparer.Ordinal);
            foreach (var item in items)
            {
                var folder = For(item.Folder);
                if (folder != null)
                {
                    used.Add(folder.Name);
                }
            }

            var result = new List<CraftingItemFolder>();
            for (var i = 0; i < All.Length; i++)
            {
                if (used.Contains(All[i].Name))
                {
                    result.Add(All[i]);
                }
            }

            return result;
        }
    }
}

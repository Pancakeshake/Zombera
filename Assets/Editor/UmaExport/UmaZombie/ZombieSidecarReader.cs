// Pure reader for the civilian profile sidecar: input validation, the twin factory, and the
// wardrobe resolver that matches each recorded entry by GUID, then by project path, then by
// (slot, recipe) name. No Unity APIs: the caller supplies the JSON deserializer and an
// IRecipeLocator, so this file runs inside Unity and in the offline NUnit harness alike.
// An entry that cannot be resolved is always reported with a reason, never dropped.

using System;
using System.Collections.Generic;
using System.Globalization;

namespace Zombera.Editor
{
    /// <summary>Which rule matched a wardrobe entry. <see cref="None" /> means nothing matched.</summary>
    public enum WardrobeMatchRule
    {
        None = 0,
        Guid = 1,
        Path = 2,
        Name = 3
    }

    /// <summary>
    ///     Asset lookup supplied by the caller. Unity implements this with AssetDatabase; the offline
    ///     tests implement it with a fake.
    /// </summary>
    public interface IRecipeLocator
    {
        /// <summary>Resolves an asset GUID to its project path. False when the GUID is unknown.</summary>
        bool TryGuid(string guid, out string path);

        /// <summary>True when a project path currently holds an asset.</summary>
        bool PathExists(string path);

        /// <summary>
        ///     Looks a recipe up by slot and name. <paramref name="matches" /> is the number of assets that
        ///     share that name, so a caller can treat more than one as ambiguous.
        /// </summary>
        bool TryName(string slot, string name, out string path, out int matches);
    }

    /// <summary>One wardrobe entry that resolved, plus the rule that matched it.</summary>
    public sealed class ResolvedWardrobeEntry
    {
        public ResolvedWardrobeEntry(int index, SidecarWardrobeAsset entry, WardrobeMatchRule rule, string path)
        {
            Index = index;
            SlotName = entry.slotName ?? string.Empty;
            RecipeName = entry.recipeName ?? string.Empty;
            Guid = entry.guid ?? string.Empty;
            Path = path ?? string.Empty;
            Rule = rule;
        }

        /// <summary>Position of the entry in the sidecar's wardrobe array.</summary>
        public int Index { get; }

        public string SlotName { get; }
        public string RecipeName { get; }
        public string Guid { get; }
        public string Path { get; }
        public WardrobeMatchRule Rule { get; }
    }

    /// <summary>One wardrobe entry that did not resolve. Carries the original data and the reason.</summary>
    public sealed class UnresolvedWardrobeEntry
    {
        public UnresolvedWardrobeEntry(int index, SidecarWardrobeAsset entry, string reason)
        {
            Index = index;
            SlotName = entry?.slotName ?? string.Empty;
            RecipeName = entry?.recipeName ?? string.Empty;
            Guid = entry?.guid ?? string.Empty;
            Path = entry?.path ?? string.Empty;
            Reason = string.IsNullOrEmpty(reason) ? "unresolved." : reason;
        }

        public int Index { get; }
        public string SlotName { get; }
        public string RecipeName { get; }
        public string Guid { get; }
        public string Path { get; }
        public string Reason { get; }
    }

    /// <summary>The outcome of resolving every recorded wardrobe entry.</summary>
    public sealed class WardrobeResolution
    {
        public WardrobeResolution(ResolvedWardrobeEntry[] resolved, UnresolvedWardrobeEntry[] unresolved)
        {
            Resolved = resolved ?? Array.Empty<ResolvedWardrobeEntry>();
            Unresolved = unresolved ?? Array.Empty<UnresolvedWardrobeEntry>();
        }

        public ResolvedWardrobeEntry[] Resolved { get; }
        public UnresolvedWardrobeEntry[] Unresolved { get; }

        /// <summary>Every entry the sidecar recorded, whether resolved or not.</summary>
        public int EntryCount => Resolved.Length + Unresolved.Length;

        public bool AllResolved => Unresolved.Length == 0;
    }

    /// <summary>Static, pure sidecar reader, wardrobe resolver and zombie twin factory.</summary>
    public static class ZombieSidecarReader
    {
        /// <summary>
        ///     Parses and validates a sidecar. <paramref name="deserialize" /> is
        ///     <c>JsonUtility.FromJson&lt;CivilianSidecar&gt;</c> in Unity and System.Text.Json in tests;
        ///     a throw from it is reported as a malformed payload rather than escaping.
        /// </summary>
        public static bool TryRead(
            string json, Func<string, CivilianSidecar> deserialize, out CivilianSidecar sidecar, out string error)
        {
            sidecar = null;

            if (string.IsNullOrWhiteSpace(json))
            {
                error = "sidecar JSON is empty.";
                return false;
            }

            if (deserialize == null)
            {
                error = "no sidecar deserializer was supplied.";
                return false;
            }

            CivilianSidecar parsed;
            try
            {
                parsed = deserialize(json);
            }
            catch (Exception exception)
            {
                error = "sidecar JSON is malformed: " + exception.Message;
                return false;
            }

            if (parsed == null)
            {
                error = "sidecar JSON produced no value.";
                return false;
            }

            if (string.IsNullOrWhiteSpace(parsed.race))
            {
                error = "sidecar race is empty.";
                return false;
            }

            if (parsed.profile == null)
            {
                error = "sidecar profile is missing.";
                return false;
            }

            if (parsed.wardrobe == null)
            {
                error = "sidecar wardrobe is missing.";
                return false;
            }

            sidecar = parsed;
            error = string.Empty;
            return true;
        }

        /// <summary>
        ///     Resolves every <c>wardrobe[]</c> entry by GUID first, then by path, then by
        ///     (slotName, recipeName). An ambiguous name (more than one match) is unresolved, never picked
        ///     arbitrarily.
        /// </summary>
        public static WardrobeResolution Resolve(CivilianSidecar sidecar, IRecipeLocator locator)
        {
            if (sidecar == null) throw new ArgumentNullException(nameof(sidecar));
            if (locator == null) throw new ArgumentNullException(nameof(locator));

            var entries = sidecar.wardrobe;
            if (entries == null || entries.Length == 0)
                return new WardrobeResolution(
                    Array.Empty<ResolvedWardrobeEntry>(), Array.Empty<UnresolvedWardrobeEntry>());

            var resolved = new List<ResolvedWardrobeEntry>(entries.Length);
            var unresolved = new List<UnresolvedWardrobeEntry>(entries.Length);
            for (var i = 0; i < entries.Length; i++) ResolveEntry(i, entries[i], locator, resolved, unresolved);

            return new WardrobeResolution(resolved.ToArray(), unresolved.ToArray());
        }

        /// <summary>
        ///     Builds the zombie twin identity from a validated civilian sidecar. The profile, wardrobe,
        ///     race, seed and atlas are deep-copied, so applying the zombie look to the twin can never
        ///     mutate the civilian it came from. Non-null <paramref name="bakedSkin" />,
        ///     <paramref name="bakedHair" /> and <paramref name="bakedEye" /> REPLACE the copied colours with
        ///     what the bake produced; the civilian's originals are kept in the <c>civilian*Color</c> fields.
        /// </summary>
        public static ZombieSidecar MakeTwin(
            CivilianSidecar civilian, string civilianPrefabGuid, int lookVersion, string lookHash,
            SidecarColor bakedSkin = null, SidecarColor bakedHair = null, SidecarColor bakedEye = null)
        {
            if (civilian == null) throw new ArgumentNullException(nameof(civilian));

            var race = civilian.race ?? string.Empty;
            var twin = new ZombieSidecar
            {
                race = civilian.race,
                seed = civilian.seed,
                atlasSize = civilian.atlasSize,
                profile = CopyProfile(civilian.profile),
                wardrobe = CopyWardrobe(civilian.wardrobe),
                twinOfGuid = civilianPrefabGuid ?? string.Empty,
                bodyId = race + "_" + civilian.seed.ToString(CultureInfo.InvariantCulture),
                lookVersion = lookVersion,
                lookHash = lookHash ?? string.Empty
            };

            ApplyBakedColours(twin, bakedSkin, bakedHair, bakedEye);
            return twin;
        }

        // Every reader of a zombie sidecar's profile wants the twin's baked output (the body catalog
        // copies profile.skinColor onto its entry), so the civilian's values move, not disappear.
        private static void ApplyBakedColours(
            ZombieSidecar twin, SidecarColor bakedSkin, SidecarColor bakedHair, SidecarColor bakedEye)
        {
            var profile = twin.profile;
            if (profile == null) return;

            twin.civilianSkinColor = CopyColor(profile.skinColor);
            twin.civilianHairColor = CopyColor(profile.hairColor);
            twin.civilianEyeColor = CopyColor(profile.eyeColor);

            if (bakedSkin != null) profile.skinColor = CopyColor(bakedSkin);
            if (bakedHair != null) profile.hairColor = CopyColor(bakedHair);
            if (bakedEye != null) profile.eyeColor = CopyColor(bakedEye);
        }

        private static void ResolveEntry(int index, SidecarWardrobeAsset entry, IRecipeLocator locator,
            List<ResolvedWardrobeEntry> resolved, List<UnresolvedWardrobeEntry> unresolved)
        {
            if (entry == null)
            {
                unresolved.Add(new UnresolvedWardrobeEntry(index, null, "wardrobe entry is null."));
                return;
            }

            if (TryResolveByGuid(index, entry, locator, resolved)) return;
            if (TryResolveByPath(index, entry, locator, resolved)) return;

            ResolveByName(index, entry, locator, resolved, unresolved);
        }

        private static bool TryResolveByGuid(int index, SidecarWardrobeAsset entry, IRecipeLocator locator,
            List<ResolvedWardrobeEntry> resolved)
        {
            if (string.IsNullOrEmpty(entry.guid)) return false;
            if (!locator.TryGuid(entry.guid, out var path)) return false;
            if (string.IsNullOrEmpty(path)) return false;

            resolved.Add(new ResolvedWardrobeEntry(index, entry, WardrobeMatchRule.Guid, path));
            return true;
        }

        private static bool TryResolveByPath(int index, SidecarWardrobeAsset entry, IRecipeLocator locator,
            List<ResolvedWardrobeEntry> resolved)
        {
            if (string.IsNullOrEmpty(entry.path)) return false;
            if (!locator.PathExists(entry.path)) return false;

            resolved.Add(new ResolvedWardrobeEntry(index, entry, WardrobeMatchRule.Path, entry.path));
            return true;
        }

        private static void ResolveByName(int index, SidecarWardrobeAsset entry, IRecipeLocator locator,
            List<ResolvedWardrobeEntry> resolved, List<UnresolvedWardrobeEntry> unresolved)
        {
            var slot = entry.slotName ?? string.Empty;
            var name = entry.recipeName ?? string.Empty;
            if (slot.Length == 0 || name.Length == 0)
            {
                unresolved.Add(new UnresolvedWardrobeEntry(index, entry, DescribeNoMatch(entry)));
                return;
            }

            var found = locator.TryName(slot, name, out var path, out var matches);
            if (matches > 1)
            {
                unresolved.Add(new UnresolvedWardrobeEntry(index, entry,
                    "ambiguous recipe name '" + name + "' in slot '" + slot + "': " +
                    matches.ToString(CultureInfo.InvariantCulture) + " assets match."));
                return;
            }

            if (found && !string.IsNullOrEmpty(path))
            {
                resolved.Add(new ResolvedWardrobeEntry(index, entry, WardrobeMatchRule.Name, path));
                return;
            }

            unresolved.Add(new UnresolvedWardrobeEntry(index, entry, DescribeNoMatch(entry)));
        }

        private static string DescribeNoMatch(SidecarWardrobeAsset entry)
        {
            return "no wardrobe asset matched guid='" + (entry.guid ?? string.Empty) +
                   "' path='" + (entry.path ?? string.Empty) +
                   "' slot='" + (entry.slotName ?? string.Empty) +
                   "' name='" + (entry.recipeName ?? string.Empty) + "'.";
        }

        private static CivilianProfileData CopyProfile(CivilianProfileData source)
        {
            if (source == null) return null;

            return new CivilianProfileData
            {
                raceName = source.raceName,
                bodyValues = CopyDnaValues(source.bodyValues),
                wardrobeSelection = CopySelection(source.wardrobeSelection),
                skinColor = CopyColor(source.skinColor),
                hairColor = CopyColor(source.hairColor),
                eyeColor = CopyColor(source.eyeColor)
            };
        }

        private static SidecarDnaValue[] CopyDnaValues(SidecarDnaValue[] source)
        {
            if (source == null) return null;

            var copy = new SidecarDnaValue[source.Length];
            for (var i = 0; i < source.Length; i++)
            {
                var entry = source[i];
                if (entry == null) continue;

                copy[i] = new SidecarDnaValue { dnaName = entry.dnaName, dnaValue = entry.dnaValue };
            }

            return copy;
        }

        private static SidecarWardrobeSelection CopySelection(SidecarWardrobeSelection source)
        {
            if (source == null) return null;

            var entries = source.entries;
            if (entries == null) return new SidecarWardrobeSelection();

            var copy = new SidecarWardrobeSelectionEntry[entries.Length];
            for (var i = 0; i < entries.Length; i++)
            {
                var entry = entries[i];
                if (entry == null) continue;

                copy[i] = new SidecarWardrobeSelectionEntry
                {
                    slotName = entry.slotName,
                    recipeName = entry.recipeName
                };
            }

            return new SidecarWardrobeSelection { entries = copy };
        }

        private static SidecarWardrobeAsset[] CopyWardrobe(SidecarWardrobeAsset[] source)
        {
            if (source == null) return null;

            var copy = new SidecarWardrobeAsset[source.Length];
            for (var i = 0; i < source.Length; i++)
            {
                var entry = source[i];
                if (entry == null) continue;

                copy[i] = new SidecarWardrobeAsset
                {
                    slotName = entry.slotName,
                    recipeName = entry.recipeName,
                    guid = entry.guid,
                    path = entry.path
                };
            }

            return copy;
        }

        private static SidecarColor CopyColor(SidecarColor source)
        {
            if (source == null) return null;

            return new SidecarColor { r = source.r, g = source.g, b = source.b, a = source.a };
        }
    }
}

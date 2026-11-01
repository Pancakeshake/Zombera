using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using Zombera.UI.SettingsV2;

namespace Zombera.Tests.Menus
{
    /// <summary>
    ///     Pins the typed fixed-key stopgap to the code it was copied from. A renamed key, a moved file or a
    ///     duplicated row title fails here before the Controls page can quietly show something untrue.
    /// </summary>
    public sealed class FixedKeyListTests
    {
        [Test]
        public void EveryEntryHasATitleKeyTextAndEvidence()
        {
            Assert.Greater(FixedKeyList.Entries.Count, 0, "the fixed-key list is empty");

            for (var i = 0; i < FixedKeyList.Entries.Count; i++)
            {
                var entry = FixedKeyList.Entries[i];
                Assert.IsNotNull(entry, "fixed-key entry " + i + " is null");
                Assert.IsFalse(string.IsNullOrWhiteSpace(entry.Title), "fixed-key entry " + i + " has no title");
                Assert.IsFalse(string.IsNullOrWhiteSpace(entry.KeyText),
                    "fixed-key entry '" + entry.Title + "' has no key text");
                Assert.Greater(entry.Evidence.Count, 0,
                    "fixed-key entry '" + entry.Title + "' has no evidence");

                for (var e = 0; e < entry.Evidence.Count; e++)
                {
                    var evidence = entry.Evidence[e];
                    Assert.IsFalse(string.IsNullOrWhiteSpace(evidence.SourcePath),
                        "fixed-key entry '" + entry.Title + "' has evidence without a source path");
                    Assert.IsFalse(string.IsNullOrWhiteSpace(evidence.Token),
                        "fixed-key entry '" + entry.Title + "' has evidence without a token");
                }
            }
        }

        [Test]
        public void EveryEvidenceTokenExistsInItsSourceFile()
        {
            var projectRoot = Path.Combine(Application.dataPath, "..");

            for (var i = 0; i < FixedKeyList.Entries.Count; i++)
            {
                var entry = FixedKeyList.Entries[i];
                for (var e = 0; e < entry.Evidence.Count; e++)
                {
                    var evidence = entry.Evidence[e];
                    var sourcePath = Path.Combine(projectRoot, evidence.SourcePath);

                    Assert.IsTrue(File.Exists(sourcePath),
                        "fixed-key entry '" + entry.Title + "' points at a missing file: " + evidence.SourcePath);

                    var source = File.ReadAllText(sourcePath);
                    Assert.IsTrue(source.IndexOf(evidence.Token, StringComparison.Ordinal) >= 0,
                        "fixed-key entry '" + entry.Title + "' token '" + evidence.Token +
                        "' is no longer in " + evidence.SourcePath);
                }
            }
        }

        [Test]
        public void NoFixedKeyTitleEqualsAMapRowTitle()
        {
            var mapTitles = new HashSet<string>(StringComparer.Ordinal);
            var catalog = BuildCatalog();
            for (var i = 0; i < catalog.Count; i++)
            {
                var item = catalog[i];
                if (item.Category != SettingCategory.Controls) continue;
                if (string.IsNullOrEmpty(item.ActionName)) continue;
                mapTitles.Add(item.Title);
            }

            for (var i = 0; i < FixedKeyList.Entries.Count; i++)
            {
                var entry = FixedKeyList.Entries[i];
                Assert.IsFalse(mapTitles.Contains(entry.Title),
                    "fixed-key title '" + entry.Title + "' duplicates a map row title");
            }
        }

        private static List<SettingItemData> BuildCatalog()
        {
            var method = typeof(SettingsPageController).GetMethod("BuildSettingsCatalog",
                BindingFlags.NonPublic | BindingFlags.Static);
            Assert.IsNotNull(method, "SettingsPageController.BuildSettingsCatalog was not found");
            return (List<SettingItemData>)method.Invoke(null, null);
        }
    }
}

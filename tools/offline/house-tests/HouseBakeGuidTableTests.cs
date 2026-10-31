// Pure offline tests for HouseBakeGuidTable: the pinned-guids table parser and the two shell builders. The source
// under test is linked from the DELIVERED OVERLAY copy in artifacts/house-interior/apply/overlay-32 so this proves
// the file that ships; the holder relinks it to the live Assets copy at commit. No UnityEngine type is involved.

using System.IO;
using NUnit.Framework;
using Zombera.World.City.Editor.Interiors;

namespace Zombera.HouseTests
{
    [TestFixture]
    public sealed class HouseBakeGuidTableTests
    {
        private const string Header = "sourceGuid\tname\tplanGuid\tproxyGuid\tproxyRootFileId";
        private const string SourceA = "11111111111111111111111111111111";
        private const string PlanA = "22222222222222222222222222222222";
        private const string ProxyA = "33333333333333333333333333333333";
        private const string SourceB = "44444444444444444444444444444444";
        private const string PlanB = "55555555555555555555555555555555";
        private const string ProxyB = "66666666666666666666666666666666";

        [Test]
        public void Parse_GoodTable_ReturnsRowsKeyedBySourceGuid()
        {
            var rows = HouseBakeGuidTable.Parse(
                new[] { Header, Row(SourceA, "House_A", PlanA, ProxyA, "123456789"),
                    Row(SourceB, "House_B", PlanB, ProxyB, "987654321") }, out var error);

            Assert.That(error, Is.Null);
            Assert.That(rows, Is.Not.Null);
            Assert.That(rows.Count, Is.EqualTo(2));
            Assert.That(rows[SourceA].Name, Is.EqualTo("House_A"));
            Assert.That(rows[SourceA].PlanGuid, Is.EqualTo(PlanA));
            Assert.That(rows[SourceA].ProxyGuid, Is.EqualTo(ProxyA));
            Assert.That(rows[SourceA].ProxyRootFileId, Is.EqualTo(123456789L));
            Assert.That(rows[SourceB].ProxyRootFileId, Is.EqualTo(987654321L));
        }

        [Test]
        public void Parse_WrongColumnCount_NamesTheLine()
        {
            var rows = HouseBakeGuidTable.Parse(
                new[] { Header, SourceA + "\tHouse_A\t" + PlanA }, out var error);

            Assert.That(rows, Is.Null);
            Assert.That(error, Does.Contain("line 2"));
            Assert.That(error, Does.Contain("5"));
        }

        [Test]
        public void Parse_UpperOrShortGuid_IsRejected()
        {
            var upper = HouseBakeGuidTable.Parse(
                new[] { Header, Row("ABCDEF0123456789ABCDEF0123456789", "House_A", PlanA, ProxyA, "1") },
                out var error);
            var shortGuid = HouseBakeGuidTable.Parse(
                new[] { Header, Row("abc", "House_A", PlanA, ProxyA, "1") }, out var shortError);

            Assert.That(upper, Is.Null);
            Assert.That(error, Does.Contain("line 2"));
            Assert.That(shortGuid, Is.Null);
            Assert.That(shortError, Does.Contain("line 2"));
        }

        [Test]
        public void Parse_UnparseableFileId_IsRejected()
        {
            var rows = HouseBakeGuidTable.Parse(
                new[] { Header, Row(SourceA, "House_A", PlanA, ProxyA, "not-a-long") }, out var error);

            Assert.That(rows, Is.Null);
            Assert.That(error, Does.Contain("line 2"));
            Assert.That(error, Does.Contain("fileID"));
        }

        [Test]
        public void Parse_DuplicateSourceGuid_IsRejected()
        {
            var rows = HouseBakeGuidTable.Parse(
                new[] { Header, Row(SourceA, "House_A", PlanA, ProxyA, "1"),
                    Row(SourceA, "House_B", PlanB, ProxyB, "2") }, out var error);

            Assert.That(rows, Is.Null);
            Assert.That(error, Does.Contain("line 3"));
            Assert.That(error, Does.Contain("duplicate"));
        }

        [Test]
        public void Parse_DuplicatePlanGuid_IsRejected()
        {
            var rows = HouseBakeGuidTable.Parse(
                new[] { Header, Row(SourceA, "House_A", PlanA, ProxyA, "1"),
                    Row(SourceB, "House_B", PlanA, ProxyB, "2") }, out var error);

            Assert.That(rows, Is.Null);
            Assert.That(error, Does.Contain("line 3"));
            Assert.That(error, Does.Contain("duplicate"));
        }

        [Test]
        public void Parse_DuplicateProxyGuid_IsRejected()
        {
            var rows = HouseBakeGuidTable.Parse(
                new[] { Header, Row(SourceA, "House_A", PlanA, ProxyA, "1"),
                    Row(SourceB, "House_B", PlanB, ProxyA, "2") }, out var error);

            Assert.That(rows, Is.Null);
            Assert.That(error, Does.Contain("line 3"));
            Assert.That(error, Does.Contain("duplicate"));
        }

        [Test]
        public void Parse_CrlfLineEndsAndBlankLines_AreTolerated()
        {
            var rows = HouseBakeGuidTable.Parse(
                new[] { Header + "\r", string.Empty, "   ", Row(SourceA, "House_A", PlanA, ProxyA, "7") + "\r" },
                out var error);

            Assert.That(error, Is.Null);
            Assert.That(rows, Is.Not.Null);
            Assert.That(rows.Count, Is.EqualTo(1));
            Assert.That(rows[SourceA].ProxyRootFileId, Is.EqualTo(7L));
        }

        [Test]
        public void BuildPlanShell_HasPlanAnchorNameAndScriptGuid_AndLfOnly()
        {
            var text = HouseBakeGuidTable.BuildPlanShell("House_A_Plan", PlanB);

            Assert.That(text, Does.Contain("--- !u!114 &11400000"));
            Assert.That(text, Does.Contain("m_Name: House_A_Plan"));
            Assert.That(text, Does.Contain(PlanB));
            Assert.That(text, Does.Not.Contain("\r"));
            Assert.That(text.EndsWith("\n"), Is.True);
        }

        [Test]
        public void BuildPlanMeta_HasNativeFormatImporterAndPlanFileId_AndLfOnly()
        {
            var text = HouseBakeGuidTable.BuildPlanMeta(PlanA);

            Assert.That(text, Does.Contain("guid: " + PlanA));
            Assert.That(text, Does.Contain("NativeFormatImporter:"));
            Assert.That(text, Does.Contain("mainObjectFileID: 11400000"));
            Assert.That(text, Does.Not.Contain("\r"));
        }

        [Test]
        public void BuildProxyShell_HasRootAndTransformAnchorsNameAndNoFather_AndLfOnly()
        {
            var text = HouseBakeGuidTable.BuildProxyShell("House_A_Proxy", 123456789L, 123456790L);

            Assert.That(text, Does.Contain("--- !u!1 &123456789"));
            Assert.That(text, Does.Contain("--- !u!4 &123456790"));
            Assert.That(text, Does.Contain("m_Name: House_A_Proxy"));
            Assert.That(text, Does.Contain("m_GameObject: {fileID: 123456789}"));
            Assert.That(text, Does.Contain("m_Father: {fileID: 0}"));
            Assert.That(text, Does.Not.Contain("\r"));
        }

        [Test]
        public void BuildProxyMeta_HasPrefabImporterAndGuid_AndLfOnly()
        {
            var text = HouseBakeGuidTable.BuildProxyMeta(ProxyB);

            Assert.That(text, Does.Contain("guid: " + ProxyB));
            Assert.That(text, Does.Contain("PrefabImporter:"));
            Assert.That(text, Does.Not.Contain("\r"));
        }

        [Test]
        public void RealPinnedTable_Has48RowsAndNoError()
        {
            var path = FindPinnedTable();
            Assert.That(path, Is.Not.Null, "tools/house-bake/pinned-guids.tsv was not found above the test directory");

            var rows = HouseBakeGuidTable.Parse(File.ReadAllLines(path), out var error);

            Assert.That(error, Is.Null);
            Assert.That(rows, Is.Not.Null);
            Assert.That(rows.Count, Is.EqualTo(48));
        }

        private static string Row(string source, string name, string plan, string proxy, string rootFileId) =>
            source + "\t" + name + "\t" + plan + "\t" + proxy + "\t" + rootFileId;

        private static string FindPinnedTable()
        {
            var directory = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
            while (directory != null)
            {
                var candidate = Path.Combine(directory.FullName, "tools", "house-bake", "pinned-guids.tsv");
                if (File.Exists(candidate)) return candidate;
                directory = directory.Parent;
            }

            return null;
        }
    }
}

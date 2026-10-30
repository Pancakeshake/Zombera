// CliExitCodeTests.cs — 0 as expected, 9 unexpected, 2 bad input; an execution error is never expected.
using NUnit.Framework;

namespace Zombera.BuildingLab.Tests
{
    public sealed class CliExitCodeTests
    {
        [Test]
        public void FailingAssertion_IsExit9()
        {
            string path = LabTestSupport.WriteScenario("fail", """
                {"name":"fail","kind":"pad-bands","expectFail":false,
                 "assertions":[{"metric":"pad.0_10.decision","text":"NeedsPad"}]}
                """);
            string outDir = LabTestSupport.NewDir("out");
            try
            {
                RunResult result = LabTestSupport.Invoke("--scenario", path, "--no-frames", "--out", outDir);
                Assert.AreEqual(9, result.ExitCode, result.Stderr);
                StringAssert.Contains("verdict=fail", result.Stdout);
            }
            finally
            {
                LabTestSupport.DeleteQuietly(outDir);
            }
        }

        [Test]
        public void ExpectFail_InvertsTheVerdictToExit0()
        {
            string path = LabTestSupport.WriteScenario("expect-fail", """
                {"name":"control","kind":"pad-bands","expectFail":true,
                 "assertions":[{"metric":"pad.0_10.decision","text":"NeedsPad"}]}
                """);
            string outDir = LabTestSupport.NewDir("out");
            try
            {
                RunResult result = LabTestSupport.Invoke("--scenario", path, "--no-frames", "--out", outDir);
                Assert.AreEqual(0, result.ExitCode, result.Stderr);
                StringAssert.Contains("verdict=fail", result.Stdout);
                StringAssert.Contains("expectFail=true", result.Stdout);
                StringAssert.Contains("SUITE pass=1 fail=0", result.Stdout);
            }
            finally
            {
                LabTestSupport.DeleteQuietly(outDir);
            }
        }

        [Test]
        public void UnknownField_IsBadInputExit2()
        {
            string path = LabTestSupport.WriteScenario("bad", """
                {"name":"bad","kind":"pad-bands","bogus":1}
                """);
            string outDir = LabTestSupport.NewDir("out");
            try
            {
                RunResult result = LabTestSupport.Invoke("--scenario", path, "--no-frames", "--out", outDir);
                Assert.AreEqual(2, result.ExitCode);
                StringAssert.Contains("bad input", result.Stderr);
            }
            finally
            {
                LabTestSupport.DeleteQuietly(outDir);
            }
        }

        [Test]
        public void UnknownKind_IsBadInputExit2()
        {
            string path = LabTestSupport.WriteScenario("bad-kind", """
                {"name":"bad","kind":"not-a-kind"}
                """);
            string outDir = LabTestSupport.NewDir("out");
            try
            {
                Assert.AreEqual(2, LabTestSupport.Invoke("--scenario", path, "--no-frames", "--out", outDir).ExitCode);
            }
            finally
            {
                LabTestSupport.DeleteQuietly(outDir);
            }
        }

        [Test]
        public void UnknownArgument_IsBadInputExit2()
        {
            string outDir = LabTestSupport.NewDir("out");
            try
            {
                Assert.AreEqual(2, LabTestSupport.Invoke("--all-scenarios", "--wat", "--out", outDir).ExitCode);
            }
            finally
            {
                LabTestSupport.DeleteQuietly(outDir);
            }
        }

        [Test]
        public void ExecutionError_IsNeverAsExpected_EvenWithExpectFail()
        {
            string path = LabTestSupport.WriteScenario("exec-error", """
                {"name":"error","kind":"placement-heatmap","seed":999,"expectFail":true,
                 "placement":{"terrainRepoRoot":"A:\\Zombera"},"assertions":[]}
                """);
            string outDir = LabTestSupport.NewDir("out");
            try
            {
                RunResult result = LabTestSupport.Invoke("--scenario", path, "--no-frames", "--out", outDir);
                Assert.AreEqual(9, result.ExitCode);
                StringAssert.Contains("verdict=error", result.Stdout);
                StringAssert.Contains("SUITE pass=0 fail=1", result.Stdout);
            }
            finally
            {
                LabTestSupport.DeleteQuietly(outDir);
            }
        }
    }
}

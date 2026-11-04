// The lab protocol: each scenario returns a verdict; expectFail inverts it, an
// execution error never counts as expected.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Zombera.LandscapingLab.World;

namespace Zombera.LandscapingLab.Scenarios
{
    internal sealed class ScenarioResult
    {
        public string Name;
        public bool ExpectFail;
        public bool Pass = true;
        public string Error;
        public readonly List<string> Key = new List<string>();

        public ScenarioResult(string name, bool expectFail)
        {
            Name = name;
            ExpectFail = expectFail;
        }

        public bool AsExpected
        {
            get { return Error == null && (ExpectFail ? !Pass : Pass); }
        }

        public void Check(bool ok, string what)
        {
            if (!ok) Pass = false;
            Key.Add((ok ? "ok " : "FAIL ") + what);
        }

        public void Info(string text)
        {
            Key.Add(text);
        }

        public string VerdictLine()
        {
            string tag = AsExpected ? "PASS" : "FAIL";
            string verdict = Pass ? "pass" : "fail";
            if (Error != null) return tag + " " + Name + " error=" + Error + " verdict=error";
            return tag + " " + Name + " verdict=" + verdict + " expectFail=" + (ExpectFail ? "true" : "false")
                 + " checks=" + Key.Count;
        }
    }

    internal abstract class LabScenario
    {
        protected LabScenario(string name, bool expectFail = false)
        {
            Name = name;
            ExpectFail = expectFail;
        }

        public string Name { get; }

        public bool ExpectFail { get; }

        public abstract ScenarioResult Run(WorldData world, string outRoot);

        protected string DirectoryFor(string outRoot)
        {
            string directory = Path.Combine(outRoot, Name);
            System.IO.Directory.CreateDirectory(directory);
            return directory;
        }
    }

    internal static class Num
    {
        public static string F(float value, int decimals = 3)
        {
            return value.ToString("F" + decimals.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
        }

        public static string F(double value, int decimals = 3)
        {
            return value.ToString("F" + decimals.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
        }
    }
}

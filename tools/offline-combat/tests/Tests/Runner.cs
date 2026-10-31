// NUnitLite entry point. Run-Tests.ps1 calls this with --result=<file>;format=nunit3 and parses the XML.
// (A plain console host is used because VSTest's testhost cannot open a handle to its parent in this
// sandbox and aborts before running any test.)

using System;
using System.Reflection;
using NUnit.Framework;
using NUnitLite;

[assembly: NonParallelizable]
[assembly: LevelOfParallelism(1)]

namespace Zombera.OfflineCombat.Tests
{
    public static class Runner
    {
        [STAThread]
        public static int Main(string[] args)
        {
            return new AutoRun(Assembly.GetExecutingAssembly()).Execute(args);
        }
    }
}

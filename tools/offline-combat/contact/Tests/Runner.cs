// NUnitLite entry point. Run-Contact.ps1 calls this with --result=<file>;format=nunit3 and parses the XML.
// A plain console host is used because VSTest's testhost is blocked in this sandbox (see
// tools/offline-combat/tests/Runner.cs for the same constraint).

using System;
using System.Reflection;
using NUnit.Framework;
using NUnitLite;

[assembly: NonParallelizable]
[assembly: LevelOfParallelism(1)]

namespace Zombera.ContactFrames.Tests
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

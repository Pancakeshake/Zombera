// NUnitLite entry point. Run-All.ps1 passes --result=<file>;format=nunit3 and parses the XML.
// A plain console host is used because VSTest's testhost is denied by this sandbox.

using System;
using System.Reflection;
using NUnit.Framework;
using NUnitLite;

[assembly: NonParallelizable]
[assembly: LevelOfParallelism(1)]

namespace Zombera.Audio.Tests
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

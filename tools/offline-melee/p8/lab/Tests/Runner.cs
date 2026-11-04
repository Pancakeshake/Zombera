// NUnitLite entry point. Run-Tests.ps1 passes --result=<file>;format=nunit3 and parses the XML.
using System;
using System.Reflection;
using NUnit.Framework;
using NUnitLite;

[assembly: NonParallelizable]
[assembly: LevelOfParallelism(1)]

namespace Zombera.OfflineMeleeCombat.Tests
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

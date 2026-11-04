// NUnitLite console entry point for the offline money lab.
using System;
using System.Reflection;
using NUnit.Framework;
using NUnitLite;

[assembly: NonParallelizable]
[assembly: LevelOfParallelism(1)]

namespace Zombera.OfflineMoney.Tests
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

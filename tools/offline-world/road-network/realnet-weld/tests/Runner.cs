using System;
using NUnitLite;

namespace Zombera.Tests.Traffic
{
    internal static class Runner
    {
        public static int Main(string[] args) => new AutoRun(typeof(Runner).Assembly).Execute(args);
    }
}

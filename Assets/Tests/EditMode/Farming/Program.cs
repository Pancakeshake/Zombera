// NUnitLite entry point for the offline farming suite. Unity excludes this file (it never sees NUnitLite).
#if !UNITY_5_3_OR_NEWER
using System;
using System.Reflection;
using NUnitLite;

namespace Zombera.OfflineFarming.Tests
{
    public static class Program
    {
        [STAThread]
        public static int Main(string[] args)
        {
            return new AutoRun(Assembly.GetExecutingAssembly()).Execute(args);
        }
    }
}
#endif

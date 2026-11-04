using NUnitLite;

namespace Zombera.OfflineMelee.P1.Tests
{
    public static class Runner
    {
        public static int Main(string[] args)
        {
            return new AutoRun(typeof(Runner).Assembly).Execute(args);
        }
    }
}

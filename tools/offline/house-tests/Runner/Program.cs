// In-process NUnitLite runner for the house tests. The normal entry point is
// `dotnet test tools/offline/house-tests/Zombera.HouseTests.csproj`; this runner exists because a confined
// shell can deny testhost's parent-process exit callback ("Access is denied" in SetParentProcessExitCallback),
// and NUnitLite runs the same assembly without spawning testhost.

using NUnitLite;

namespace Zombera.HouseTests
{
    public static class Program
    {
        public static int Main(string[] args) =>
            new AutoRun(typeof(HouseSpawnNavMeshGateTests).Assembly).Execute(args);
    }
}

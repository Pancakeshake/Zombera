// NavCommand.cs — the `navmesh` command surface for PHASE2 step A, compiled only under
// -p:SandboxPhase2=true. It is deliberately NOT wired into Program.cs; the architect owns that dispatch.
//
// Run it through the tiny harness under notes\phase2\step-a\harness\ (a separate console project that
// references the private build's Sandbox dll and forwards its args to NavCommand.Run), or call Run
// directly once Program.cs dispatches on "navmesh".

#if SANDBOX_PHASE2
using System;
using System.Globalization;
using System.IO;
using Zombera.Sandbox.Nav.Tests;

namespace Zombera.Sandbox.Nav
{
    public static class NavCommand
    {
        public static int Run(string[] args)
        {
            if (args == null || args.Length == 0)
            {
                Usage();
                return 2;
            }

            var commandIndex = string.Equals(args[0], "navmesh", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
            if (commandIndex >= args.Length)
            {
                Usage();
                return 2;
            }

            var command = args[commandIndex];
            if (string.Equals(command, "fixture", StringComparison.OrdinalIgnoreCase)) return Fixture(args, commandIndex + 1);
            if (string.Equals(command, "verify", StringComparison.OrdinalIgnoreCase)) return Verify(args, commandIndex + 1);
            if (string.Equals(command, "selftest", StringComparison.OrdinalIgnoreCase)) return SelfTest();

            Console.Error.WriteLine("navmesh: unknown command '" + command + "'");
            Usage();
            return 2;
        }

        private static int Fixture(string[] args, int start)
        {
            string outDir = null;
            for (var index = start; index < args.Length; index++)
            {
                if (args[index] == "--out") outDir = Next(args, ref index);
                else return Unknown(args[index]);
            }

            if (string.IsNullOrEmpty(outDir))
            {
                Console.Error.WriteLine("navmesh fixture: --out <dir> is required");
                return 2;
            }

            var result = NavMeshExportWriter.Write(NavMeshFixture.Build(), NavMeshFixture.Settings,
                NavMeshFixture.HeightSource.Instance, NavMeshFixture.BlockerDigest, outDir);
            Console.WriteLine("navmesh fixture: out=" + Path.GetFullPath(result.Directory)
                              + " bin=" + result.BinBytes + "B"
                              + " verts=" + result.Export.Vertices.Count
                              + " tris=" + result.Export.Triangles.Count
                              + " links=" + result.Export.Links.Count
                              + " doors=" + result.Export.Doors.Count
                              + " weldExact=" + result.WeldExactMerges
                              + " weldNear=" + result.WeldNearMerges
                              + " weldNearMax=" + result.WeldNearMaxMeters.ToString("0.000000",
                                  CultureInfo.InvariantCulture)
                              + " bytesPerTri=" + result.BytesPerTriangle.ToString("0.00", CultureInfo.InvariantCulture));
            return 0;
        }

        private static int Verify(string[] args, int start)
        {
            string mesh = null;
            string cacheSource = null;
            string fingerprint = null;
            string blockerDigest = null;
            int? seed = null;
            for (var index = start; index < args.Length; index++)
            {
                switch (args[index])
                {
                    case "--mesh":
                        mesh = Next(args, ref index);
                        break;
                    case "--cache-source":
                        cacheSource = Next(args, ref index);
                        break;
                    case "--fingerprint":
                        fingerprint = Next(args, ref index);
                        break;
                    case "--blocker-digest":
                        blockerDigest = Next(args, ref index);
                        break;
                    case "--seed":
                        var text = Next(args, ref index);
                        if (text == null || !int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture,
                                out var parsed))
                        {
                            Console.Error.WriteLine("navmesh verify: --seed needs an integer");
                            return 2;
                        }

                        seed = parsed;
                        break;
                    default:
                        return Unknown(args[index]);
                }
            }

            if (string.IsNullOrEmpty(mesh))
            {
                Console.Error.WriteLine("navmesh verify: --mesh <bin> is required");
                return 2;
            }

            var read = NavMeshExportFile.Read(mesh);
            if (read.Export == null || read.Sidecar == null)
            {
                foreach (var failure in read.Failures) Console.WriteLine("  " + failure);
                Console.WriteLine("navmesh verify: CORRUPT (exit 11)");
                return 11;
            }

            var result = NavMeshExportFile.Verify(new NavVerifyRequest
            {
                BinPath = mesh,
                Seed = seed ?? read.Export.Seed,
                SettingsFingerprint = fingerprint ?? read.Sidecar.SettingsFingerprint,
                CacheSourcePath = cacheSource ?? NavMeshExportFile.DefaultCacheSourcePath(),
                BlockerDigest = blockerDigest ?? read.Sidecar.BlockerDigest,
                // Stub until the real 17x17 heightfield source lands (PHASE2.md §1).
                Heights = NavMeshFixture.HeightSource.Instance
            });

            foreach (var failure in result.Failures) Console.WriteLine("  " + failure);
            Console.WriteLine("navmesh verify: " + result.Status.ToString().ToUpperInvariant()
                              + " (exit " + result.ExitCode + ")");
            return result.ExitCode;
        }

        private static int SelfTest()
        {
            return NavMeshExportTests.RunAll() == 0 ? 0 : 1;
        }

        private static string Next(string[] args, ref int index)
        {
            if (index + 1 >= args.Length) return null;
            index++;
            return args[index];
        }

        private static int Unknown(string argument)
        {
            Console.Error.WriteLine("navmesh: unknown argument '" + argument + "'");
            return 2;
        }

        private static void Usage()
        {
            Console.Error.WriteLine("usage:");
            Console.Error.WriteLine("  navmesh fixture  --out <dir>");
            Console.Error.WriteLine("  navmesh verify   --mesh <bin> [--seed N] [--fingerprint TEXT] "
                                    + "[--cache-source PATH] [--blocker-digest TEXT]");
            Console.Error.WriteLine("  navmesh selftest");
        }
    }
}
#endif

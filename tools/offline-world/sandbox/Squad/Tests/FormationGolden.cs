// FormationGolden.cs — authoring and location of the drift-row-14 golden matrix.
//
// Kept beside the tests but in its own file so SquadRulesTests stays under the 500-line rule. The matrix
// is fixed: every live formation type x counts {1,3,4,5,8,12} x slotSpacing {1.4, 2.0}, at the origin
// facing +Z. DepthSpacing stays at its live default (1.4 m) and is recorded in every entry, because the
// matrix varies one spacing parameter only.

using System;
using Zombera.Sim.Squad;
using System.Globalization;
using System.IO;
using System.Text;
using Vector3 = System.Numerics.Vector3;

namespace Zombera.Sandbox.Squad.Tests
{
    public static class FormationGolden
    {
        public static readonly FormationType[] Formations =
        {
            FormationType.Line,
            FormationType.Wedge,
            FormationType.DefensiveCircle,
            FormationType.DefaultMovement,
            FormationType.SpearWall,
            FormationType.Spread
        };

        public static readonly int[] Counts = { 1, 3, 4, 5, 8, 12 };
        public static readonly float[] Spacings = { 1.4f, 2.0f };

        /// <summary>Drift row 14 tolerance: max slot error 1e-3 m.</summary>
        public const float ToleranceMeters = 1e-3f;

        /// <summary>Writes the matrix and returns the number of entries (72 for the fixed matrix).</summary>
        public static int Write(string path)
        {
            var builder = new StringBuilder();
            builder.Append("{\n");
            builder.Append("  \"schema\": \"squad-formation-golden/1\",\n");
            builder.Append("  \"source\": \"tools/offline-world/sandbox/Squad/FormationRules.cs\",\n");
            builder.Append("  \"liveRule\": \"FormationController.CalculateFormationSlots (FormationController.cs:98-231)\",\n");
            builder.Append("  \"note\": \"spacing varies slotSpacing; depthSpacing is the live default 1.4\",\n");
            builder.Append("  \"centre\": [0, 0, 0],\n");
            builder.Append("  \"forward\": [0, 0, 1],\n");
            builder.Append("  \"toleranceMeters\": 0.001,\n");
            builder.Append("  \"entries\": [\n");

            var written = 0;
            for (var f = 0; f < Formations.Length; f++)
            {
                for (var c = 0; c < Counts.Length; c++)
                {
                    for (var s = 0; s < Spacings.Length; s++)
                    {
                        var formation = Formations[f];
                        var count = Counts[c];
                        var settings = new FormationSettings
                        {
                            SlotSpacing = Spacings[s], DepthSpacing = SquadTuning.DepthSpacing
                        };
                        var slots = FormationRules.CalculateSlots(
                            formation, Vector3.Zero, Vector3.UnitZ, count, settings);

                        builder.Append("    {\"formation\": \"").Append(FormationRules.Name(formation));
                        builder.Append("\", \"count\": ").Append(count.ToString(CultureInfo.InvariantCulture));
                        builder.Append(", \"spacing\": ").Append(F(settings.SlotSpacing));
                        builder.Append(", \"depthSpacing\": ").Append(F(settings.DepthSpacing));
                        builder.Append(", \"slots\": [");
                        for (var i = 0; i < slots.Count; i++)
                        {
                            if (i > 0) builder.Append(", ");
                            builder.Append('[').Append(F(slots[i].X)).Append(", ")
                                .Append(F(slots[i].Y)).Append(", ").Append(F(slots[i].Z)).Append(']');
                        }

                        builder.Append("]}");
                        written++;
                        var last = f == Formations.Length - 1 && c == Counts.Length - 1 &&
                                   s == Spacings.Length - 1;
                        builder.Append(last ? "\n" : ",\n");
                    }
                }
            }

            builder.Append("  ]\n");
            builder.Append("}\n");

            var directory = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(path));
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
            File.WriteAllText(path, builder.ToString(), new UTF8Encoding(false));
            return written;
        }

        /// <summary>
        ///     Finds the committed golden from either the repo root or a build folder. The private build
        ///     lives under artifacts\…\bin, so it walks parents looking for the sandbox project and then
        ///     resolves Squad\Tests beside it. SQUAD_GOLDEN_PATH overrides.
        /// </summary>
        public static string ResolvePath()
        {
            var fromEnvironment = System.Environment.GetEnvironmentVariable("SQUAD_GOLDEN_PATH");
            if (!string.IsNullOrEmpty(fromEnvironment)) return System.IO.Path.GetFullPath(fromEnvironment);

            const string relative = "Squad/Tests/formation-golden.json";
            var starts = new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() };
            foreach (var start in starts)
            {
                var directory = new DirectoryInfo(start);
                while (directory != null)
                {
                    var candidate = System.IO.Path.Combine(
                        directory.FullName, "tools", "offline-world", "sandbox", relative);
                    if (File.Exists(candidate)) return candidate;

                    var project = System.IO.Path.Combine(
                        directory.FullName, "tools", "offline-world", "sandbox", "Sandbox.csproj");
                    if (File.Exists(project))
                        return System.IO.Path.Combine(directory.FullName, "tools", "offline-world", "sandbox",
                            relative);

                    directory = directory.Parent;
                }
            }

            return System.IO.Path.GetFullPath(System.IO.Path.Combine(
                "tools", "offline-world", "sandbox", relative));
        }

        private static string F(float value) => value.ToString("R", CultureInfo.InvariantCulture);
    }
}

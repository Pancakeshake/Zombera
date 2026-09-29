using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace Zombera.Editor.CharacterCreatorUI
{
    /// <summary>
    ///     The row extractor's report: what it found on the sheet, and what it paired with what.
    /// </summary>
    /// <remarks>
    ///     SPLIT OUT OF THE MAIN FILE TO KEEP BOTH UNDER THE FILE-SIZE RULE. The report has nothing to do with the
    ///     cutting - it reads the result and writes a text file - and it is the part that grows every time something
    ///     new needs explaining, which is what pushed the extractor over the limit in the first place.
    /// </remarks>
    public static partial class CharacterCreatorRowArtExtractor
    {
        // ------------------------------------------------------------------ reporting

        private static string Report(List<CharacterCreatorAtlasSlicer.Tile> candidates,
                                     List<CharacterCreatorAtlasSlicer.Tile> icons,
                                     List<CharacterCreatorAtlasSlicer.Tile> pills, List<Entry> entries, int height)
        {
            var sb = new StringBuilder();
            sb.AppendLine("row entries on " + SheetPath + " (sheet is " + height + " tall)");
            sb.AppendLine("bands are Unity y from the BOTTOM; 'top' is the same edge measured down from the top");
            sb.AppendLine();
            sb.AppendLine("candidates in the band: " + candidates.Count
                          + " -> " + icons.Count + " icons, " + pills.Count + " pills");
            sb.AppendLine();

            sb.AppendLine("paired entries, in reading order:");
            for (var i = 0; i < entries.Count; i++)
            {
                var entry = entries[i];
                sb.AppendLine("  [" + i + "] " + Fit(entry.Name, 16)
                              + (IsUnwritten(entry)
                                  ? "(cut, not written)".PadRight(24)
                                  : ("-> Row_" + entry.Name + "_Labeled.png").PadRight(24))
                              + " icon x " + Cell(entry.Icon.XTop) + " y " + Cell(entry.Icon.YTop)
                              + " " + entry.Icon.W + "x" + entry.Icon.H
                              + "   pill " + (entry.HasPill
                                  ? "x " + Cell(entry.Pill.XTop) + " " + entry.Pill.W + "x" + entry.Pill.H
                                  : "MERGED into the icon tile"));
            }

            sb.AppendLine();
            sb.AppendLine("reading order assumed: " + string.Join(", ", Order));
            sb.AppendLine("never written: " + string.Join(", ", Unwritten));
            sb.AppendLine("CHECK THIS AGAINST THE SHEET: every name here has to be the word its own pill draws. The cut");
            sb.AppendLine("is positional, so one extra tile at the front of the block silently renames every entry after it.");
            return sb.ToString();
        }

        private static string Cell(int value)
        {
            return value.ToString(CultureInfo.InvariantCulture).PadLeft(5);
        }

        private static string Fit(string text, int length)
        {
            // The count check that rejects an unnamed entry runs AFTER the report is written, so an entry past the end
            // of Order must still print rather than throw out of the report and hide the failure it was reporting.
            if (string.IsNullOrEmpty(text)) text = "(unnamed)";

            return text.Length >= length ? text : text.PadRight(length);
        }

        private static void Write(string report)
        {
            var dir = Path.GetDirectoryName(ReportPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

            File.WriteAllText(ReportPath, report);
        }
    }
}

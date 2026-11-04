// Jobs-tab preview: uses JobsGridLayout + the PLAN section 14 sample grid to emit a hud_layout-schema
// JSON (group "Jobs") for compose.py. Offline only; no Unity types.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Zombera.Jobs;
using Zombera.Jobs.Presentation;
using Zombera.JobsLab.World;

namespace Zombera.JobsLab.Layout
{
    internal static class JobsLayoutExporter
    {
        private const string Group = "Jobs";
        private static readonly LayoutRect Panel = JobsGridLayout.DefaultPanel;

        private static readonly string[] SampleNames = { "You", "Mara", "Tomas", "Lena", "Jax", "Ruth" };
        private static readonly string[] SampleStatus =
        {
            "Direct control", "Construct 62%", "Asleep", "idle", "Guard post", "Cook 25%"
        };

        private static readonly int[][] SampleRows =
        {
            new[] { 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 },
            new[] { 3, 3, 0, 2, 2, 3, 4, 4, 3, 4, 4 },
            new[] { 3, 3, 0, 4, 4, 4, 4, 4, 3, 2, 4 },
            new[] { 3, 3, 2, 4, 4, 4, 3, 3, 4, 4, 4 },
            new[] { 1, 3, 0, 3, 3, 3, 4, 4, 3, 3, 4 },
            new[] { 3, 3, 0, 4, 4, 4, 2, 2, 3, 4, 4 }
        };

        // Plausible skill levels only, so the thin bar under each digit has something to show.
        private static readonly int[][] SampleLevels =
        {
            new[] { 15, 8, 0, 10, 10, 5, 8, 4, 20, 12, 0 },
            new[] { 25, 20, 0, 42, 42, 30, 22, 20, 28, 26, 0 },
            new[] { 20, 18, 0, 14, 14, 12, 10, 8, 34, 38, 0 },
            new[] { 22, 22, 31, 16, 16, 14, 28, 26, 20, 18, 0 },
            new[] { 55, 48, 0, 24, 24, 22, 16, 14, 26, 24, 0 },
            new[] { 24, 22, 0, 18, 18, 16, 36, 40, 22, 20, 0 }
        };

        // The documented §14 fixture skills, in JobColumns order. Generation from these reproduces
        // SampleRows exactly; Jax's Guard 1 is then applied as a player edit, which makes him Custom.
        private static readonly int[][] PresetSkillLevels =
        {
            new[] { 100, 100, 100, 100, 100, 100, 100, 100, 100, 100, 0 },
            new[] { 0, 0, 5, 40, 40, 15, 5, 5, 12, 5, 0 },
            new[] { 0, 0, 5, 5, 5, 5, 5, 5, 14, 25, 0 },
            new[] { 0, 0, 30, 5, 5, 5, 12, 12, 5, 5, 0 },
            new[] { 0, 0, 5, 15, 15, 12, 5, 5, 11, 12, 0 },
            new[] { 0, 0, 5, 5, 5, 5, 30, 30, 13, 5, 0 }
        };

        private static readonly float[] SampleProgress = { 0f, 0.62f, 0f, 0f, 0f, 0.25f };

        private static readonly int[] OpenBuilds = { 0, 0, 0, 2, 0, 0, 1, 0, 0, 3, 0 };

        private static readonly string[] ColumnGlyphText =
            { "GD", "PT", "MD", "CN", "RP", "LS", "CR", "CK", "HL", "SC", "FM" };

        private static readonly string[] ColumnLabel =
            { "Guard", "Patrol", "Medic", "Construct", "Repair", "Landscape", "Craft", "Cook", "Haul", "Scavenge", "Farm" };

        private static readonly string[] ColumnSprite =
        {
            "IconBtn_Shield", null, "Action_Medic", "Glyph_Crafting", "IconBtn_Settings",
            null, "Glyph_Crafting", null, "Glyph_Inventory", "IconBtn_Search", null
        };

        public static int Write(int members, string outPath)
        {
            if (members < 1 || members > 12)
            {
                throw new BadInputException("--members must be 1..12");
            }

            var expanded = members > 1 ? 1 : -1;
            var layout = JobsGridLayout.Compute(members, Panel, expanded);
            var json = BuildJson(layout, members);
            var full = Path.GetFullPath(outPath);
            Directory.CreateDirectory(Path.GetDirectoryName(full) ?? ".");
            File.WriteAllText(full, json, new UTF8Encoding(false));
            Console.WriteLine("LAYOUT members=" + members + " elements=" + _elementCount + " OUT=" + full);
            return 0;
        }

        private static int _elementCount;

        private static string BuildJson(JobsGridLayoutResult layout, int members)
        {
            var elements = new List<string>(512);
            _elementCount = 0;

            AddSprite(elements, "Panel", "Panel_Large", layout.Panel, 0);
            AddSprite(elements, "TitleBarPlate", "Panel_Header", layout.TitleBar, 2);
            AddText(elements, "Title", "JOBS", layout.TitleLabel, 22, "#F0E6C8", "left", true, 6);

            AddSprite(elements, "ModeNumbers", "TopBtn_Plate_A_Selected", layout.ModeNumbers, 4, true);
            AddText(elements, "ModeNumbersLabel", "NUMBERS", layout.ModeNumbers, 11, "#FFFFFF", "center", true, 8);
            AddSprite(elements, "ModeSimple", "TopBtn_Plate_A", layout.ModeSimple, 4, true);
            AddText(elements, "ModeSimpleLabel", "SIMPLE", layout.ModeSimple, 11, "#D8D2BC", "center", false, 8);

            AddSolid(elements, "PostureBadge", "#2E3A2C", layout.PostureBadge, 4);
            AddText(elements, "PostureText", "POSTURE CALM", layout.PostureBadge, 11, "#EAF0DC", "center", true, 8);
            AddSprite(elements, "QuietHoursPlate", "Button_Blank_C", layout.QuietHoursToggle, 4, true);
            AddSprite(elements, "QuietHoursToggleIcon", "Toggle_Off",
                new LayoutRect(layout.QuietHoursToggle.X + 6f, layout.QuietHoursToggle.Y + 9f, 14f, 14f), 5);
            AddText(elements, "QuietHoursLabel", "QUIET HOURS: OFF",
                Inset(layout.QuietHoursToggle, 26f, 0f, 4f, 0f), 11, "#E8E0C8", "center", false, 8);

            AddText(elements, "OpenJobSummary", "2 open builds · 1 craft · 3 loot", layout.OpenJobSummary, 12,
                "#B8B09A", "left", false, 8);
            AddText(elements, "PausedHint", "time paused — the clock will not advance while this tab is open",
                layout.PausedHint, 11, "#C9A052", "right", false, 8);

            AddSprite(elements, "HeaderPlate", "Panel_Header", layout.HeaderRow, 2);
            AddText(elements, "MemberHeader", "MEMBER", layout.MemberLabel, 12, "#A9A28C", "left", true, 8);
            AddColumnHeaders(elements, layout);

            AddSprite(elements, "PostsPlate", "Panel_Header", layout.PostsPanel, 2);
            AddText(elements, "PostsTitle", "POSTS & PATROLS", layout.PostsTitle, 13, "#F0E6C8", "left", true, 8);
            AddText(elements, "PostsList", "No guard posts or patrols yet.", layout.PostsList, 11, "#B8B09A", "left", false, 8);
            AddSprite(elements, "AddGuardPostPlate", "Button_Blank_Disabled", layout.AddGuardPost, 5, true);
            AddText(elements, "AddGuardPostLabel", "ADD GUARD POST", layout.AddGuardPost, 10, "#9C988C", "center", true, 8);
            AddSprite(elements, "DrawPatrolPlate", "Button_Blank_Disabled", layout.DrawPatrol, 5, true);
            AddText(elements, "DrawPatrolLabel", "DRAW PATROL", layout.DrawPatrol, 10, "#9C988C", "center", true, 8);
            AddText(elements, "PostsNote", "arrives with guard posts (P4)", layout.PostsNote, 10, "#C9A052", "left", false, 8);
            AddPostGaps(elements, layout);

            var presetProfiles = BuildPresetProfiles();
            for (var i = 0; i < layout.Rows.Length && i < members; i++)
            {
                AddRow(elements, layout, layout.Rows[i], i, presetProfiles);
            }

            AddText(elements, "ColumnLegend",
                "GD Guard · PT Patrol · MD Medic · CN Construct · RP Repair · LS Landscape · CR Craft · CK Cook · HL Haul · SC Scavenge · FM Farm",
                new LayoutRect(Panel.X + 12f, Panel.Bottom - 10f, Panel.W - 24f, 10f), 9, "#8C8878", "left", false, 12);

            var builder = new StringBuilder(64 * 1024);
            builder.AppendLine("{");
            builder.AppendLine("  \"design\": { \"width\": 1672, \"height\": 940 },");
            builder.AppendLine("  \"description\": \"Jobs tab grid, P3 preview from JobsGridLayout + PLAN section 14.\",");
            builder.AppendLine("  \"elements\": [");
            for (var i = 0; i < elements.Count; i++)
            {
                builder.Append("    ").Append(elements[i]);
                builder.AppendLine(i == elements.Count - 1 ? "" : ",");
            }

            builder.AppendLine("  ]");
            builder.AppendLine("}");
            return builder.ToString();
        }

        private static void AddColumnHeaders(List<string> elements, JobsGridLayoutResult layout)
        {
            for (var column = 0; column < layout.ColumnHeaders.Length; column++)
            {
                var rect = layout.ColumnHeaders[column];
                var sprite = ColumnSprite[column];
                if (sprite != null)
                {
                    AddSprite(elements, "HeaderGlyph_" + ColumnGlyphText[column], sprite,
                        new LayoutRect(rect.CenterX - 10f, rect.Y + 1f, 20f, 20f), 6);
                }
                else
                {
                    AddText(elements, "HeaderGlyph_" + ColumnGlyphText[column], ColumnGlyphText[column],
                        new LayoutRect(rect.X, rect.Y, rect.W, 20f), 12, "#F0E6C8", "center", true, 8);
                }

                if (OpenBuilds[column] > 0)
                {
                    AddText(elements, "HeaderCount_" + column, OpenBuilds[column].ToString(CultureInfo.InvariantCulture),
                        new LayoutRect(rect.X, rect.Bottom - 14f, rect.W - 4f, 13f), 10, "#E0D8B8", "right", true, 8);
                }
            }
        }

        private static void AddPostGaps(List<string> elements, JobsGridLayoutResult layout)
        {
            var y = layout.PostsPanel.Y + 58f;
            AddGap(elements, "GapPatrol", "MISSING: patrol glyph", 960f, y);
            AddGap(elements, "GapLandscape", "MISSING: landscape glyph", 1120f, y);
            AddGap(elements, "GapCook", "MISSING: cook glyph", 1280f, y);
            AddGap(elements, "GapRing", "MISSING: progress ring / badges", 1440f, y);
        }

        private static void AddGap(List<string> elements, string name, string label, float x, float y)
        {
            _elementCount++;
            elements.Add("{\"name\": \"" + name + "\", \"anchor\": \"T\", \"sprite\": \"\", \"x\": " + F(x) +
                         ", \"y\": " + F(y) + ", \"w\": 18, \"h\": 18, \"rot\": 0, \"order\": 40, " +
                         "\"group\": \"" + Group + "\", \"button\": false, \"color\": \"\", \"gap\": \"" +
                         Escape(label) + "\"}");
        }

        private static MemberJobProfile[] BuildPresetProfiles()
        {
            var squad = new List<IJobWorker>(SampleNames.Length);
            for (var i = 0; i < SampleNames.Length; i++)
            {
                var worker = new LabWorker(i + 1L, SampleNames[i], SampleNames[i].ToLowerInvariant(), JobVec2.Zero)
                {
                    IsPlayerLeader = i == 0
                };
                var levels = i < PresetSkillLevels.Length ? PresetSkillLevels[i] : PresetSkillLevels[1];
                for (var column = 0; column < levels.Length && column < JobColumns.Count; column++)
                {
                    var skill = JobColumns.SkillKeyAt(column);
                    if (!string.IsNullOrEmpty(skill))
                    {
                        worker.Skills[skill] = levels[column];
                    }
                }

                squad.Add(worker);
            }

            var profiles = new MemberJobProfile[SampleNames.Length];
            for (var i = 0; i < profiles.Length; i++)
            {
                profiles[i] = new MemberJobProfile { Mode = PriorityMode.Numbers };
                PriorityDefaults.Generate(squad[i], squad, profiles[i]);
            }

            profiles[4].SetByPlayer(JobColumns.GuardIndex, 1);
            return profiles;
        }

        private static string PresetTextFor(int index, MemberJobProfile[] profiles)
        {
            var preset = index < profiles.Length
                ? (JobPreset)profiles[index].LastPreset
                : JobPreset.Suggested;
            return JobPresetLabels.For(preset);
        }

        private static void AddRow(
            List<string> elements,
            JobsGridLayoutResult layout,
            JobsRowLayout row,
            int index,
            MemberJobProfile[] presetProfiles)
        {
            var name = NameOf(index);
            var numbers = NumbersOf(index);
            var levels = LevelsOf(index);
            var status = StatusOf(index);
            var progress = index < SampleProgress.Length ? SampleProgress[index] : 0f;

            AddSolid(elements, "Row_" + name, index % 2 == 0 ? "#2A2A26" : "#232320", row.Row, 3);
            AddSprite(elements, "Portrait_" + name, "Card_Portrait_Survivor", row.Portrait, 5);
            AddText(elements, "PortraitInitial_" + name, name.Substring(0, 1),
                row.Portrait, 16, "#F0E6C8", "center", true, 10);
            AddText(elements, "Name_" + name, name.ToUpperInvariant(), row.Name, 13, "#F0E6C8", "left", true, 10);
            AddText(elements, "Status_" + name, status, row.Status, 11,
                status == "Asleep" ? "#8FA6D8" : (status == "idle" ? "#A9A28C" : "#D8D2BC"), "left", false, 10);

            AddSolid(elements, "ProgressBack_" + name, "#191917", row.ProgressBar, 4);
            if (progress > 0f)
            {
                AddSolid(elements, "ProgressFill_" + name, "#6CB85A",
                    new LayoutRect(row.ProgressBar.X, row.ProgressBar.Y, row.ProgressBar.W * MathfClamp(progress),
                        row.ProgressBar.H), 5);
            }

            for (var column = 0; column < numbers.Length; column++)
            {
                AddCell(elements, row.Cells[column], name, column, numbers[column], levels[column]);
            }

            AddSprite(elements, "Preset_" + name, "Button_Blank_A", row.Preset, 5, true);
            AddText(elements, "PresetLabel_" + name, PresetTextFor(index, presetProfiles), row.Preset, 9,
                "#E8E0C8", "center", true, 8);
            AddSprite(elements, "Leash_" + name, "Button_Blank_C", row.Leash, 5, true);
            AddText(elements, "LeashLabel_" + name, index == 4 ? "RANGE: NEARBY" : "RANGE: BASE", row.Leash, 9,
                "#E8E0C8", "center", true, 8);
            AddSprite(elements, "Expand_" + name, row.Expanded ? "TopBtn_Plate_A_Selected" : "Button_Blank_B",
                row.ExpandToggle, 5, true);
            AddText(elements, "ExpandLabel_" + name, row.Expanded ? "SCHEDULE v" : "SCHEDULE >", row.ExpandToggle, 9,
                "#E8E0C8", "center", true, 8);

            if (row.HasSchedule)
            {
                AddSchedule(elements, row, name);
            }
        }

        private static void AddCell(
            List<string> elements,
            LayoutRect rect,
            string name,
            int column,
            int value,
            int level)
        {
            var chip = Inset(rect, 4f, 4f, 6f, 6f);
            AddSolid(elements, "Chip_" + name + "_" + column, ChipColor(value), chip, 5);
            AddText(elements, "Digit_" + name + "_" + column, value == 0 ? "–" : value.ToString(CultureInfo.InvariantCulture),
                new LayoutRect(chip.X, chip.Y, chip.W, chip.H - 7f), 14, value == 0 ? "#B8B09A" : "#FFFFFF",
                "center", true, 10);
            if (level > 0)
            {
                AddSolid(elements, "Skill_" + name + "_" + column, "#94CC74",
                    new LayoutRect(chip.X + 2f, chip.Bottom - 5f, (chip.W - 4f) * MathfClamp(level / 100f), 3f), 6);
            }
        }

        private static void AddSchedule(List<string> elements, JobsRowLayout row, string name)
        {
            AddSolid(elements, "Schedule_" + name, "#1F1F1C", row.ScheduleStrip, 4);

            var schedule = DaySchedule.DayShift();
            for (var hour = 0; hour < row.Hours.Length; hour++)
            {
                var cell = row.Hours[hour];
                AddSolid(elements, "Hour_" + name + "_" + hour, SlotColor(schedule[hour]), cell, 5);
                AddText(elements, "HourLabel_" + name + "_" + hour, hour.ToString("00", CultureInfo.InvariantCulture),
                    cell, 9, "#E6E0D0", "center", false, 10);
            }

            for (var preset = 0; preset < row.SchedulePresets.Length; preset++)
            {
                var button = row.SchedulePresets[preset];
                AddSprite(elements, "SchedulePreset_" + name + "_" + preset,
                    preset == 0 ? "TopBtn_Plate_A_Selected" : "Button_Blank_C", button, 6, true);
                var label = preset == 0 ? "DAY SHIFT" : (preset == 1 ? "NIGHT WATCH" : "ANY");
                AddText(elements, "SchedulePresetLabel_" + name + "_" + preset, label, button, 9,
                    preset == 0 ? "#FFFFFF" : "#D8D2BC", "center", true, 9);
            }

            AddText(elements, "ScheduleHint_" + name, "drag: LMB work · RMB sleep · Ctrl free · Alt any",
                new LayoutRect(row.ScheduleStrip.X + 312f, row.ScheduleStrip.Bottom - 20f,
                    row.ScheduleStrip.W - 320f, 16f), 9, "#8C8878", "left", false, 10);
        }

        private static void AddSolid(List<string> elements, string name, string color, LayoutRect rect, int order)
        {
            _elementCount++;
            elements.Add("{\"name\": \"" + name + "\", \"anchor\": \"T\", \"sprite\": \"\", \"x\": " + F(rect.X) +
                         ", \"y\": " + F(rect.Y) + ", \"w\": " + F(rect.W) + ", \"h\": " + F(rect.H) +
                         ", \"rot\": 0, \"order\": " + order + ", \"group\": \"" + Group +
                         "\", \"button\": false, \"color\": \"" + color + "\"}");
        }

        private static void AddSprite(
            List<string> elements,
            string name,
            string sprite,
            LayoutRect rect,
            int order,
            bool button = false)
        {
            _elementCount++;
            elements.Add("{\"name\": \"" + name + "\", \"anchor\": \"T\", \"sprite\": \"" + sprite +
                         "\", \"x\": " + F(rect.X) + ", \"y\": " + F(rect.Y) + ", \"w\": " + F(rect.W) +
                         ", \"h\": " + F(rect.H) + ", \"rot\": 0, \"order\": " + order + ", \"group\": \"" +
                         Group + "\", \"button\": " + (button ? "true" : "false") + ", \"color\": \"\"}");
        }

        private static void AddText(
            List<string> elements,
            string name,
            string text,
            LayoutRect rect,
            float size,
            string color,
            string align,
            bool bold,
            int order)
        {
            _elementCount++;
            elements.Add("{\"name\": \"" + name + "\", \"anchor\": \"T\", \"sprite\": \"\", \"x\": " + F(rect.X) +
                         ", \"y\": " + F(rect.Y) + ", \"w\": " + F(rect.W) + ", \"h\": " + F(rect.H) +
                         ", \"rot\": 0, \"order\": " + order + ", \"group\": \"" + Group +
                         "\", \"button\": false, \"color\": \"" + color + "\", \"text\": \"" + Escape(text) +
                         "\", \"fontSize\": " + F(size) + ", \"align\": \"" + align + "\", \"bold\": " +
                         (bold ? "true" : "false") + "}");
        }

        private static LayoutRect Inset(in LayoutRect rect, float left, float top, float right, float bottom) =>
            new(rect.X + left, rect.Y + top, rect.W - left - right, rect.H - top - bottom);

        private static float MathfClamp(float value) => value < 0f ? 0f : (value > 1f ? 1f : value);

        private static string NameOf(int index)
        {
            if (index < SampleNames.Length)
            {
                return SampleNames[index];
            }

            return "Recruit " + (index + 1);
        }

        private static int[] NumbersOf(int index)
        {
            if (index < SampleRows.Length)
            {
                return SampleRows[index];
            }

            return new[] { 3, 3, 0, 4, 4, 4, 4, 4, 3, 4, 4 };
        }

        private static int[] LevelsOf(int index)
        {
            if (index < SampleLevels.Length)
            {
                return SampleLevels[index];
            }

            return new[] { 18, 16, 0, 12, 12, 10, 10, 8, 18, 16, 0 };
        }

        private static string StatusOf(int index) =>
            index < SampleStatus.Length ? SampleStatus[index] : "idle";

        private static string ChipColor(int value)
        {
            switch (value)
            {
                case 1: return "#BD4230";
                case 2: return "#D1802E";
                case 3: return "#569447";
                case 4: return "#4D6B8A";
                default: return "#444339";
            }
        }

        private static string SlotColor(ScheduleSlot slot)
        {
            switch (slot)
            {
                case ScheduleSlot.Work: return "#569447";
                case ScheduleSlot.Sleep: return "#47629F";
                case ScheduleSlot.Free: return "#3B3B36";
                default: return "#56604D";
            }
        }

        private static string F(float value) => value.ToString("0.##", CultureInfo.InvariantCulture);

        private static string Escape(string text) =>
            text.Replace("\\", "\\\\").Replace("\"", "\\\"");
    }
}

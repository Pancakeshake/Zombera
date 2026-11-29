// Parses lines.json once and indexes lines by option x outcome for allocation-free selection (PLAN 8).
using System;

namespace Zombera.Social
{
    public sealed class DialogueLineLibrary
    {
        // Sized from the enum so police_* lines (10-14) index their own cells.
        private const int OptionCount = (int)SocialOptionId.PoliceFlee + 1;
        private const int OutcomeCount = 8;
        private const int CellTotal = OptionCount * OutcomeCount;

        private readonly int[] _cellOffsets = new int[CellTotal + 1];
        private readonly int[] _cellLines;

        private DialogueLineLibrary(DialogueLine[] lines, int[] cellOffsets, int[] cellLines, int maxCellSize)
        {
            Lines = lines;
            _cellOffsets = cellOffsets;
            _cellLines = cellLines;
            MaxCellSize = maxCellSize;
        }

        public DialogueLine[] Lines { get; private set; }

        public int Count
        {
            get { return Lines == null ? 0 : Lines.Length; }
        }

        public int MaxCellSize { get; private set; }

        public static DialogueLineLibrary Parse(string json)
        {
            SocialJsonValue root = SocialJson.Parse(json);
            if (root.Kind != SocialJsonKind.Array)
            {
                throw new FormatException("lines.json root must be an array.");
            }

            var lines = new DialogueLine[root.Count];
            var cellOfLine = new int[root.Count];
            for (int i = 0; i < root.Count; i++)
            {
                lines[i] = ParseLine(root[i]);
                cellOfLine[i] = CellIndex(lines[i].Option, lines[i].Outcome);
            }

            var offsets = new int[CellTotal + 1];
            for (int i = 0; i < root.Count; i++)
            {
                offsets[cellOfLine[i] + 1]++;
            }

            for (int cell = 0; cell < CellTotal; cell++)
            {
                offsets[cell + 1] += offsets[cell];
            }

            var cursor = new int[CellTotal];
            Array.Copy(offsets, cursor, CellTotal);
            var cellLines = new int[root.Count];
            int maxCellSize = 0;
            for (int i = 0; i < root.Count; i++)
            {
                int cell = cellOfLine[i];
                cellLines[cursor[cell]] = i;
                cursor[cell]++;
            }

            for (int cell = 0; cell < CellTotal; cell++)
            {
                int size = offsets[cell + 1] - offsets[cell];
                if (size > maxCellSize)
                {
                    maxCellSize = size;
                }
            }

            return new DialogueLineLibrary(lines, offsets, cellLines, maxCellSize < 1 ? 1 : maxCellSize);
        }

        public static int CellIndex(SocialOptionId option, LineOutcome outcome)
        {
            return (int)option * OutcomeCount + (int)outcome;
        }

        public int CellCount(int cell)
        {
            return _cellOffsets[cell + 1] - _cellOffsets[cell];
        }

        public int CellCount(SocialOptionId option, LineOutcome outcome)
        {
            return CellCount(CellIndex(option, outcome));
        }

        public int CellLine(int cell, int index)
        {
            return _cellLines[_cellOffsets[cell] + index];
        }

        private static DialogueLine ParseLine(SocialJsonValue node)
        {
            if (node == null || node.Kind != SocialJsonKind.Object)
            {
                throw new FormatException("Each dialogue line must be an object.");
            }

            string id = node.GetString("id", null);
            if (string.IsNullOrEmpty(id))
            {
                throw new FormatException("Dialogue line is missing its id.");
            }

            SocialOptionId option;
            if (!SocialEnumText.TryParseOption(node.GetString("option", null), out option))
            {
                throw new FormatException("Dialogue line '" + id + "' has an unknown option.");
            }

            LineOutcome outcome;
            if (!SocialEnumText.TryParseLineOutcome(node.GetString("outcome", null), out outcome))
            {
                throw new FormatException("Dialogue line '" + id + "' has an unknown outcome.");
            }

            var line = new DialogueLine
            {
                Id = id,
                Option = option,
                Outcome = outcome,
                Text = node.GetString("text", string.Empty),
                TraitsAny = node.GetStringArray("traitsAny"),
                Tone = node.GetStringArray("tone"),
                Weight = node.GetInt("weight", 1),
                NpcKeys = node.GetStringArray("npcKeys"),
                FactionsAny = node.GetStringArray("factionsAny")
            };

            NpcVoiceRegister register;
            if (SocialEnumText.TryParseVoiceRegister(node.GetString("voice", null), out register))
            {
                line.Voice = register;
            }

            SocialJsonValue minTrust = node.Get("minTrust");
            if (minTrust != null && minTrust.Kind == SocialJsonKind.Number)
            {
                line.HasMinTrust = true;
                line.MinTrust = minTrust.AsInt(0);
            }

            SocialJsonValue maxTrust = node.Get("maxTrust");
            if (maxTrust != null && maxTrust.Kind == SocialJsonKind.Number)
            {
                line.HasMaxTrust = true;
                line.MaxTrust = maxTrust.AsInt(0);
            }

            return line;
        }
    }
}

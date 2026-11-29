// Rules R01-R12 for one corpus: schema, ids, enums, tokens, cell tokens, name gating, length,
// duplicates, deny list, seduce tones and trust windows. R13/R14 live in CoverageRules.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using Zombera.Factions;
using Zombera.Social;

namespace NpcDialogue.Validator
{
    public static class Rules
    {
        private static readonly Regex IdPattern = new Regex(
            @"^dlg\.(greet|follow|beg|recruit|seduce|bye|trade|info|rumour|threaten|police_surrender|police_bribe|police_talk_down|police_intimidate|police_flee)\." +
            @"(open|accept|refuse|angry|scared|crit_success|crit_fail|bye)\.(\d{3})$",
            RegexOptions.CultureInvariant);

        private static readonly HashSet<string> AllowedTones = new HashSet<string>(StringComparer.Ordinal)
        {
            "wry", "tired", "cold", "hostile", "warm", "fearful", "grateful", "flirty"
        };

        private static readonly HashSet<string> SeduceTones = new HashSet<string>(StringComparer.Ordinal)
        {
            "flirty", "warm", "wry", "cold", "tired"
        };

        private static readonly SchemaField[] Schema =
        {
            new SchemaField("id", FieldKind.String),
            new SchemaField("option", FieldKind.String),
            new SchemaField("outcome", FieldKind.String),
            new SchemaField("text", FieldKind.String),
            new SchemaField("traitsAny", FieldKind.StringArray),
            new SchemaField("voice", FieldKind.String),
            new SchemaField("tone", FieldKind.StringArray),
            new SchemaField("minTrust", FieldKind.IntOrNull),
            new SchemaField("maxTrust", FieldKind.IntOrNull),
            new SchemaField("weight", FieldKind.Int)
        };

        public static void Run(CorpusLoadResult corpus, DenyList deny, List<Violation> violations)
        {
            string[] duplicateReasons = DuplicateFinder.Find(corpus.Lines);
            CheckUniqueIds(corpus.Lines, violations);

            for (int i = 0; i < corpus.Lines.Count; i++)
            {
                CorpusLine line = corpus.Lines[i];
                CheckSchema(line, violations);
                CheckIdShape(line, violations);
                CheckEnums(line, violations);
                CheckFactions(line, violations);
                CheckTokens(line, violations);
                CheckAmountTokens(line, violations);
                CheckNameToken(line, violations);
                CheckLength(line, violations);
                AddDuplicate(line, duplicateReasons[i], violations);
                CheckDenyList(line, deny, violations);
                CheckSeduceTones(line, violations);
                CheckTrustWindow(line, violations);
            }

            CoverageRules.Check(corpus.Lines, violations);
            BranchRefRules.Check(corpus.Lines, violations);
        }

        private static void CheckSchema(CorpusLine line, List<Violation> violations)
        {
            for (int i = 0; i < Schema.Length; i++)
            {
                SchemaField field = Schema[i];
                SocialJsonValue value = line.Node.Get(field.Name);
                if (value == null)
                {
                    Add(line, RuleCatalog.R01, "missing required field '" + field.Name + "'", violations);
                    continue;
                }

                CheckFieldType(line, field, value, violations);
            }
        }

        private static void CheckFieldType(CorpusLine line, SchemaField field, SocialJsonValue value,
            List<Violation> violations)
        {
            switch (field.Kind)
            {
                case FieldKind.String:
                    CheckStringField(line, field.Name, value, violations);
                    return;
                case FieldKind.StringArray:
                    CheckStringArrayField(line, field.Name, value, violations);
                    return;
                case FieldKind.IntOrNull:
                    CheckIntegerField(line, field.Name, value, true, violations);
                    return;
                default:
                    CheckIntegerField(line, field.Name, value, false, violations);
                    return;
            }
        }

        private static void CheckStringField(CorpusLine line, string name, SocialJsonValue value,
            List<Violation> violations)
        {
            if (value.Kind != SocialJsonKind.String)
            {
                Add(line, RuleCatalog.R01, "field '" + name + "' must be a string, got " + KindName(value.Kind),
                    violations);
                return;
            }

            if (name == "id" && value.StringValue.Length == 0)
            {
                Add(line, RuleCatalog.R01, "field 'id' must not be empty", violations);
            }
        }

        private static void CheckStringArrayField(CorpusLine line, string name, SocialJsonValue value,
            List<Violation> violations)
        {
            if (value.Kind != SocialJsonKind.Array)
            {
                Add(line, RuleCatalog.R01, "field '" + name + "' must be an array of strings, got " +
                    KindName(value.Kind), violations);
                return;
            }

            for (int i = 0; i < value.Count; i++)
            {
                if (value[i].Kind != SocialJsonKind.String)
                {
                    Add(line, RuleCatalog.R01, "field '" + name + "[" + i + "]' must be a string, got " +
                        KindName(value[i].Kind), violations);
                }
            }
        }

        private static void CheckIntegerField(CorpusLine line, string name, SocialJsonValue value, bool nullAllowed,
            List<Violation> violations)
        {
            if (value.Kind == SocialJsonKind.Null && nullAllowed)
            {
                return;
            }

            if (!IsInteger(value))
            {
                Add(line, RuleCatalog.R01, "field '" + name + "' must be " +
                    (nullAllowed ? "an integer or null" : "an integer") + ", got " + KindName(value.Kind),
                    violations);
            }
        }

        private static bool IsInteger(SocialJsonValue value)
        {
            return value.Kind == SocialJsonKind.Number && value.NumberValue == Math.Floor(value.NumberValue);
        }

        private static string KindName(SocialJsonKind kind)
        {
            return kind.ToString().ToLowerInvariant();
        }

        private static void CheckUniqueIds(List<CorpusLine> lines, List<Violation> violations)
        {
            var firstUse = new Dictionary<string, CorpusLine>(StringComparer.Ordinal);
            for (int i = 0; i < lines.Count; i++)
            {
                CorpusLine line = lines[i];
                if (line.Id.Length == 0)
                {
                    continue;
                }

                CorpusLine first;
                if (firstUse.TryGetValue(line.Id, out first))
                {
                    Add(line, RuleCatalog.R02, "duplicate id; first used in " + first.File + "[" + first.Index + "]",
                        violations);
                }
                else
                {
                    firstUse[line.Id] = line;
                }
            }
        }

        private static void CheckIdShape(CorpusLine line, List<Violation> violations)
        {
            if (line.Id.Length == 0)
            {
                return;
            }

            Match match = IdPattern.Match(line.Id);
            if (!match.Success)
            {
                Add(line, RuleCatalog.R03, "id does not match dlg.<option>.<outcome>.<nnn>", violations);
                return;
            }

            if (match.Groups[1].Value != line.OptionText || match.Groups[2].Value != line.OutcomeText)
            {
                Add(line, RuleCatalog.R03, "id names " + match.Groups[1].Value + "." + match.Groups[2].Value +
                    " but the line is " + line.OptionText + "." + line.OutcomeText, violations);
            }
        }

        private static void CheckEnums(CorpusLine line, List<Violation> violations)
        {
            if (!line.HasOption)
            {
                Add(line, RuleCatalog.R04, "option '" + line.OptionText + "' is not a SocialOptionId", violations);
            }

            if (!line.HasOutcome)
            {
                Add(line, RuleCatalog.R04, "outcome '" + line.OutcomeText + "' is not a LineOutcome", violations);
            }

            NpcVoiceRegister register;
            if (!SocialEnumText.TryParseVoiceRegister(line.VoiceText, out register))
            {
                Add(line, RuleCatalog.R04, "voice '" + line.VoiceText + "' is not a NpcVoiceRegister", violations);
            }

            CheckTones(line, violations);
            CheckTraits(line, violations);
        }

        private static readonly HashSet<string> SpeakerFactions = new HashSet<string>(StringComparer.Ordinal)
        {
            FactionIds.BanditRaiders, FactionIds.SurvivorNeutral, FactionIds.SettlementIronhaven, FactionIds.Government
        };

        /// <summary>Optional factionsAny: speaker faction ids only; the obsolete law.police is refused, tag government.</summary>
        private static void CheckFactions(CorpusLine line, List<Violation> violations)
        {
            SocialJsonValue value = line.Node.Get("factionsAny");
            if (value == null)
            {
                return;
            }

            if (value.Kind != SocialJsonKind.Array)
            {
                Add(line, RuleCatalog.R01, "field 'factionsAny' must be an array of strings, got " + KindName(value.Kind), violations);
                return;
            }

            for (int i = 0; i < line.Factions.Length; i++)
            {
                if (!SpeakerFactions.Contains(line.Factions[i]))
                {
                    Add(line, RuleCatalog.R04, "faction '" + line.Factions[i] + "' is not a speaker FactionIds value", violations);
                }
            }
        }

        private static void CheckTones(CorpusLine line, List<Violation> violations)
        {
            if (line.Tones.Length < 1 || line.Tones.Length > 2)
            {
                Add(line, RuleCatalog.R04, "tone count " + line.Tones.Length + " is outside 1-2", violations);
            }

            for (int i = 0; i < line.Tones.Length; i++)
            {
                if (!AllowedTones.Contains(line.Tones[i]))
                {
                    Add(line, RuleCatalog.R04, "tone '" + line.Tones[i] + "' is not a dialogue tone", violations);
                }
            }
        }

        private static void CheckTraits(CorpusLine line, List<Violation> violations)
        {
            if (line.Traits.Length > 3)
            {
                Add(line, RuleCatalog.R04, "traitsAny count " + line.Traits.Length + " is outside 0-3", violations);
            }

            for (int i = 0; i < line.Traits.Length; i++)
            {
                if (!TraitTable.IsValidTrait(line.Traits[i]))
                {
                    Add(line, RuleCatalog.R04, "trait '" + line.Traits[i] + "' is not in TraitTable", violations);
                }
            }
        }

        private static void CheckTokens(CorpusLine line, List<Violation> violations)
        {
            if (line.Tokens.Unbalanced)
            {
                Add(line, RuleCatalog.R05, "unbalanced braces", violations);
            }

            for (int i = 0; i < line.Tokens.Unknown.Count; i++)
            {
                Add(line, RuleCatalog.R05, "unknown token '{" + line.Tokens.Unknown[i] + "}'", violations);
            }
        }

        private static void CheckAmountTokens(CorpusLine line, List<Violation> violations)
        {
            bool usesAmount = line.Tokens.Uses(DialogueToken.Amount);
            if (line.HasOption && line.HasOutcome && RequiresAmount(line.Option, line.Outcome) && !usesAmount)
            {
                Add(line, RuleCatalog.R06, "{amount} is required in " + line.Cell, violations);
            }

            if (usesAmount && line.HasOption && !AllowsAmount(line.Option))
            {
                Add(line, RuleCatalog.R06, "{amount} is not allowed in option " + line.OptionText, violations);
            }
        }

        public static bool RequiresAmount(SocialOptionId option, LineOutcome outcome)
        {
            return option == SocialOptionId.Beg &&
                   (outcome == LineOutcome.Accept || outcome == LineOutcome.CritSuccess);
        }

        public static bool AllowsAmount(SocialOptionId option)
        {
            return option == SocialOptionId.Beg || option == SocialOptionId.Threaten ||
                   option == SocialOptionId.Trade;
        }

        private static void CheckNameToken(CorpusLine line, List<Violation> violations)
        {
            if (!IsNameAllowed(line.Tokens.Uses(DialogueToken.Name), line.HasMinTrust, line.MinTrust))
            {
                Add(line, RuleCatalog.R07, "{name} needs minTrust >= 10", violations);
            }
        }

        public static bool IsNameAllowed(bool usesName, bool hasMinTrust, int minTrust)
        {
            return !usesName || (hasMinTrust && minTrust >= 10);
        }

        private static void CheckLength(CorpusLine line, List<Violation> violations)
        {
            if (line.Text.Length == 0)
            {
                return;
            }

            int words = TextNormalizer.WordCount(line.Text);
            int chars = line.Text.Length;
            if (words < 4 || words > 22 || chars > 140)
            {
                Add(line, RuleCatalog.R08, words + " words (4-22), " + chars + " chars (<= 140)", violations);
            }
        }

        private static void AddDuplicate(CorpusLine line, string reason, List<Violation> violations)
        {
            if (reason != null)
            {
                Add(line, RuleCatalog.R09, reason, violations);
            }
        }

        private static void CheckDenyList(CorpusLine line, DenyList deny, List<Violation> violations)
        {
            bool seduce = line.HasOption && line.Option == SocialOptionId.Seduce;
            List<string> hits = deny.Hits(line.Text, seduce);
            if (hits.Count > 0)
            {
                Add(line, RuleCatalog.R10, "deny word(s): " + string.Join(", ", hits), violations);
            }
        }

        private static void CheckSeduceTones(CorpusLine line, List<Violation> violations)
        {
            if (!line.HasOption || line.Option != SocialOptionId.Seduce)
            {
                return;
            }

            for (int i = 0; i < line.Tones.Length; i++)
            {
                if (!SeduceTones.Contains(line.Tones[i]))
                {
                    Add(line, RuleCatalog.R11, "seduce tone '" + line.Tones[i] + "' is not allowed", violations);
                }
            }
        }

        private static void CheckTrustWindow(CorpusLine line, List<Violation> violations)
        {
            if (line.HasMinTrust && OutOfRange(line.MinTrust))
            {
                Add(line, RuleCatalog.R12, "minTrust " + Format(line.MinTrust) + " is outside -100..100", violations);
            }

            if (line.HasMaxTrust && OutOfRange(line.MaxTrust))
            {
                Add(line, RuleCatalog.R12, "maxTrust " + Format(line.MaxTrust) + " is outside -100..100", violations);
            }

            if (line.HasMinTrust && line.HasMaxTrust && line.MinTrust > line.MaxTrust)
            {
                Add(line, RuleCatalog.R12, "minTrust " + Format(line.MinTrust) + " > maxTrust " +
                    Format(line.MaxTrust), violations);
            }
        }

        public static bool IsTrustWindowSane(bool hasMin, int min, bool hasMax, int max)
        {
            if (hasMin && (min < -100 || min > 100))
            {
                return false;
            }

            if (hasMax && (max < -100 || max > 100))
            {
                return false;
            }

            return !(hasMin && hasMax && min > max);
        }

        private static bool OutOfRange(int value)
        {
            return value < -100 || value > 100;
        }

        private static string Format(int value)
        {
            return value.ToString(CultureInfo.InvariantCulture);
        }

        private static void Add(CorpusLine line, string rule, string detail, List<Violation> violations)
        {
            violations.Add(new Violation(rule, Severities.Error, line.Id, line.File, detail));
        }

        private enum FieldKind
        {
            String = 0,
            StringArray = 1,
            IntOrNull = 2,
            Int = 3
        }

        private sealed class SchemaField
        {
            public SchemaField(string name, FieldKind kind)
            {
                Name = name;
                Kind = kind;
            }

            public string Name { get; private set; }

            public FieldKind Kind { get; private set; }
        }
    }
}

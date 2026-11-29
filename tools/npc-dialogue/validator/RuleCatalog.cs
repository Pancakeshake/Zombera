// Stable rule ids, severities and one-line descriptions for the corpus validator (PLAN 8).
namespace NpcDialogue.Validator
{
    public sealed class RuleInfo
    {
        public RuleInfo(string id, string severity, string title, string description)
        {
            Id = id;
            Severity = severity;
            Title = title;
            Description = description;
        }

        public string Id { get; private set; }

        public string Severity { get; private set; }

        public string Title { get; private set; }

        public string Description { get; private set; }

        public bool IsError
        {
            get { return Severity == Severities.Error; }
        }
    }

    public static class Severities
    {
        public const string Error = "ERROR";
        public const string Warning = "WARN";
    }

    public static class RuleCatalog
    {
        public const string R01 = "R01";
        public const string R02 = "R02";
        public const string R03 = "R03";
        public const string R04 = "R04";
        public const string R05 = "R05";
        public const string R06 = "R06";
        public const string R07 = "R07";
        public const string R08 = "R08";
        public const string R09 = "R09";
        public const string R10 = "R10";
        public const string R11 = "R11";
        public const string R12 = "R12";
        public const string R13 = "R13";
        public const string R14 = "R14";
        public const string R15 = "R15";

        public static readonly RuleInfo[] All =
        {
            new RuleInfo(R01, Severities.Error, "Schema", "all ten fields present with the right type"),
            new RuleInfo(R02, Severities.Error, "Unique id", "id unique across all files"),
            new RuleInfo(R03, Severities.Error, "Id shape", "id matches dlg.<option>.<outcome>.<nnn> and the line's option/outcome"),
            new RuleInfo(R04, Severities.Error, "Enums", "option/outcome/voice/tone/traits from the enums; tone 1-2; traitsAny 0-3"),
            new RuleInfo(R05, Severities.Error, "Tokens", "tokens subset of {name,npc,place,item,amount}; braces balanced"),
            new RuleInfo(R06, Severities.Error, "Cell tokens", "{amount} required in beg.accept/beg.crit_success; only beg/threaten/trade may use it"),
            new RuleInfo(R07, Severities.Error, "Name gating", "{name} only when minTrust >= 10"),
            new RuleInfo(R08, Severities.Error, "Length", "4-22 words and <= 140 characters"),
            new RuleInfo(R09, Severities.Error, "Duplicates", "exact, normalised, first-4-words, or trigram Jaccard >= 0.8"),
            new RuleInfo(R10, Severities.Error, "Deny list", "banned words; seduce additionally bans body/contact words"),
            new RuleInfo(R11, Severities.Error, "Seduce tone", "seduce tones subset of {flirty,warm,wry,cold,tired}"),
            new RuleInfo(R12, Severities.Error, "Trust window", "minTrust <= maxTrust when both set; both in -100..100"),
            new RuleInfo(R13, Severities.Warning, "Coverage", "cell/voice coverage; a cell with < 12 lines escalates to ERROR"),
            new RuleInfo(R14, Severities.Warning, "Token share", "at least 20% of corpus lines use a token"),
            new RuleInfo(R15, Severities.Error, "Branch refs", "every cell the conversation code can request has at least one line")
        };

        public static RuleInfo Get(string id)
        {
            for (int i = 0; i < All.Length; i++)
            {
                if (All[i].Id == id)
                {
                    return All[i];
                }
            }

            return null;
        }
    }
}

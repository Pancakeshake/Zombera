// Lenient in-memory view of one JSON line. The raw SocialJsonValue is kept so R01 can inspect
// field presence/type exactly; everything else is the best-effort value the rules need.
using System;
using Zombera.Social;

namespace NpcDialogue.Validator
{
    public sealed class CorpusLine
    {
        public string File = string.Empty;
        public int Index;
        public SocialJsonValue Node;

        public string Id = string.Empty;
        public string OptionText = string.Empty;
        public string OutcomeText = string.Empty;
        public string VoiceText = string.Empty;
        public string Text = string.Empty;
        public string[] Traits = Array.Empty<string>();
        public string[] Tones = Array.Empty<string>();
        public string[] Factions = Array.Empty<string>();

        public bool HasOption;
        public SocialOptionId Option;
        public bool HasOutcome;
        public LineOutcome Outcome;

        public bool HasMinTrust;
        public int MinTrust;
        public bool HasMaxTrust;
        public int MaxTrust;

        public bool HasWeight;
        public int Weight = 1;

        public TokenScanResult Tokens = new TokenScanResult();

        public string Cell
        {
            get
            {
                return HasOption && HasOutcome
                    ? SocialEnumText.Option(Option) + "." + SocialEnumText.LineOutcomeText(Outcome)
                    : "(unparsed)";
            }
        }
    }
}

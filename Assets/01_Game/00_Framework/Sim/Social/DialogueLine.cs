// One authored dialogue line (PLAN 5f): option x outcome cell, trust window, trait/voice scoring inputs, weight, npcKeys.
namespace Zombera.Social
{
    public sealed class DialogueLine
    {
        public string Id = string.Empty;
        public SocialOptionId Option;
        public LineOutcome Outcome;
        public string Text = string.Empty;
        public string[] TraitsAny = new string[0];
        public NpcVoiceRegister Voice;
        public string[] Tone = new string[0];
        public int MinTrust;
        public int MaxTrust;
        public bool HasMinTrust;
        public bool HasMaxTrust;
        public int Weight = 1;

        /// <summary>Authored-only lines: when non-empty the line is never selected for a generated NPC.</summary>
        public string[] NpcKeys = new string[0];
        /// <summary>FactionIds values this line is written for; empty fits any faction. A matching line beats an untagged one.</summary>
        public string[] FactionsAny = new string[0];

        public bool IsInTrustWindow(int trust)
        {
            if (HasMinTrust && trust < MinTrust)
            {
                return false;
            }

            return !HasMaxTrust || trust <= MaxTrust;
        }
    }
}

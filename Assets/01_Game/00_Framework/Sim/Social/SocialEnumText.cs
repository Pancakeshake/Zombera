// Wire strings for every enum the JSON data files (options.json, lines.json, profile JSON) can name.
using System;

namespace Zombera.Social
{
    public static class SocialEnumText
    {
        public static string Option(SocialOptionId id)
        {
            switch (id)
            {
                case SocialOptionId.Greet: return "greet";
                case SocialOptionId.Follow: return "follow";
                case SocialOptionId.Beg: return "beg";
                case SocialOptionId.Recruit: return "recruit";
                case SocialOptionId.Seduce: return "seduce";
                case SocialOptionId.Bye: return "bye";
                case SocialOptionId.Trade: return "trade";
                case SocialOptionId.Info: return "info";
                case SocialOptionId.Rumour: return "rumour";
                case SocialOptionId.Threaten: return "threaten";
                case SocialOptionId.PoliceSurrender: return "police_surrender";
                case SocialOptionId.PoliceBribe: return "police_bribe";
                case SocialOptionId.PoliceTalkDown: return "police_talk_down";
                case SocialOptionId.PoliceIntimidate: return "police_intimidate";
                case SocialOptionId.PoliceFlee: return "police_flee";
                default: return string.Empty;
            }
        }

        public static bool TryParseOption(string text, out SocialOptionId id)
        {
            id = SocialOptionId.Greet;
            if (text == null)
            {
                return false;
            }

            switch (text)
            {
                case "greet": id = SocialOptionId.Greet; return true;
                case "follow": id = SocialOptionId.Follow; return true;
                case "beg": id = SocialOptionId.Beg; return true;
                case "recruit": id = SocialOptionId.Recruit; return true;
                case "seduce": id = SocialOptionId.Seduce; return true;
                case "bye": id = SocialOptionId.Bye; return true;
                case "trade": id = SocialOptionId.Trade; return true;
                case "info": id = SocialOptionId.Info; return true;
                case "rumour": id = SocialOptionId.Rumour; return true;
                case "threaten": id = SocialOptionId.Threaten; return true;
                case "police_surrender": id = SocialOptionId.PoliceSurrender; return true;
                case "police_bribe": id = SocialOptionId.PoliceBribe; return true;
                case "police_talk_down": id = SocialOptionId.PoliceTalkDown; return true;
                case "police_intimidate": id = SocialOptionId.PoliceIntimidate; return true;
                case "police_flee": id = SocialOptionId.PoliceFlee; return true;
                default: return false;
            }
        }

        public static string Outcome(SocialOutcome outcome)
        {
            switch (outcome)
            {
                case SocialOutcome.CritSuccess: return "crit_success";
                case SocialOutcome.Success: return "accept";
                case SocialOutcome.Fail: return "refuse";
                default: return "crit_fail";
            }
        }

        public static bool TryParseOutcome(string text, out SocialOutcome outcome)
        {
            outcome = SocialOutcome.Success;
            if (text == null)
            {
                return false;
            }

            switch (text)
            {
                case "crit_success": outcome = SocialOutcome.CritSuccess; return true;
                case "accept": outcome = SocialOutcome.Success; return true;
                case "refuse": outcome = SocialOutcome.Fail; return true;
                case "crit_fail": outcome = SocialOutcome.CritFail; return true;
                default: return false;
            }
        }

        public static string LineOutcomeText(LineOutcome outcome)
        {
            switch (outcome)
            {
                case LineOutcome.Open: return "open";
                case LineOutcome.Accept: return "accept";
                case LineOutcome.Refuse: return "refuse";
                case LineOutcome.Angry: return "angry";
                case LineOutcome.Scared: return "scared";
                case LineOutcome.CritSuccess: return "crit_success";
                case LineOutcome.CritFail: return "crit_fail";
                default: return "bye";
            }
        }

        public static bool TryParseLineOutcome(string text, out LineOutcome outcome)
        {
            outcome = LineOutcome.Open;
            if (text == null)
            {
                return false;
            }

            switch (text)
            {
                case "open": outcome = LineOutcome.Open; return true;
                case "accept": outcome = LineOutcome.Accept; return true;
                case "refuse": outcome = LineOutcome.Refuse; return true;
                case "angry": outcome = LineOutcome.Angry; return true;
                case "scared": outcome = LineOutcome.Scared; return true;
                case "crit_success": outcome = LineOutcome.CritSuccess; return true;
                case "crit_fail": outcome = LineOutcome.CritFail; return true;
                case "bye": outcome = LineOutcome.Bye; return true;
                default: return false;
            }
        }

        /// <summary>Success/fail outcome + fail flavour to the line pool the selector reads.</summary>
        public static LineOutcome ForResult(SocialOutcome outcome, FailFlavour flavour)
        {
            switch (outcome)
            {
                case SocialOutcome.CritSuccess:
                    return LineOutcome.CritSuccess;
                case SocialOutcome.Success:
                    return LineOutcome.Accept;
                case SocialOutcome.CritFail:
                    return flavour == FailFlavour.Refuse ? LineOutcome.CritFail : FlavourToLine(flavour);
                default:
                    return FlavourToLine(flavour);
            }
        }

        public static LineOutcome FlavourToLine(FailFlavour flavour)
        {
            switch (flavour)
            {
                case FailFlavour.Angry: return LineOutcome.Angry;
                case FailFlavour.Scared: return LineOutcome.Scared;
                default: return LineOutcome.Refuse;
            }
        }

        public static string Stage(RelationshipStage stage)
        {
            switch (stage)
            {
                case RelationshipStage.Acquaintance: return "Acquaintance";
                case RelationshipStage.Friendly: return "Friendly";
                case RelationshipStage.Close: return "Close";
                case RelationshipStage.Devoted: return "Devoted";
                default: return "Stranger";
            }
        }

        public static bool TryParseStage(string text, out RelationshipStage stage)
        {
            stage = RelationshipStage.Stranger;
            if (text == null)
            {
                return false;
            }

            switch (text.ToLowerInvariant())
            {
                case "stranger": stage = RelationshipStage.Stranger; return true;
                case "acquaintance": stage = RelationshipStage.Acquaintance; return true;
                case "friendly": stage = RelationshipStage.Friendly; return true;
                case "close": stage = RelationshipStage.Close; return true;
                case "devoted": stage = RelationshipStage.Devoted; return true;
                default: return false;
            }
        }

        public static string Sex(NpcSex sex)
        {
            return sex == NpcSex.Female ? "female" : "male";
        }

        public static bool TryParseSex(string text, out NpcSex sex)
        {
            sex = NpcSex.Male;
            if (string.Equals(text, "female", StringComparison.OrdinalIgnoreCase))
            {
                sex = NpcSex.Female;
                return true;
            }

            return string.Equals(text, "male", StringComparison.OrdinalIgnoreCase);
        }

        public static string SeedSource(NpcSeedSource source)
        {
            switch (source)
            {
                case NpcSeedSource.Survivor: return "survivor";
                case NpcSeedSource.Crowd: return "crowd";
                case NpcSeedSource.Authored: return "authored";
                default: return "population";
            }
        }

        public static bool TryParseSeedSource(string text, out NpcSeedSource source)
        {
            source = NpcSeedSource.Population;
            if (text == null)
            {
                return false;
            }

            switch (text)
            {
                case "population": source = NpcSeedSource.Population; return true;
                case "survivor": source = NpcSeedSource.Survivor; return true;
                case "crowd": source = NpcSeedSource.Crowd; return true;
                case "authored": source = NpcSeedSource.Authored; return true;
                default: return false;
            }
        }

        public static string VoiceRegister(NpcVoiceRegister register)
        {
            switch (register)
            {
                case NpcVoiceRegister.Street: return "street";
                case NpcVoiceRegister.Folksy: return "folksy";
                case NpcVoiceRegister.Formal: return "formal";
                case NpcVoiceRegister.Any: return "any";
                default: return "plain";
            }
        }

        public static bool TryParseVoiceRegister(string text, out NpcVoiceRegister register)
        {
            register = NpcVoiceRegister.Plain;
            if (text == null)
            {
                return false;
            }

            switch (text)
            {
                case "plain": register = NpcVoiceRegister.Plain; return true;
                case "street": register = NpcVoiceRegister.Street; return true;
                case "folksy": register = NpcVoiceRegister.Folksy; return true;
                case "formal": register = NpcVoiceRegister.Formal; return true;
                case "any": register = NpcVoiceRegister.Any; return true;
                default: return false;
            }
        }

        public static string Verbosity(NpcVerbosity verbosity)
        {
            switch (verbosity)
            {
                case NpcVerbosity.Terse: return "terse";
                case NpcVerbosity.Chatty: return "chatty";
                default: return "normal";
            }
        }

        public static bool TryParseVerbosity(string text, out NpcVerbosity verbosity)
        {
            verbosity = NpcVerbosity.Normal;
            if (text == null)
            {
                return false;
            }

            switch (text)
            {
                case "terse": verbosity = NpcVerbosity.Terse; return true;
                case "normal": verbosity = NpcVerbosity.Normal; return true;
                case "chatty": verbosity = NpcVerbosity.Chatty; return true;
                default: return false;
            }
        }

        public static string Effect(SocialEffect effect)
        {
            switch (effect)
            {
                case SocialEffect.Follow: return "Follow";
                case SocialEffect.Recruit: return "Recruit";
                case SocialEffect.GiveCash: return "GiveCash";
                case SocialEffect.Flee: return "Flee";
                case SocialEffect.EndTalk: return "EndTalk";
                case SocialEffect.Trade: return "Trade";
                default: return "None";
            }
        }

        public static bool TryParseEffect(string text, out SocialEffect effect)
        {
            effect = SocialEffect.None;
            if (text == null)
            {
                return false;
            }

            switch (text)
            {
                case "None": effect = SocialEffect.None; return true;
                case "Follow": effect = SocialEffect.Follow; return true;
                case "Recruit": effect = SocialEffect.Recruit; return true;
                case "GiveCash": effect = SocialEffect.GiveCash; return true;
                case "Flee": effect = SocialEffect.Flee; return true;
                case "EndTalk": effect = SocialEffect.EndTalk; return true;
                case "Trade": effect = SocialEffect.Trade; return true;
                default: return false;
            }
        }

        public static string Skill(SocialSkillId skill)
        {
            switch (skill)
            {
                case SocialSkillId.Negotiation: return "negotiation";
                case SocialSkillId.Charm: return "charm";
                case SocialSkillId.Intimidation: return "intimidation";
                default: return "leadership";
            }
        }

        public static bool TryParseSkill(string text, out SocialSkillId skill)
        {
            skill = SocialSkillId.Leadership;
            if (text == null)
            {
                return false;
            }

            switch (text)
            {
                case "leadership": skill = SocialSkillId.Leadership; return true;
                case "negotiation": skill = SocialSkillId.Negotiation; return true;
                case "charm": skill = SocialSkillId.Charm; return true;
                case "intimidation": skill = SocialSkillId.Intimidation; return true;
                default: return false;
            }
        }

        public static bool TryParseStateField(string text, out SocialStateField field)
        {
            field = SocialStateField.Trust;
            if (text == null)
            {
                return false;
            }

            switch (text)
            {
                case "trust": field = SocialStateField.Trust; return true;
                case "fear": field = SocialStateField.Fear; return true;
                case "mood": field = SocialStateField.Mood; return true;
                case "attraction": field = SocialStateField.Attraction; return true;
                case "annoyance": field = SocialStateField.Annoyance; return true;
                default: return false;
            }
        }

        public static string LockReason(SocialLockReason reason)
        {
            switch (reason)
            {
                case SocialLockReason.NeedsTrust: return "Needs trust";
                case SocialLockReason.NotYet: return "Not yet";
                case SocialLockReason.AskedToday: return "Asked today";
                case SocialLockReason.SquadFull: return "Squad full";
                case SocialLockReason.NotOpenToThat: return "Not open to that";
                case SocialLockReason.YouAreArmed: return "You're armed";
                case SocialLockReason.Hidden: return string.Empty;
                default: return string.Empty;
            }
        }
    }
}

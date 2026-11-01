// Parses Resources/Zombera/Dialogue/options*.json into ordered SocialOptionDefinition objects.
using System;
using System.Collections.Generic;
using System.Globalization;

namespace Zombera.Social
{
    public sealed class SocialOptionCatalog
    {
        private const int OptionSlots = (int)SocialOptionId.PoliceFlee + 1;

        private readonly SocialOptionDefinition[] _byId = new SocialOptionDefinition[OptionSlots];

        public SocialOptionCatalog(SocialOptionDefinition[] options)
        {
            if (options == null)
            {
                throw new ArgumentNullException(nameof(options));
            }

            Options = options;
            for (int i = 0; i < options.Length; i++)
            {
                SocialOptionDefinition definition = options[i];
                if (definition == null)
                {
                    throw new FormatException("Null social option definition at index " + i.ToString(CultureInfo.InvariantCulture) + ".");
                }

                if (_byId[(int)definition.Id] != null)
                {
                    throw new FormatException("Duplicate social option id '" + SocialEnumText.Option(definition.Id) + "'.");
                }

                _byId[(int)definition.Id] = definition;
            }
        }

        public SocialOptionDefinition[] Options { get; private set; }

        public int Count
        {
            get { return Options == null ? 0 : Options.Length; }
        }

        public SocialOptionDefinition Get(SocialOptionId id)
        {
            SocialOptionDefinition definition = _byId[(int)id];
            if (definition == null)
            {
                throw new InvalidOperationException("Social option '" + SocialEnumText.Option(id) + "' is not loaded.");
            }

            return definition;
        }

        public bool TryGet(SocialOptionId id, out SocialOptionDefinition definition)
        {
            definition = _byId[(int)id];
            return definition != null;
        }

        public static SocialOptionCatalog Parse(string json)
        {
            SocialJsonValue root = SocialJson.Parse(json);
            if (root.Kind != SocialJsonKind.Array)
            {
                throw new FormatException("options.json root must be an array.");
            }

            var options = new SocialOptionDefinition[root.Count];
            for (int i = 0; i < root.Count; i++)
            {
                options[i] = ParseOption(root[i]);
            }

            Array.Sort(options, CompareByOrder);
            return new SocialOptionCatalog(options);
        }

        /// <summary>
        /// Combines several options files into one catalog, e.g. options.json + options.police.json.
        /// Every file is parsed with the same schema and the result is sorted by order; a duplicate id
        /// across (or inside) the files is a FormatException, never a silent last-one-wins.
        /// </summary>
        public static SocialOptionCatalog Merge(params string[] jsonTexts)
        {
            if (jsonTexts == null)
            {
                throw new ArgumentNullException(nameof(jsonTexts));
            }

            var combined = new List<SocialOptionDefinition>();
            for (int file = 0; file < jsonTexts.Length; file++)
            {
                if (jsonTexts[file] == null)
                {
                    throw new ArgumentNullException(nameof(jsonTexts), "Null options JSON at index " + file.ToString(CultureInfo.InvariantCulture) + ".");
                }

                SocialOptionCatalog parsed = Parse(jsonTexts[file]);
                for (int i = 0; i < parsed.Options.Length; i++)
                {
                    combined.Add(parsed.Options[i]);
                }
            }

            SocialOptionDefinition[] options = combined.ToArray();
            Array.Sort(options, CompareByOrder);
            return new SocialOptionCatalog(options);
        }

        private static int CompareByOrder(SocialOptionDefinition left, SocialOptionDefinition right)
        {
            int byOrder = left.Order.CompareTo(right.Order);
            return byOrder != 0 ? byOrder : left.Id.CompareTo(right.Id);
        }

        private static SocialOptionDefinition ParseOption(SocialJsonValue node)
        {
            if (node == null || node.Kind != SocialJsonKind.Object)
            {
                throw new FormatException("Each social option must be an object.");
            }

            string idText = node.GetString("id", null);
            SocialOptionId id;
            if (idText == null || !SocialEnumText.TryParseOption(idText, out id))
            {
                throw new FormatException("Unknown social option id '" + (idText ?? "<missing>") + "'.");
            }

            var definition = new SocialOptionDefinition
            {
                Id = id,
                Label = node.GetString("label", idText),
                Icon = node.GetString("icon", string.Empty),
                Order = node.GetInt("order", (int)id),
                Roles = node.GetStringArray("roles"),
                BaseChance = node.GetInt("baseChance", 0),
                CritBand = node.GetFloat("critBand", SocialTuning.DefaultCritBand),
                NoCheck = node.GetBool("noCheck", false),
                RequiresBody = node.GetBool("requiresBody", false)
            };

            definition.Skills = ParseSkills(GetObject(node, "skills"));
            ParseModifiers(GetObject(node, "modifiers"), definition);
            definition.Requirements = ParseRequirements(GetObject(node, "requirements"));
            definition.Consequences = ParseConsequences(GetObject(node, "consequences"));
            definition.ResistKind = ParseResist(node.GetString("resistStat", null));
            return definition;
        }

        private static SocialJsonValue GetObject(SocialJsonValue node, string name)
        {
            SocialJsonValue value = node.Get(name);
            return value != null && value.Kind == SocialJsonKind.Object ? value : null;
        }

        private static SocialSkillWeight[] ParseSkills(SocialJsonValue node)
        {
            if (node == null)
            {
                return new SocialSkillWeight[0];
            }

            var skills = new SocialSkillWeight[node.Count];
            for (int i = 0; i < node.Count; i++)
            {
                SocialJsonMember member = node.Members[i];
                SocialSkillId skill;
                if (!SocialEnumText.TryParseSkill(member.Name, out skill))
                {
                    throw new FormatException("Unknown skill key '" + member.Name + "' in option skills.");
                }

                skills[i] = new SocialSkillWeight { Skill = skill, Weight = member.Value.AsFloat(0f) };
            }

            return skills;
        }

        private static void ParseModifiers(SocialJsonValue node, SocialOptionDefinition definition)
        {
            if (node == null)
            {
                return;
            }

            definition.TrustWeight = node.GetFloat("trust", 0f);
            definition.FearWeight = node.GetFloat("fear", 0f);
            definition.MoodWeight = node.GetFloat("mood", 0f);
            definition.AttractionWeight = node.GetFloat("attraction", 0f);
            definition.WealthWeight = node.GetFloat("wealth", 0f);
            definition.HungerWeight = node.GetFloat("hunger", 0f);
            definition.WealthCenter = node.GetInt("wealthCenter", 0);
            definition.FearWeightIfZombiesNear30 = node.GetFloat("fearZombies30", 0f);
            definition.StageDeltas = ParseStageDeltas(GetObject(node, "stageDeltas"));
            definition.TraitDeltas = ParseTraitDeltas(GetObject(node, "traitDeltas"));
            definition.TraitDeltasIfZombiesNear30 = ParseTraitDeltas(GetObject(node, "traitDeltasIfZombies30"));
            definition.ArmedDelta = node.GetInt("armedDelta", 0);
            definition.DrawnDelta = node.GetInt("drawnDelta", 0);
            definition.AimingDelta = node.GetInt("aimingDelta", 0);
            definition.WitnessedTheftDelta = node.GetInt("witnessedTheftDelta", 0);
            definition.AlreadyFollowingDelta = node.GetInt("alreadyFollowing", 0);
            definition.PlayerOwnsHomeDelta = node.GetInt("playerOwnsHome", 0);
            definition.FearAtLeast50Delta = node.GetInt("fearAtLeast50", 0);
            definition.FearAtLeast60Delta = node.GetInt("fearAtLeast60", 0);
            definition.HungerAtLeast70Delta = node.GetInt("hungerAtLeast70", 0);
            definition.FactionStandingWeight = node.GetFloat("factionStanding", 0f);
        }

        private static SocialStageDelta[] ParseStageDeltas(SocialJsonValue node)
        {
            if (node == null)
            {
                return new SocialStageDelta[0];
            }

            var deltas = new SocialStageDelta[node.Count];
            for (int i = 0; i < node.Count; i++)
            {
                SocialJsonMember member = node.Members[i];
                RelationshipStage stage;
                if (!SocialEnumText.TryParseStage(member.Name, out stage))
                {
                    throw new FormatException("Unknown relationship stage '" + member.Name + "' in stageDeltas.");
                }

                deltas[i] = new SocialStageDelta { Stage = stage, Delta = member.Value.AsInt(0) };
            }

            return deltas;
        }

        private static SocialTraitDelta[] ParseTraitDeltas(SocialJsonValue node)
        {
            if (node == null)
            {
                return new SocialTraitDelta[0];
            }

            var deltas = new SocialTraitDelta[node.Count];
            for (int i = 0; i < node.Count; i++)
            {
                SocialJsonMember member = node.Members[i];
                int traitIndex = TraitTable.IndexOf(member.Name);
                if (traitIndex < 0)
                {
                    throw new FormatException("Unknown trait '" + member.Name + "' in traitDeltas.");
                }

                deltas[i] = new SocialTraitDelta { TraitIndex = traitIndex, Delta = member.Value.AsInt(0) };
            }

            return deltas;
        }

        private static SocialRequirements ParseRequirements(SocialJsonValue node)
        {
            var requirements = new SocialRequirements
            {
                MinTrust = SocialTuning.NoTrustGate,
                MinStage = RelationshipStage.Stranger,
                CooldownDays = 0,
                MinWantedStars = SocialTuning.MinWantedStars,
                MaxWantedStars = SocialTuning.MaxWantedStars
            };

            if (node == null)
            {
                return requirements;
            }

            requirements.MinTrust = node.GetInt("minTrust", SocialTuning.NoTrustGate);
            requirements.CooldownDays = node.GetInt("cooldownDays", 0);
            requirements.AdultOnly = node.GetBool("adultOnly", false);
            requirements.SquadCapacity = node.GetBool("squadCapacity", false);
            requirements.RomanceOpen = node.GetBool("romanceOpen", false);
            requirements.MinWantedStars = node.GetInt("minWantedStars", SocialTuning.MinWantedStars);
            requirements.MaxWantedStars = node.GetInt("maxWantedStars", SocialTuning.MaxWantedStars);
            requirements.RequiresCurrency = node.GetBool("requiresCurrency", false);
            RelationshipStage stage;
            if (SocialEnumText.TryParseStage(node.GetString("minStage", null), out stage))
            {
                requirements.MinStage = stage;
            }

            return requirements;
        }

        private static SocialConsequence[] ParseConsequences(SocialJsonValue node)
        {
            var consequences = new SocialConsequence[4];
            for (int i = 0; i < consequences.Length; i++)
            {
                consequences[i] = new SocialConsequence();
            }

            if (node == null)
            {
                return consequences;
            }

            for (int i = 0; i < consequences.Length; i++)
            {
                var outcome = (SocialOutcome)i;
                SocialJsonValue entry = node.Get(SocialEnumText.Outcome(outcome));
                if (entry != null && entry.Kind == SocialJsonKind.Object)
                {
                    consequences[i] = ParseConsequence(entry);
                }
            }

            return consequences;
        }

        private static SocialConsequence ParseConsequence(SocialJsonValue node)
        {
            var consequence = new SocialConsequence
            {
                StateDeltas = ParseStateDeltas(GetObject(node, "stateDeltas")),
                StandingDelta = node.GetInt("standingDelta", 0),
                Xp = ParseXp(GetObject(node, "xp")),
                SetRefusedUntilDays = node.GetInt("setRefusedUntilDays", 0)
            };

            SocialEffect effect;
            consequence.Effect = SocialEnumText.TryParseEffect(node.GetString("effect", null), out effect)
                ? effect
                : SocialEffect.None;
            return consequence;
        }

        private static SocialStateDelta[] ParseStateDeltas(SocialJsonValue node)
        {
            if (node == null)
            {
                return new SocialStateDelta[0];
            }

            var deltas = new SocialStateDelta[node.Count];
            for (int i = 0; i < node.Count; i++)
            {
                SocialJsonMember member = node.Members[i];
                SocialStateField field;
                if (!SocialEnumText.TryParseStateField(member.Name, out field))
                {
                    throw new FormatException("Unknown state field '" + member.Name + "' in stateDeltas.");
                }

                deltas[i] = new SocialStateDelta { Field = field, Delta = member.Value.AsInt(0) };
            }

            return deltas;
        }

        private static SocialXpAward[] ParseXp(SocialJsonValue node)
        {
            if (node == null)
            {
                return new SocialXpAward[0];
            }

            var awards = new SocialXpAward[node.Count];
            for (int i = 0; i < node.Count; i++)
            {
                SocialJsonMember member = node.Members[i];
                SocialSkillId skill;
                if (!SocialEnumText.TryParseSkill(member.Name, out skill))
                {
                    throw new FormatException("Unknown skill key '" + member.Name + "' in xp.");
                }

                awards[i] = new SocialXpAward { Skill = skill, Amount = member.Value.AsInt(0) };
            }

            return awards;
        }

        private static SocialResistKind ParseResist(string text)
        {
            if (text == null)
            {
                return SocialResistKind.None;
            }

            switch (text)
            {
                case "negotiation":
                    return SocialResistKind.Negotiation;
                case "perception":
                    return SocialResistKind.Perception;
                default:
                    throw new FormatException("Unknown resistStat '" + text + "'.");
            }
        }
    }
}

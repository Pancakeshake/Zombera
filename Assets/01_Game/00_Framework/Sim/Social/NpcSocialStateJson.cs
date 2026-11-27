// One touched-NPC save entry: the same field set the world store writes, plus the idle-decay clock.
namespace Zombera.Social
{
    /// <summary>
    /// Deterministic JSON for a single <c>touched[]</c> entry. Older saves have no <c>lastContactDay</c>;
    /// it then loads as -1 (never contacted, no decay), so a legacy blob stays valid.
    /// </summary>
    public static class NpcSocialStateJson
    {
        public const string LastContactDayField = "lastContactDay";

        public static void Write(SocialJsonWriter writer, NpcSocialState state)
        {
            writer.BeginObject();
            writer.WriteName("npcKey");
            writer.WriteValue(state.Key.Format());
            writer.WriteName("trust");
            writer.WriteValue(state.Trust);
            writer.WriteName("fear");
            writer.WriteValue(state.Fear);
            writer.WriteName("mood");
            writer.WriteValue(state.Mood);
            writer.WriteName("attraction");
            writer.WriteValue(state.Attraction);
            writer.WriteName("relationshipStage");
            writer.WriteValue(SocialEnumText.Stage(state.Stage));
            writer.WriteName("followerUntilGameHour");
            writer.WriteValue(state.FollowerUntilGameHour);
            writer.WriteName("lastBegDay");
            writer.WriteValue(state.LastBegDay);
            writer.WriteName("lastRecruitAskDay");
            writer.WriteValue(state.LastRecruitAskDay);
            writer.WriteName("lastSeduceDay");
            writer.WriteValue(state.LastSeduceDay);
            writer.WriteName("refusedRecruitUntilDay");
            writer.WriteValue(state.RefusedRecruitUntilDay);
            writer.WriteName("annoyance");
            writer.WriteValue(state.Annoyance);
            writer.WriteName("timesTalked");
            writer.WriteValue(state.TimesTalked);
            writer.WriteName("seduceSuccesses");
            writer.WriteValue(state.SeduceSuccesses);
            writer.WriteName("knownName");
            writer.WriteValue(state.KnownName);
            writer.WriteName(LastContactDayField);
            writer.WriteValue(state.LastContactDay);
            writer.EndObject();
        }

        public static string Write(NpcSocialState state)
        {
            var writer = new SocialJsonWriter();
            Write(writer, state);
            return writer.ToJson();
        }

        public static NpcSocialState Read(SocialJsonValue node, in NpcKey key)
        {
            var state = new NpcSocialState
            {
                Key = key,
                Trust = node.GetInt("trust", 0),
                Fear = node.GetInt("fear", 0),
                Mood = node.GetInt("mood", 0),
                Attraction = node.GetInt("attraction", 0),
                FollowerUntilGameHour = node.GetFloat("followerUntilGameHour", 0f),
                LastBegDay = node.GetInt("lastBegDay", -1),
                LastRecruitAskDay = node.GetInt("lastRecruitAskDay", -1),
                LastSeduceDay = node.GetInt("lastSeduceDay", -1),
                RefusedRecruitUntilDay = node.GetInt("refusedRecruitUntilDay", -1),
                Annoyance = node.GetInt("annoyance", 0),
                TimesTalked = node.GetInt("timesTalked", 0),
                SeduceSuccesses = node.GetInt("seduceSuccesses", 0),
                KnownName = node.GetBool("knownName", false),
                LastContactDay = node.GetInt(LastContactDayField, -1)
            };

            RelationshipStage stage;
            if (SocialEnumText.TryParseStage(node.GetString("relationshipStage", null), out stage))
            {
                state.Stage = stage;
            }

            state.Clamp();
            return state;
        }

        public static NpcSocialState Read(string json, in NpcKey key)
        {
            return Read(SocialJson.Parse(json), key);
        }
    }
}

// Scope: npcKey -> NpcSocialState, captured to / restored from the GameSaveData string with the core JSON writer.
using System.Collections.Generic;

namespace Zombera.Social
{
    /// <summary>Sparse social state: only NPCs the player actually talked to are ever stored.</summary>
    public sealed class NpcSocialStateStore
    {
        public const int CurrentSchemaVersion = 1;

        private readonly Dictionary<NpcKey, NpcSocialState> _states = new Dictionary<NpcKey, NpcSocialState>(64);

        public int Count => _states.Count;

        public NpcSocialState GetOrCreate(in NpcKey key, NpcProfile profile)
        {
            if (_states.TryGetValue(key, out var existing)) return existing;

            var created = NpcSocialState.CreateDefault(key, profile);
            _states[key] = created;
            return created;
        }

        public bool TryGet(in NpcKey key, out NpcSocialState state)
        {
            return _states.TryGetValue(key, out state);
        }

        public void Clear()
        {
            _states.Clear();
        }

        /// <summary>Payload document: <c>{ "schemaVersion": 1, "touched": [ ...5b objects ] }</c>.</summary>
        public string Capture()
        {
            var writer = new SocialJsonWriter();
            writer.BeginObject();
            writer.WriteName("schemaVersion");
            writer.WriteValue(CurrentSchemaVersion);
            writer.WriteName("touched");
            writer.BeginArray();
            foreach (var pair in _states)
            {
                if (pair.Value == null) continue;
                WriteState(writer, pair.Value);
            }

            writer.EndArray();
            writer.EndObject();
            return writer.ToJson();
        }

        /// <summary>Adds the saved entries to the live store. An absent/blank payload (old save) is a no-op.</summary>
        public bool Restore(string json, out string error)
        {
            error = null;
            if (string.IsNullOrEmpty(json)) return true;

            if (!SocialJson.TryParse(json, out var root, out error))
            {
                return false;
            }

            if (root.Kind != SocialJsonKind.Object) return true;

            var version = root.GetInt("schemaVersion", CurrentSchemaVersion);
            if (version > CurrentSchemaVersion)
            {
                error = "Unsupported npcSocialState schemaVersion " + version + ".";
                return false;
            }

            var touched = root.Get("touched");
            if (touched == null || touched.Kind != SocialJsonKind.Array) return true;

            for (var i = 0; i < touched.Count; i++)
            {
                var node = touched[i];
                if (node == null || node.Kind != SocialJsonKind.Object) continue;

                NpcKey key;
                if (!NpcKey.TryParse(node.GetString("npcKey", null), out key)) continue;

                _states[key] = ReadState(key, node);
            }

            return true;
        }

        private static void WriteState(SocialJsonWriter writer, NpcSocialState state)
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
            writer.EndObject();
        }

        private static NpcSocialState ReadState(in NpcKey key, SocialJsonValue node)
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
                KnownName = node.GetBool("knownName", false)
            };

            RelationshipStage stage;
            if (SocialEnumText.TryParseStage(node.GetString("relationshipStage", null), out stage)) state.Stage = stage;

            state.Clamp();
            return state;
        }
    }
}

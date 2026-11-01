// Scope: npcKey -> NpcSocialState, captured to / restored from the GameSaveData string with the core JSON writer.
// The per-state field list lives only in NpcSocialStateJson; this store owns the envelope and nothing else.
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
                // c: states are session-only: the crowd id is a per-session counter and means nothing next run.
                if (pair.Key.Prefix == NpcKey.CrowdPrefix) continue;
                NpcSocialStateJson.Write(writer, pair.Value);
            }

            writer.EndArray();
            writer.EndObject();
            return writer.ToJson();
        }

        /// <summary>
        ///     Adds the saved entries to the live store; a caller replacing a session must <see cref="Clear" />
        ///     first, or NPCs missing from the payload keep their previous values. An absent/blank payload
        ///     (old save) adds nothing and is not an error.
        /// </summary>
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
                // Old saves may still hold c: entries; they are session-only now, so accept (never throw) and drop.
                if (key.Prefix == NpcKey.CrowdPrefix) continue;

                _states[key] = NpcSocialStateJson.Read(node, key);
            }

            return true;
        }
    }
}

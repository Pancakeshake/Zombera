// Deterministic NpcProfile <-> JSON (fixed key order, invariant culture, '\n'), used by the lab and the golden SHA.
using System;
using System.Globalization;
using System.Text;
using Zombera.Factions;

namespace Zombera.Social
{
    public static class NpcProfileJson
    {
        public const int CurrentSchemaVersion = 1;

        public static string Write(NpcProfile profile)
        {
            if (profile == null)
            {
                throw new ArgumentNullException(nameof(profile));
            }

            profile.EnsureCollections();
            var writer = new SocialJsonWriter();
            writer.BeginObject();
            writer.WriteName("schemaVersion");
            writer.WriteValue(profile.SchemaVersion);
            writer.WriteName("npcKey");
            writer.WriteValue(profile.Key.Format());
            writer.WriteName("personId");
            writer.WriteValue(profile.PersonId);
            writer.WriteName("seedSource");
            writer.WriteValue(SocialEnumText.SeedSource(profile.SeedSource));
            writer.WriteName("firstName");
            writer.WriteValue(profile.FirstName);
            writer.WriteName("lastName");
            writer.WriteValue(profile.LastName);
            writer.WriteName("nickname");
            if (profile.HasNickname)
            {
                writer.WriteValue(profile.Nickname);
            }
            else
            {
                writer.WriteNull();
            }

            writer.WriteName("age");
            writer.WriteValue(profile.Age);
            writer.WriteName("sex");
            writer.WriteValue(SocialEnumText.Sex(profile.Sex));
            writer.WriteName("occupation");
            writer.WriteValue(profile.Occupation);
            WriteStrings(writer, "traits", profile.Traits);
            WriteStrings(writer, "likes", profile.Likes);
            WriteStrings(writer, "dislikes", profile.Dislikes);
            writer.WriteName("wealth");
            writer.WriteValue(profile.Wealth);
            writer.WriteName("cash");
            writer.WriteValue(profile.Cash);
            writer.WriteName("baseStats");
            writer.BeginObject();
            writer.WriteName("trust");
            writer.WriteValue(profile.BaseStats.Trust);
            writer.WriteName("fear");
            writer.WriteValue(profile.BaseStats.Fear);
            writer.WriteName("mood");
            writer.WriteValue(profile.BaseStats.Mood);
            writer.WriteName("hunger");
            writer.WriteValue(profile.BaseStats.Hunger);
            writer.WriteName("attraction");
            writer.WriteValue(profile.BaseStats.Attraction);
            writer.EndObject();
            writer.WriteName("romanceOpen");
            writer.WriteValue(profile.RomanceOpen);
            writer.WriteName("faction");
            writer.WriteValue(profile.Faction);
            if (profile.HasFaction)
            {
                writer.WriteName("factionId");
                writer.WriteValue(profile.FactionId);
                writer.WriteName("baseTierId");
                if (string.IsNullOrEmpty(profile.BaseTierId))
                {
                    writer.WriteNull();
                }
                else
                {
                    writer.WriteValue(profile.BaseTierId);
                }

                writer.WriteName("rank");
                writer.WriteValue(FactionRankText.Format(profile.Rank));
                writer.WriteName("baseRank");
                writer.WriteValue(FactionRankText.Format(profile.BaseRank));
            }

            writer.WriteName("homeHouseId");
            writer.WriteValue(profile.HomeHouseId);
            writer.WriteName("homePlace");
            writer.WriteValue(profile.HomePlace);
            WriteStrings(writer, "backstoryHooks", profile.BackstoryHooks);
            writer.WriteName("voice");
            writer.BeginObject();
            writer.WriteName("register");
            writer.WriteValue(SocialEnumText.VoiceRegister(profile.Voice.Register));
            writer.WriteName("verbosity");
            writer.WriteValue(SocialEnumText.Verbosity(profile.Voice.Verbosity));
            writer.EndObject();
            writer.EndObject();
            return writer.ToJson() + "\n";
        }

        public static NpcProfile Read(string json)
        {
            string error;
            NpcProfile profile;
            if (!TryRead(json, out profile, out error))
            {
                throw new FormatException(error);
            }

            return profile;
        }

        public static bool TryRead(string json, out NpcProfile profile, out string error)
        {
            profile = null;
            error = null;
            SocialJsonValue root;
            if (!SocialJson.TryParse(json, out root, out error))
            {
                return false;
            }

            return TryReadValue(root, out profile, out error);
        }

        public static NpcProfile ReadValue(SocialJsonValue node)
        {
            string error;
            NpcProfile profile;
            if (!TryReadValue(node, out profile, out error))
            {
                throw new FormatException(error);
            }

            return profile;
        }

        public static bool TryReadValue(SocialJsonValue root, out NpcProfile profile, out string error)
        {
            profile = null;
            error = null;
            if (root == null || root.Kind != SocialJsonKind.Object)
            {
                error = "Profile JSON root must be an object.";
                return false;
            }

            int schemaVersion = root.GetInt("schemaVersion", CurrentSchemaVersion);
            if (schemaVersion > CurrentSchemaVersion)
            {
                error = "Unsupported profile schemaVersion " + schemaVersion.ToString(CultureInfo.InvariantCulture) + ".";
                return false;
            }

            var parsed = new NpcProfile
            {
                SchemaVersion = schemaVersion,
                PersonId = root.GetInt("personId", -1),
                FirstName = root.GetString("firstName", string.Empty),
                LastName = root.GetString("lastName", string.Empty),
                Nickname = root.GetString("nickname", null),
                Age = root.GetInt("age", 0),
                Occupation = root.GetString("occupation", string.Empty),
                Wealth = root.GetInt("wealth", 0),
                Cash = root.GetInt("cash", 0),
                RomanceOpen = root.GetBool("romanceOpen", false),
                Faction = root.GetString("faction", "civilians"),
                HomeHouseId = root.GetInt("homeHouseId", -1),
                HomePlace = root.GetString("homePlace", string.Empty),
                Traits = root.GetStringArray("traits"),
                Likes = root.GetStringArray("likes"),
                Dislikes = root.GetStringArray("dislikes"),
                BackstoryHooks = root.GetStringArray("backstoryHooks")
            };

            parsed.Key = ReadKey(root, parsed);
            ReadEnums(root, parsed);
            ReadStats(root, parsed);
            if (!TryReadFaction(root, parsed, out error))
            {
                return false;
            }

            parsed.EnsureCollections();
            profile = parsed;
            return true;
        }

        /// <summary>
        /// Key precedence: explicit npcKey &gt; authored id &gt; p:personId &gt; authored id.
        /// An `authored` profile deliberately ignores its personId: PLAN 5c/8 filter authored lines on an
        /// `a:` key, and the sample profile (Marisol Vance, personId 9001) must read as `a:marisol_vance`.
        /// The authored id is "a:" + lowercased first_last, keeping only letters/digits and folding every
        /// other run of characters to one '_' ("O'Brien" -&gt; a:o_brien), or "a:unknown" when both are empty.
        /// </summary>
        private static NpcKey ReadKey(SocialJsonValue root, NpcProfile profile)
        {
            string keyText = root.GetString("npcKey", null);
            NpcKey key;
            if (keyText != null && NpcKey.TryParse(keyText, out key))
            {
                return key;
            }

            NpcSeedSource source;
            SocialEnumText.TryParseSeedSource(root.GetString("seedSource", null), out source);
            if (source == NpcSeedSource.Authored)
            {
                return NpcKey.Authored(AuthoredId(profile.FirstName, profile.LastName));
            }

            if (profile.PersonId >= 0)
            {
                return NpcKey.Person(profile.PersonId);
            }

            return NpcKey.Authored(AuthoredId(profile.FirstName, profile.LastName));
        }

        private static string AuthoredId(string firstName, string lastName)
        {
            var builder = new StringBuilder(32);
            AppendIdPart(builder, firstName);
            AppendIdPart(builder, lastName);
            return builder.Length == 0 ? "unknown" : builder.ToString();
        }

        private static void AppendIdPart(StringBuilder builder, string part)
        {
            if (string.IsNullOrEmpty(part))
            {
                return;
            }

            int start = builder.Length;
            for (int i = 0; i < part.Length; i++)
            {
                char c = char.ToLowerInvariant(part[i]);
                bool keep = (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9');
                if (keep)
                {
                    // Join first_last lazily: the '_' only appears once the second part really has content.
                    if (builder.Length == start && start > 0)
                    {
                        builder.Append('_');
                    }

                    builder.Append(c);
                }
                else if (builder.Length > start && builder[builder.Length - 1] != '_')
                {
                    builder.Append('_');
                }
            }

            if (builder.Length > start && builder[builder.Length - 1] == '_')
            {
                builder.Length--;
            }
        }

        private static void ReadEnums(SocialJsonValue root, NpcProfile profile)
        {
            NpcSex sex;
            if (SocialEnumText.TryParseSex(root.GetString("sex", null), out sex))
            {
                profile.Sex = sex;
            }

            NpcSeedSource source;
            if (SocialEnumText.TryParseSeedSource(root.GetString("seedSource", null), out source))
            {
                profile.SeedSource = source;
            }

            SocialJsonValue voice = root.Get("voice");
            if (voice == null || voice.Kind != SocialJsonKind.Object)
            {
                return;
            }

            NpcVoiceRegister register;
            if (SocialEnumText.TryParseVoiceRegister(voice.GetString("register", null), out register))
            {
                profile.Voice.Register = register;
            }

            NpcVerbosity verbosity;
            if (SocialEnumText.TryParseVerbosity(voice.GetString("verbosity", null), out verbosity))
            {
                profile.Voice.Verbosity = verbosity;
            }
        }

        private static void ReadStats(SocialJsonValue root, NpcProfile profile)
        {
            SocialJsonValue stats = root.Get("baseStats");
            if (stats == null || stats.Kind != SocialJsonKind.Object)
            {
                return;
            }

            profile.BaseStats = new NpcBaseStats
            {
                Trust = stats.GetInt("trust", 0),
                Fear = stats.GetInt("fear", 0),
                Mood = stats.GetInt("mood", 0),
                Hunger = stats.GetInt("hunger", 0),
                Attraction = stats.GetInt("attraction", 0)
            };
        }

        private static bool TryReadFaction(SocialJsonValue root, NpcProfile profile, out string error)
        {
            error = null;
            profile.FactionId = root.GetString("factionId", null);
            profile.BaseTierId = root.GetString("baseTierId", null);
            if (!TryReadRank(root, "rank", out profile.Rank, out error))
            {
                return false;
            }

            return TryReadRank(root, "baseRank", out profile.BaseRank, out error);
        }

        private static bool TryReadRank(SocialJsonValue root, string name, out FactionRank rank, out string error)
        {
            rank = FactionRank.RankAndFile;
            error = null;
            SocialJsonValue value = root.Get(name);
            if (value == null)
            {
                return true;
            }

            string text = value.AsString(null);
            if (FactionRankText.TryParse(text, out rank))
            {
                return true;
            }

            rank = FactionRank.RankAndFile;
            error = "Invalid profile " + name + " '" + (text == null ? "null" : text) + "'.";
            return false;
        }

        private static void WriteStrings(SocialJsonWriter writer, string name, string[] values)
        {
            writer.WriteName(name);
            writer.BeginArray();
            if (values != null)
            {
                for (int i = 0; i < values.Length; i++)
                {
                    writer.WriteValue(values[i]);
                }
            }

            writer.EndArray();
        }
    }
}

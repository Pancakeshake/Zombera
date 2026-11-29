// Allocation-free line selection (PLAN 8): filter cell -> trust window -> trait/voice score -> weighted hash pick -> last-3 ring.
using System;

namespace Zombera.Social
{
    public sealed class DialogueLineSelector
    {
        private const int RingCapacity = 256;
        private const int RingSize = 3;

        // Scores are kept in half-units so the 1.5x voice factor stays integral:
        // weight x trait numerator x voice numerator, with voice match 3 and any other 2.
        private const int TraitMatchNumerator = 2;
        private const int TraitNeutralNumerator = 1;
        private const int VoiceMatchNumerator = 3;
        private const int VoiceOtherNumerator = 2;

        private readonly DialogueLineLibrary _library;
        private readonly int[] _candidates;
        private readonly int[] _scores;
        private readonly string[] _ringKeys = new string[RingCapacity];
        private readonly char[] _ringPrefixes = new char[RingCapacity];
        private readonly int[] _ringLines = new int[RingCapacity * RingSize];
        private readonly int[] _ringCounts = new int[RingCapacity];
        private readonly int[] _ringNext = new int[RingCapacity];

        public DialogueLineSelector(DialogueLineLibrary library)
        {
            if (library == null)
            {
                throw new ArgumentNullException(nameof(library));
            }

            _library = library;
            _candidates = new int[library.MaxCellSize];
            _scores = new int[library.MaxCellSize];
            for (int i = 0; i < _ringPrefixes.Length; i++)
            {
                _ringPrefixes[i] = '\0';
            }
        }

        public DialogueLineLibrary Library
        {
            get { return _library; }
        }

        /// <summary>Returns null when no line in the cell passes its filters; never allocates.</summary>
        public DialogueLine Pick(
            in NpcKey key,
            SocialOptionId option,
            LineOutcome outcome,
            NpcSocialState state,
            NpcProfile profile,
            in DialogueTokenValues tokens)
        {
            if (state == null || profile == null)
            {
                return null;
            }

            int cell = DialogueLineLibrary.CellIndex(option, outcome);
            int candidateCount = CollectCandidates(cell, key, state, profile, in tokens);
            if (candidateCount == 0)
            {
                return null;
            }

            long totalScore = ScoreCandidates(candidateCount, profile);
            ulong hash = SocialHash.OfKey(key, option, outcome, state.TimesTalked);
            int chosen = ChooseWeighted(hash, totalScore, candidateCount);
            int ring = FindOrCreateRing(key);
            chosen = ChooseUnrepeated(ring, chosen, candidateCount);
            PushRing(ring, chosen + 1);
            return _library.Lines[chosen];
        }

        /// <summary>Writes each surviving candidate's weighted score and returns their sum; never allocates.</summary>
        private long ScoreCandidates(int candidateCount, NpcProfile profile)
        {
            long total = 0;
            for (int i = 0; i < candidateCount; i++)
            {
                int score = ScoreLine(_library.Lines[_candidates[i]], profile);
                _scores[i] = score;
                total += score;
            }

            return total;
        }

        /// <summary>weight x (2 trait match | 1 generic, excluded otherwise) x (3 | 2 voice) in half-units.</summary>
        private static int ScoreLine(DialogueLine line, NpcProfile profile)
        {
            int traitNumerator = line.TraitsAny != null && line.TraitsAny.Length > 0
                ? TraitMatchNumerator
                : TraitNeutralNumerator;
            // Voice Any fits every speaker but is a non-match: it must never earn the 1.5x bonus.
            bool voiceMatch = line.Voice != NpcVoiceRegister.Any && line.Voice == profile.Voice.Register;
            int voiceNumerator = voiceMatch ? VoiceMatchNumerator : VoiceOtherNumerator;
            long scaled = (long)line.Weight * traitNumerator * voiceNumerator;
            return scaled > int.MaxValue ? int.MaxValue : (int)scaled;
        }

        /// <summary>Maps the deterministic pick hash onto [0, totalScore) and walks the cumulative scores.</summary>
        private int ChooseWeighted(ulong hash, long totalScore, int candidateCount)
        {
            long target = (long)(hash % (ulong)totalScore);
            long cumulative = 0;
            for (int i = 0; i < candidateCount; i++)
            {
                cumulative += _scores[i];
                if (target < cumulative)
                {
                    return i;
                }
            }

            return candidateCount - 1;
        }

        private int CollectCandidates(
            int cell,
            in NpcKey key,
            NpcSocialState state,
            NpcProfile profile,
            in DialogueTokenValues tokens)
        {
            int count = _library.CellCount(cell);
            int collected = 0;
            for (int i = 0; i < count; i++)
            {
                int lineIndex = _library.CellLine(cell, i);
                if (IsCandidate(_library.Lines[lineIndex], key, state, profile, in tokens))
                {
                    _candidates[collected++] = lineIndex;
                }
            }

            return KeepFactionMatched(collected);
        }

        /// <summary>Tagged candidates already match the speaker's faction, so when any survive they replace the untagged ones.</summary>
        private int KeepFactionMatched(int candidateCount)
        {
            int kept = 0;
            for (int i = 0; i < candidateCount; i++)
            {
                int lineIndex = _candidates[i];
                if (IsFactionTagged(_library.Lines[lineIndex]))
                {
                    _candidates[kept++] = lineIndex;
                }
            }

            return kept > 0 ? kept : candidateCount;
        }

        private static bool IsFactionTagged(DialogueLine line)
        {
            return line.FactionsAny != null && line.FactionsAny.Length > 0;
        }

        private static bool ContainsOrdinal(string[] values, string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return false;
            }

            for (int i = 0; i < values.Length; i++)
            {
                if (string.Equals(values[i], value, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool IsCandidate(
            DialogueLine line,
            in NpcKey key,
            NpcSocialState state,
            NpcProfile profile,
            in DialogueTokenValues tokens)
        {
            if (line.Weight <= 0 || !line.IsInTrustWindow(state.Trust))
            {
                return false;
            }

            // shortcut: exact id match, so a profile still on the obsolete "law.police" id gets no government lines; use FactionIds.Canonical if that id reappears.
            if (IsFactionTagged(line) && !ContainsOrdinal(line.FactionsAny, profile.FactionId))
            {
                return false;
            }

            if (line.NpcKeys != null && line.NpcKeys.Length > 0 && !MatchesAnyKey(line.NpcKeys, key))
            {
                return false;
            }

            if (line.TraitsAny != null && line.TraitsAny.Length > 0 && !profile.HasAnyTrait(line.TraitsAny))
            {
                return false;
            }

            return DialogueTokens.IsSatisfied(line.Text, in tokens);
        }

        private static bool MatchesAnyKey(string[] authoredKeys, in NpcKey key)
        {
            for (int i = 0; i < authoredKeys.Length; i++)
            {
                if (NpcKey.MatchesText(authoredKeys[i], key))
                {
                    return true;
                }
            }

            return false;
        }

        private int ChooseUnrepeated(int ring, int start, int candidateCount)
        {
            for (int step = 0; step < candidateCount; step++)
            {
                int candidate = _candidates[(start + step) % candidateCount];
                if (!RingContains(ring, candidate + 1))
                {
                    return candidate;
                }
            }

            // Every current candidate is in the ring. When the ring is full, reuse its oldest line;
            // otherwise the ring only holds candidates that are still the only ones available.
            if (_ringCounts[ring] >= RingSize)
            {
                return _ringLines[ring * RingSize + _ringNext[ring]] - 1;
            }

            return _candidates[start];
        }

        private int FindOrCreateRing(in NpcKey key)
        {
            int slot = (int)(SocialHash.OfKey(key) & (RingCapacity - 1));
            for (int probe = 0; probe < RingCapacity; probe++)
            {
                int index = (slot + probe) & (RingCapacity - 1);
                if (_ringKeys[index] == null)
                {
                    _ringKeys[index] = key.Value ?? string.Empty;
                    _ringPrefixes[index] = key.Prefix;
                    return index;
                }

                if (_ringPrefixes[index] == key.Prefix &&
                    string.Equals(_ringKeys[index], key.Value, StringComparison.Ordinal))
                {
                    return index;
                }
            }

            return 0;
        }

        private bool RingContains(int ring, int lineId)
        {
            int count = _ringCounts[ring];
            int baseIndex = ring * RingSize;
            for (int i = 0; i < count; i++)
            {
                if (_ringLines[baseIndex + i] == lineId)
                {
                    return true;
                }
            }

            return false;
        }

        private void PushRing(int ring, int lineId)
        {
            int baseIndex = ring * RingSize;
            int slot = _ringNext[ring];
            _ringLines[baseIndex + slot] = lineId;
            _ringNext[ring] = (slot + 1) % RingSize;
            if (_ringCounts[ring] < RingSize)
            {
                _ringCounts[ring]++;
            }
        }
    }
}

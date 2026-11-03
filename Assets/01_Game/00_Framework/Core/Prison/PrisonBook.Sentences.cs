// Scope: prison sentence timers for squad members serving a government sentence.
using System.Collections.Generic;

namespace Zombera.Prison
{
    /// <summary>Holds Person-kind prisoners in save order and squad sentences as timers only.</summary>
    public sealed partial class PrisonBook
    {
        /// <summary>A government sentence: ids and release timer only, no prisoner state.</summary>
        public struct SentenceRecord
        {
            /// <summary>Key of the sentenced squad member or person.</summary>
            public PrisonerKey Key;

            /// <summary>Stable id of the government site holding them.</summary>
            public ulong GovernmentSiteId;

            /// <summary>Cell anchor id inside the site.</summary>
            public long CellAnchor;

            /// <summary>Absolute game hour at which the sentence is served.</summary>
            public double ReleaseAtGameHour;

            /// <summary>Absolute game hour before which no escape attempt is rolled.</summary>
            public double EscapeCooldownUntilHour;
        }

        private readonly List<SentenceRecord> _sentences = new List<SentenceRecord>();
        private readonly Dictionary<PrisonerKey, int> _sentenceIndex = new Dictionary<PrisonerKey, int>();

        /// <summary>Number of sentences on file.</summary>
        public int SentenceCount
        {
            get { return _sentences.Count; }
        }

        /// <summary>Adds a sentence; refuses a duplicate key.</summary>
        public bool AddSentence(in SentenceRecord s)
        {
            if (_sentenceIndex.ContainsKey(s.Key))
            {
                return false;
            }

            _sentenceIndex.Add(s.Key, _sentences.Count);
            _sentences.Add(s);
            return true;
        }

        /// <summary>Removes a sentence with swap-remove.</summary>
        public bool RemoveSentence(PrisonerKey k)
        {
            int index;
            if (!_sentenceIndex.TryGetValue(k, out index))
            {
                return false;
            }

            var last = _sentences.Count - 1;
            _sentences[index] = _sentences[last];
            _sentences.RemoveAt(last);
            _sentenceIndex.Remove(k);
            if (index != last)
            {
                _sentenceIndex[_sentences[index].Key] = index;
            }

            return true;
        }

        /// <summary>Sentence at a storage index, copied by value.</summary>
        public SentenceRecord SentenceAt(int i)
        {
            return _sentences[i];
        }

        /// <summary>Appends keys whose release hour has arrived and returns how many were appended.</summary>
        public int CollectDue(double gameHour, List<PrisonerKey> into)
        {
            var added = 0;
            for (var i = 0; i < _sentences.Count; i++)
            {
                if (_sentences[i].ReleaseAtGameHour <= gameHour)
                {
                    into.Add(_sentences[i].Key);
                    added++;
                }
            }

            return added;
        }

        private void ClearSentences()
        {
            _sentences.Clear();
            _sentenceIndex.Clear();
        }
    }
}

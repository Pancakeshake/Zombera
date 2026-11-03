// Scope: capture/restore between PrisonBook and PrisonSaveData, clearing first and counting dropped rows.
using System;

namespace Zombera.Prison
{
    /// <summary>Maps the pure book to and from its JsonUtility payload.</summary>
    public static class PrisonSaveMapper
    {
        /// <summary>Copies every prisoner and sentence into a fresh payload.</summary>
        public static PrisonSaveData Capture(PrisonBook book)
        {
            var data = new PrisonSaveData();
            if (book == null)
            {
                return data;
            }

            var prisonerRows = new PrisonerSaveRow[book.Count];
            for (var i = 0; i < prisonerRows.Length; i++)
            {
                prisonerRows[i] = ToRow(book.At(i));
            }

            data.prisoners = prisonerRows;

            var sentenceRows = new SentenceSaveRow[book.SentenceCount];
            for (var i = 0; i < sentenceRows.Length; i++)
            {
                sentenceRows[i] = ToRow(book.SentenceAt(i));
            }

            data.sentences = sentenceRows;
            return data;
        }

        /// <summary>Clears the book, then loads every row that parses and resolves; returns dropped rows.</summary>
        public static int Restore(
            PrisonBook book,
            PrisonSaveData data,
            Func<PrisonerKey, bool> keyResolves,
            Func<HoldSiteKind, ulong, long, bool> holdResolves)
        {
            book.Clear();
            if (data == null)
            {
                return 0;
            }

            var dropped = 0;
            var prisonerRows = data.prisoners;
            if (prisonerRows != null)
            {
                for (var i = 0; i < prisonerRows.Length; i++)
                {
                    if (!TryRestorePrisoner(book, prisonerRows[i], keyResolves, holdResolves))
                    {
                        dropped++;
                    }
                }
            }

            var sentenceRows = data.sentences;
            if (sentenceRows != null)
            {
                for (var i = 0; i < sentenceRows.Length; i++)
                {
                    if (!TryRestoreSentence(book, sentenceRows[i], keyResolves, holdResolves))
                    {
                        dropped++;
                    }
                }
            }

            return dropped;
        }

        private static bool TryRestorePrisoner(
            PrisonBook book,
            PrisonerSaveRow row,
            Func<PrisonerKey, bool> keyResolves,
            Func<HoldSiteKind, ulong, long, bool> holdResolves)
        {
            if (row == null)
            {
                return false;
            }

            PrisonerKey key;
            if (!TryParseKey(row.kind, row.hi, row.lo, out key))
            {
                return false;
            }

            if (keyResolves != null && !keyResolves(key))
            {
                return false;
            }

            ulong siteId;
            if (!TryParseUlong(row.holdSiteId, out siteId))
            {
                return false;
            }

            var siteKind = (HoldSiteKind)row.holdSite;
            if (holdResolves != null && !holdResolves(siteKind, siteId, row.holdPointId))
            {
                return false;
            }

            var record = new PrisonerRecord
            {
                Key = key,
                HoldSite = siteKind,
                HoldSiteId = siteId,
                HoldPointId = row.holdPointId,
                Restraint = (RestraintQuality)row.restraint,
                Hunger01 = row.hunger01,
                Mood01 = row.mood01,
                Resistance = row.resistance,
                HpFraction = row.hpFraction,
                InjuryHp = row.injuryHp,
                HoursHeld = row.hoursHeld,
                LastFedDay = row.lastFedDay,
                EscapeCooldownUntilHour = row.escapeCooldownUntilHour,
                Labour = row.labour,
                Awake = row.awake,
                KnownBounty = row.knownBounty
            };
            return book.Add(record);
        }

        private static bool TryRestoreSentence(
            PrisonBook book,
            SentenceSaveRow row,
            Func<PrisonerKey, bool> keyResolves,
            Func<HoldSiteKind, ulong, long, bool> holdResolves)
        {
            if (row == null)
            {
                return false;
            }

            PrisonerKey key;
            if (!TryParseKey(row.kind, row.hi, row.lo, out key))
            {
                return false;
            }

            if (keyResolves != null && !keyResolves(key))
            {
                return false;
            }

            ulong siteId;
            if (!TryParseUlong(row.governmentSiteId, out siteId))
            {
                return false;
            }

            if (holdResolves != null && !holdResolves(HoldSiteKind.GovernmentSite, siteId, row.cellAnchor))
            {
                return false;
            }

            var sentence = new PrisonBook.SentenceRecord
            {
                Key = key,
                GovernmentSiteId = siteId,
                CellAnchor = row.cellAnchor,
                ReleaseAtGameHour = row.releaseAtGameHour,
                EscapeCooldownUntilHour = row.escapeCooldownUntilHour
            };
            return book.AddSentence(sentence);
        }

        private static PrisonerSaveRow ToRow(in PrisonerRecord r)
        {
            return new PrisonerSaveRow
            {
                kind = (int)r.Key.Kind,
                hi = r.Key.Hi.ToString(System.Globalization.CultureInfo.InvariantCulture),
                lo = r.Key.Lo.ToString(System.Globalization.CultureInfo.InvariantCulture),
                holdSite = (int)r.HoldSite,
                holdSiteId = r.HoldSiteId.ToString(System.Globalization.CultureInfo.InvariantCulture),
                holdPointId = r.HoldPointId,
                restraint = (int)r.Restraint,
                hunger01 = r.Hunger01,
                mood01 = r.Mood01,
                resistance = r.Resistance,
                hpFraction = r.HpFraction,
                injuryHp = r.InjuryHp,
                hoursHeld = r.HoursHeld,
                lastFedDay = r.LastFedDay,
                escapeCooldownUntilHour = r.EscapeCooldownUntilHour,
                labour = r.Labour,
                awake = r.Awake,
                knownBounty = r.KnownBounty
            };
        }

        private static SentenceSaveRow ToRow(in PrisonBook.SentenceRecord s)
        {
            return new SentenceSaveRow
            {
                kind = (int)s.Key.Kind,
                hi = s.Key.Hi.ToString(System.Globalization.CultureInfo.InvariantCulture),
                lo = s.Key.Lo.ToString(System.Globalization.CultureInfo.InvariantCulture),
                governmentSiteId = s.GovernmentSiteId.ToString(System.Globalization.CultureInfo.InvariantCulture),
                cellAnchor = s.CellAnchor,
                releaseAtGameHour = s.ReleaseAtGameHour,
                escapeCooldownUntilHour = s.EscapeCooldownUntilHour
            };
        }

        private static bool TryParseKey(int kindValue, string hiText, string loText, out PrisonerKey key)
        {
            key = default;
            ulong hi;
            if (!TryParseUlong(hiText, out hi))
            {
                return false;
            }

            ulong lo;
            if (!TryParseUlong(loText, out lo))
            {
                return false;
            }

            key = new PrisonerKey((PrisonerKind)kindValue, hi, lo);
            return true;
        }

        private static bool TryParseUlong(string text, out ulong value)
        {
            return ulong.TryParse(
                text,
                System.Globalization.NumberStyles.Integer,
                System.Globalization.CultureInfo.InvariantCulture,
                out value);
        }
    }
}

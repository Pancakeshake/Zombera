// Scope: Unity-free rules and bookkeeping for a conversation whose NPC body is a pooled crowd civilian.
// The Unity half (NpcConversation.CrowdBody.cs) only feeds this file; tests drive it with fakes.
using System;

namespace Zombera.Social
{
    /// <summary>Why a crowd-bodied conversation ended. The lines match the unit-bodied ones.</summary>
    public enum CrowdTalkEndReason
    {
        None = 0,
        Gone = 1,
        Enough = 2,
        WalkedAway = 3,
        SteppedAway = 4,
        Danger = 5
    }

    /// <summary>Everything the presence rule may look at, already resolved by the Unity caller.</summary>
    public readonly struct CrowdTalkPresence
    {
        public readonly bool TalkablePresent;
        public readonly bool TalkableEnabled;
        public readonly bool BodyBound;
        public readonly bool HasPersonId;
        public readonly bool PersonChecked;
        public readonly bool PersonKnown;
        public readonly bool PersonStateTalkable;
        public readonly bool NpcDamaged;
        public readonly bool TalkerDamaged;
        public readonly float DistanceSquared;
        public readonly float EndDistanceSquared;
        public readonly float DriftSquared;
        public readonly float DriftLimitSquared;
        public readonly bool HostileNearby;

        public CrowdTalkPresence(bool talkablePresent, bool talkableEnabled, bool bodyBound, bool hasPersonId,
            bool personChecked, bool personKnown, bool personStateTalkable, bool npcDamaged, bool talkerDamaged,
            float distanceSquared, float endDistanceSquared, float driftSquared, float driftLimitSquared,
            bool hostileNearby)
        {
            TalkablePresent = talkablePresent;
            TalkableEnabled = talkableEnabled;
            BodyBound = bodyBound;
            HasPersonId = hasPersonId;
            PersonChecked = personChecked;
            PersonKnown = personKnown;
            PersonStateTalkable = personStateTalkable;
            NpcDamaged = npcDamaged;
            TalkerDamaged = talkerDamaged;
            DistanceSquared = distanceSquared;
            EndDistanceSquared = endDistanceSquared;
            DriftSquared = driftSquared;
            DriftLimitSquared = driftLimitSquared;
            HostileNearby = hostileNearby;
        }
    }

    public static class CrowdTalkPresenceRule
    {
        public const string GoneLine = "They are gone.";
        public const string EnoughLine = "That is enough.";
        public const string WalkedAwayLine = "You walk away.";
        public const string SteppedAwayLine = "You step away.";
        public const string DangerLine = "Something is coming.";

        /// <summary>
        ///     True when the conversation must end. A crowd body ends when its talkable is missing/disabled, when the
        ///     crowd no longer binds that civilian id to the body (a reused pooled body counts as gone), or - for
        ///     p: keys - when the population record is missing or no longer alive/infected/sheltering. The timer
        ///     and the population lookup are the caller's job: <see cref="CrowdTalkPresence.PersonChecked" /> is
        ///     false when there is no population service, which skips that row.
        /// </summary>
        public static bool TryEnd(in CrowdTalkPresence presence, out CrowdTalkEndReason reason, out string line)
        {
            if (!presence.TalkablePresent || !presence.TalkableEnabled || !presence.BodyBound)
            {
                reason = CrowdTalkEndReason.Gone;
                line = GoneLine;
                return true;
            }

            if (presence.HasPersonId && presence.PersonChecked
                && (!presence.PersonKnown || !presence.PersonStateTalkable))
            {
                reason = CrowdTalkEndReason.Gone;
                line = GoneLine;
                return true;
            }

            if (presence.TalkerDamaged || presence.NpcDamaged)
            {
                reason = CrowdTalkEndReason.Enough;
                line = EnoughLine;
                return true;
            }

            if (presence.DistanceSquared > presence.EndDistanceSquared)
            {
                reason = CrowdTalkEndReason.WalkedAway;
                line = WalkedAwayLine;
                return true;
            }

            if (presence.DriftSquared > presence.DriftLimitSquared)
            {
                reason = CrowdTalkEndReason.SteppedAway;
                line = SteppedAwayLine;
                return true;
            }

            if (presence.HostileNearby)
            {
                reason = CrowdTalkEndReason.Danger;
                line = DangerLine;
                return true;
            }

            reason = CrowdTalkEndReason.None;
            line = null;
            return false;
        }

        /// <summary>Alive, Infected and Sheltering records may still be talked to; Collapsed/Turned/Dead/Fled may not.</summary>
        public static bool AllowsTalkState(int state)
        {
            return state == 0 || state == 1 || state == 6;
        }
    }

    /// <summary>Which civilian release the conversation asks the crowd for.</summary>
    public enum CrowdTalkReleaseMode
    {
        Resume = 0,
        Flee = 1
    }

    /// <summary>The Unity adapter's crowd operations, so the hold can be tested without a scene.</summary>
    public interface ICrowdTalkHoldSeam
    {
        bool TryHold(int civilianId);
        void UpdateFacing(int civilianId);
        bool Release(int civilianId, CrowdTalkReleaseMode mode);
    }

    /// <summary>A trade session's close event, so the hold hand-off can be tested without Zombera.Economy.</summary>
    public interface ICrowdTalkSessionSeam
    {
        event Action Closed;
    }

    /// <summary>
    ///     One crowd hold owned by one open conversation. Release is idempotent; after a trade hand-off the
    ///     conversation's close no longer releases and the session seam owns the release instead.
    /// </summary>
    public sealed class CrowdTalkHold
    {
        private readonly ICrowdTalkHoldSeam _seam;
        private readonly Action _onSessionClosed;
        private ICrowdTalkSessionSeam _session;
        private int _civilianId = -1;
        private bool _active;
        private bool _handedOff;

        public CrowdTalkHold(ICrowdTalkHoldSeam seam)
        {
            _seam = seam;
            _onSessionClosed = OnSessionClosed;
        }

        public bool IsActive => _active;
        public int CivilianId => _civilianId;

        /// <summary>False when the crowd refused the hold (unknown id, at MaxHeld or no simulation).</summary>
        public bool Begin(int civilianId)
        {
            if (_active) return true;
            if (_seam == null || civilianId < 0) return false;

            _civilianId = civilianId;
            _active = _seam.TryHold(civilianId);
            return _active;
        }

        public void TickFacing()
        {
            if (!_active || _handedOff) return;
            _seam.UpdateFacing(_civilianId);
        }

        /// <summary>Idempotent and a no-op after hand-off; a false seam release is not an error.</summary>
        public void Release(CrowdTalkReleaseMode mode)
        {
            if (!_active || _handedOff) return;
            ReleaseCore(mode);
        }

        /// <summary>
        ///     Passes the hold to a trade session. A null/absent session event releases at once, so a successful
        ///     trade can never leave the body standing forever with no owner.
        /// </summary>
        public void HandOff(ICrowdTalkSessionSeam session)
        {
            if (!_active || _handedOff) return;

            if (session == null)
            {
                ReleaseCore(CrowdTalkReleaseMode.Resume);
                return;
            }

            _handedOff = true;
            _session = session;
            session.Closed += _onSessionClosed;
        }

        private void OnSessionClosed()
        {
            Unsubscribe();
            _handedOff = false;
            ReleaseCore(CrowdTalkReleaseMode.Resume);
        }

        private void ReleaseCore(CrowdTalkReleaseMode mode)
        {
            _active = false;
            Unsubscribe();
            _seam.Release(_civilianId, mode);
        }

        private void Unsubscribe()
        {
            if (_session == null) return;
            _session.Closed -= _onSessionClosed;
            _session = null;
        }
    }
}

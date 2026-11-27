// Scope: the crowd-bodied half of one conversation - presence, the hold and the trade hold hand-off.
// A body with no Unit is "bodied by the crowd"; these rules never touch the unit-bodied path.
using System;
using UnityEngine;
using Zombera.Characters;
using Zombera.Economy.Host;
using Zombera.World.Crowd;
using Zombera.World.Population;

namespace Zombera.Social
{
    public sealed partial class NpcConversation
    {
        private const float PersonRecheckSeconds = 1f;

        private CrowdTalkHold _crowdHold;
        private int _crowdCivilianId = -1;
        private bool _crowdBodied;
        private float _personCheckCountdown;

        /// <summary>True only when the crowd recognised this talkable's body; a Unit-bodied talk is never this.</summary>
        public bool IsCrowdBodied => _crowdBodied;

        /// <summary>Opens the hold once, at conversation open. A refused hold is one warning, never a refusal to talk.</summary>
        private void OpenCrowdBody()
        {
            _crowdBodied = false;
            _crowdCivilianId = -1;
            _personCheckCountdown = PersonRecheckSeconds;
            if (Npc == null || Npc.Unit != null) return;

            var crowd = CivilianCrowdSystem.Active;
            if (crowd == null) return;
            if (!crowd.TryGetCivilianId(Npc.gameObject, out var civilianId)) return;

            _crowdBodied = true;
            _crowdCivilianId = civilianId;
            _crowdHold = new CrowdTalkHold(new CrowdHoldSeam(crowd, Talker != null ? Talker.transform : null));
            if (_crowdHold.Begin(civilianId)) return;

            Debug.LogWarning("[NpcDialogue] The crowd refused a talk hold for civilian " + civilianId +
                             "; opening the conversation anyway.", Npc);
        }

        private void TickCrowdBody()
        {
            if (!_crowdBodied) return;
            _crowdHold.TickFacing();
        }

        /// <summary>The 1 s population recheck, body binding and hostile/distance rules of decision 6.</summary>
        private bool ShouldEndCrowdBody(out string reason)
        {
            reason = null;
            var talkerThere = Talker != null;
            var talkableThere = talkerThere && Npc != null;
            var talkableEnabled = talkableThere && Npc.isActiveAndEnabled;

            var crowd = CivilianCrowdSystem.Active;
            var bodyBound = talkableThere && _crowdCivilianId >= 0 && crowd != null
                            && crowd.IsBoundTo(_crowdCivilianId, Npc.gameObject);

            var hasPersonId = Key.Prefix == NpcKey.PersonPrefix && Key.NumericId(-1) >= 0;
            var personChecked = false;
            var personKnown = false;
            var personStateTalkable = false;
            if (hasPersonId && CheckPersonDue())
            {
                var population = PopulationService.Instance;
                if (population != null)
                {
                    personChecked = true;
                    personKnown = population.TryGetPerson(Key.NumericId(-1), out var view);
                    personStateTalkable = personKnown && CrowdTalkPresenceRule.AllowsTalkState((int)view.State);
                }
            }

            var distanceSquared = 0f;
            var driftSquared = 0f;
            if (talkerThere && Npc != null)
            {
                var offset = Talker.transform.position - Npc.transform.position;
                offset.y = 0f;
                distanceSquared = offset.sqrMagnitude;

                var drift = Talker.transform.position - _talkerStart;
                drift.y = 0f;
                driftSquared = drift.sqrMagnitude;
            }

            var hostile = talkerThere && (HasHostileNearby(Talker)
                || (bodyBound && crowd.IsThreatFleeing(_crowdCivilianId)));
            var presence = new CrowdTalkPresence(
                talkableThere,
                talkableEnabled,
                bodyBound,
                hasPersonId,
                personChecked,
                personKnown,
                personStateTalkable,
                _npcDamaged,
                _talkerDamaged,
                distanceSquared,
                EndDistanceMeters * EndDistanceMeters,
                driftSquared,
                TalkerDriftMeters * TalkerDriftMeters,
                hostile);

            if (!CrowdTalkPresenceRule.TryEnd(in presence, out _, out var line)) return false;
            reason = line;
            return true;
        }

        private bool CheckPersonDue()
        {
            if (_personCheckCountdown > 0f)
            {
                _personCheckCountdown -= TickIntervalSeconds;
                if (_personCheckCountdown > 0f) return false;
            }

            _personCheckCountdown = PersonRecheckSeconds;
            return true;
        }

        /// <summary>Idempotent: no-op when there was no hold or the hold already went to a trade session.</summary>
        public void ReleaseCrowdHold(CrowdTalkReleaseMode mode)
        {
            if (_crowdHold == null) return;
            _crowdHold.Release(mode);
        }

        /// <summary>Trade success: the session now owns the release (Resume on SessionClosed).</summary>
        public void HandOffCrowdHold(ICrowdTalkSessionSeam session)
        {
            if (_crowdHold == null) return;
            _crowdHold.HandOff(session);
        }

        private sealed class CrowdHoldSeam : ICrowdTalkHoldSeam
        {
            private readonly CivilianCrowdSystem _crowd;
            private readonly Transform _talker;

            public CrowdHoldSeam(CivilianCrowdSystem crowd, Transform talker)
            {
                _crowd = crowd;
                _talker = talker;
            }

            public bool TryHold(int civilianId)
            {
                return _crowd != null && _talker != null && _crowd.TryHold(civilianId, _talker.position);
            }

            public void UpdateFacing(int civilianId)
            {
                if (_crowd == null || _talker == null) return;
                _crowd.UpdateHoldFacing(civilianId, _talker.position);
            }

            public bool Release(int civilianId, CrowdTalkReleaseMode mode)
            {
                if (_crowd == null) return false;
                var release = mode == CrowdTalkReleaseMode.Flee
                    ? CivilianReleaseMode.Flee
                    : CivilianReleaseMode.Resume;
                return _crowd.Release(civilianId, release);
            }
        }

        /// <summary>
        ///     Bridges one economy trade session's close to the hold. The accessors attach the EconomyService
        ///     listener only while the hold is listening, so a released/handed-off hold leaves no subscription.
        /// </summary>
        internal sealed class EconomyTradeSessionSeam : ICrowdTalkSessionSeam
        {
            private readonly EconomyService _service;
            private readonly TradeSession _session;
            private Action _closed;
            private bool _listening;

            public EconomyTradeSessionSeam(EconomyService service, TradeSession session)
            {
                _service = service;
                _session = session;
            }

            public event Action Closed
            {
                add
                {
                    _closed += value;
                    if (_listening || _service == null) return;
                    _service.SessionClosed += OnServiceClosed;
                    _listening = true;
                }
                remove
                {
                    _closed -= value;
                    if (_closed != null || !_listening) return;
                    _service.SessionClosed -= OnServiceClosed;
                    _listening = false;
                }
            }

            private void OnServiceClosed(TradeSession session)
            {
                if (!ReferenceEquals(session, _session)) return;

                if (_listening)
                {
                    _service.SessionClosed -= OnServiceClosed;
                    _listening = false;
                }

                var handler = _closed;
                _closed = null;
                if (handler != null) handler();
            }
        }
    }
}

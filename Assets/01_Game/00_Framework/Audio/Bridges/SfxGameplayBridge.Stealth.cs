// Scope: stealth-act cues (takedowns, pickpocket, alarm shout) from StealthActionEvent.

#region

using UnityEngine;
using Zombera.AI.Perception.Actions;
using Zombera.Core;

#endregion

namespace Zombera.Audio
{
    /// <summary>
    ///     Partial of <see cref="SfxGameplayBridge" />: subscribes the stealth-perception event and plays the cues
    ///     <see cref="SfxStealthCueSelector" /> picks. Tags are <c>stealth.&lt;cue&gt;</c> constants, so a played cue
    ///     never allocates a string.
    /// </summary>
    public sealed partial class SfxGameplayBridge
    {
        private const string TagStealth = "stealth";
        private const string TagStealthKnifeStab = "stealth.Takedown.KnifeStab";
        private const string TagStealthChoke = "stealth.Takedown.Choke";
        private const string TagStealthBluntHit = "stealth.Takedown.BluntHit";
        private const string TagStealthFailStruggle = "stealth.Takedown.FailStruggle";
        private const string TagStealthAlarmShout = "stealth.Voice.AlarmShout";
        private const string TagStealthPickpocketFumble = "stealth.Pickpocket.Fumble";
        private const string TagStealthBodyFall = "stealth.Body.Fall";

        // Plain C# buffer, not a Unity object: safe in a MonoBehaviour field initializer.
        private readonly SfxStealthCueSelector _stealthCues = new SfxStealthCueSelector();

        private void SubscribeStealth(CoreEventBus bus)
        {
            bus.Subscribe<StealthActionEvent>(OnStealthAction);
        }

        private void UnsubscribeStealth(CoreEventBus bus)
        {
            bus.Unsubscribe<StealthActionEvent>(OnStealthAction);
            _stealthCues.Reset();
        }

        private void OnStealthAction(StealthActionEvent gameEvent)
        {
            if (!GameplayActive()) return;

            var actor = gameEvent.Actor;
            var hasActor = actor != null;
            var result = _stealthCues.Select(gameEvent.Kind, gameEvent.Phase, gameEvent.Success, hasActor,
                hasActor ? actor.GetInstanceID() : 0, Time.time);
            if (result.Count == 0) return;

            Play(result.First, gameEvent.Position, StealthTag(result.First));
            if (result.Count < 2) return;
            Play(result.Second, gameEvent.Position, StealthTag(result.Second));
        }

        private static string StealthTag(SfxCueKind cue)
        {
            switch (cue)
            {
                case SfxCueKind.TakedownKnifeStab: return TagStealthKnifeStab;
                case SfxCueKind.TakedownChoke: return TagStealthChoke;
                case SfxCueKind.TakedownBluntHit: return TagStealthBluntHit;
                case SfxCueKind.TakedownFailStruggle: return TagStealthFailStruggle;
                case SfxCueKind.VoiceAlarmShout: return TagStealthAlarmShout;
                case SfxCueKind.PickpocketFumble: return TagStealthPickpocketFumble;
                case SfxCueKind.BodyFall: return TagStealthBodyFall;
                default: return TagStealth;
            }
        }
    }
}

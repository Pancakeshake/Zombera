// DeathTurnService.Resolve.cs
// The once-per-turn half of DeathTurnService: resolve a body prefab, release the corpse, spawn the
// zombie and publish UnitTurnedEvent. Nothing here runs while a turn is only waiting.

#region


using UnityEngine;
using UMA.CharacterSystem;
using Zombera.Characters;
using Zombera.Core;


#endregion

namespace Zombera.AI.Turning
{
    public sealed partial class DeathTurnService
    {
        private void ProcessTurn(in PendingTurn turn)
        {
            var restored = _corpseFreeTurns.Remove(turn.UnitId);

            _corpses.TryGetValue(turn.UnitId, out var corpse);
            _corpses.Remove(turn.UnitId);

            TurnEligibility eligibility = null;

            if (!restored)
            {
                if (corpse == null) return;

                eligibility = corpse.GetComponent<TurnEligibility>();
                if (eligibility != null && !TurnRules.CanTurn(eligibility.HeadDestroyed, eligibility.AlreadyTurned))
                    return;
            }

            var prefab = ResolvePrefab(turn, corpse);
            if (!restored) ReleaseCorpse(corpse);

            // An auto-added service has no serialized type. Null is the spawner's default: when the
            // prefab is null it takes the spawner's default-prefab chain, and otherwise it simply skips
            // per-type tuning, so no ZombieType has to be wired for turns to work.
            var zombie = _spawner.SpawnZombieFromPrefab(prefab, _turnedZombieType, turn.Position.ToUnity(), turn.Yaw);
            if (zombie == null) return;

            ApplyPersonId(zombie, turn.PersonId);

            if (eligibility != null) eligibility.MarkTurned();

            PublishTurned(turn, zombie);
        }

        // The zombie inherits the dead unit's population id so the turn can be followed through the horde.
        private static void ApplyPersonId(ZombieController zombie, int personId)
        {
            if (personId < 0) return;

            if (!zombie.TryGetComponent(out PopulationPersonId identity))
                identity = zombie.gameObject.AddComponent<PopulationPersonId>();

            identity.Value = personId;
        }

        // Body resolution order from the design: saved body id, then closest match, then the type chain.
        private ZombieController ResolvePrefab(in PendingTurn turn, GameObject corpse)
        {
            if (_spawner.TryResolveUmaBodyById(turn.BodyHint, out var prefab)) return prefab;

            string race = null;
            var skin = default(Color);
            var avatar = corpse != null ? corpse.GetComponentInChildren<DynamicCharacterAvatar>(true) : null;

            if (avatar != null) ReadAppearance(avatar, out race, out skin);

            return _spawner.TryResolveClosestUmaBody(race, skin, out prefab) ? prefab : null;
        }

        private static void ReadAppearance(DynamicCharacterAvatar avatar, out string race, out Color skin)
        {
            race = null;
            skin = default;

            var activeRace = avatar.activeRace;
            if (activeRace != null && !string.IsNullOrEmpty(activeRace.name)) race = activeRace.name;

            var umaColor = avatar.GetColor("Skin");
            if (umaColor != null) skin = umaColor.color;
        }

        private static void ReleaseCorpse(GameObject corpse)
        {
            var owner = corpse.GetComponentInParent<ITurnCorpseOwner>();
            if (owner != null && owner.TryReleaseCorpse(corpse)) return;

            corpse.SetActive(false);
        }

        private void PublishTurned(in PendingTurn turn, ZombieController zombie)
        {
            var unit = zombie.GetComponent<Unit>();
            var zombieUnitId = unit != null ? unit.UnitId : null;
            var bodyId = ResolveBodyId(zombie.gameObject, turn.BodyHint);

            CoreEventBus.PublishGlobal(new UnitTurnedEvent
            {
                DeadUnitId = turn.UnitId,
                ZombieUnitId = zombieUnitId,
                BodyId = bodyId,
                PersonId = turn.PersonId,
                Position = turn.Position.ToUnity()
            });

            if (_logTurns)
                Debug.Log($"[DeathTurnService] '{turn.UnitId}' turned into '{zombieUnitId}' (body '{bodyId}').", this);
        }

        private static string ResolveBodyId(GameObject zombie, string fallback)
        {
            var baked = zombie.GetComponent<BakedBodyId>();
            return baked != null && !string.IsNullOrEmpty(baked.BodyId) ? baked.BodyId : fallback;
        }
    }
}

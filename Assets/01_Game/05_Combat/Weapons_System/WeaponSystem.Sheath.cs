#region

using UnityEngine;
using Zombera.Characters;
using Zombera.Core;
using Zombera.Inventory;

#endregion

namespace Zombera.Combat
{
    /// <summary>
    ///     Sheath/draw presentation: which socket a weapon's visual attaches to, and whether the blade is
    ///     currently in the hand or stowed on the body.
    /// </summary>
    /// <remarks>
    ///     THERE WAS NO SHEATHING CONCEPT BEFORE THIS. <c>WeaponSystem</c> attached each weapon to the socket
    ///     named by its slot and left it there, so a sword was in the hand from the moment it was equipped
    ///     until it was unequipped — which is why the scabbard had nowhere to live and the blade could not be
    ///     put away.
    ///
    ///     The state is driven by the same predicate the animations use,
    ///     <c>CombatEncounterManager.IsUnitInEncounter</c>, plus a hold window so a momentary lull does not
    ///     make the character sheath and re-draw several times a second.
    /// </remarks>
    public sealed partial class WeaponSystem
    {
        /// <summary>Seconds to stay drawn after the last combat signal, to stop the draw state flickering.</summary>
        [Header("Sheath / Draw")]
        [SerializeField]
        [Min(0f)]
        [Tooltip("Minutes-style hold: how long the weapon stays drawn after the last combat activity. Has to " +
                 "comfortably exceed the gaps between attacks, or the weapon flickers between swings.")]
        private float combatIntentHoldSeconds = 12f;

        [SerializeField]
        [Min(0f)]
        [Tooltip("Minimum seconds a state is held before it may change again, in EITHER direction. This is the " +
                 "dwell time that stops the weapon flapping between hand and hip.")]
        private float sheathDwellSeconds = 4f;

        [SerializeField] [Tooltip("Log every draw/sheath transition for diagnosis.")]
        private bool logSheathTransitions = true;

        private bool _isSheathed;

        [SerializeField] [Min(0.05f)]
        [Tooltip("Seconds between sheath-state checks. The state changes on the order of seconds, so this is " +
                 "a deliberate slow tick rather than a per-frame query.")]
        private float sheathCheckIntervalSeconds = 0.25f;

        private CombatEncounterManager _encounterManager;
        private float _combatIntentUntilTime;
        private float _sheathStateLockedUntilTime;
        private float _nextSheathCheckTime;
        private bool _sheathWasEvaluated;
        private bool _hasLoggedMissingEncounterManager;

        /// <summary>True while the weapon is stowed rather than held.</summary>
        public bool IsSheathed => _isSheathed;

        /// <summary>
        ///     Brings the weapon to hand. Called when the unit ATTACKS, so choosing to attack draws the blade
        ///     even before any encounter is registered.
        /// </summary>
        public void Draw()
        {
            MarkCombatIntent();
            SetSheathed(false);
        }

        /// <summary>
        ///     Records combat activity WITHOUT forcing the draw state, for callers that are already fighting.
        /// </summary>
        /// <remarks>
        ///     WHY THIS IS SEPARATE FROM Draw(). The sheath state used to be refreshed by only two things: the
        ///     CombatEncounterStartedEvent, and IsInCombatEncounter(). Neither covers a player who is still
        ///     swinging after the encounter has ended - measured live, the intent window had expired 13 seconds
        ///     earlier while the player kept attacking, so the katana sheathed itself mid-fight. The class
        ///     comment claimed an attack draws the blade, but Draw() had no caller on the player's attack path at
        ///     all: the player's attack starts an encounter and returns before WeaponSystem is involved.
        ///
        ///     The attack animation is the one place that knows a swing is happening, so it refreshes the window
        ///     from there. This does not force a draw - MarkCombatIntent already does that and is used by the
        ///     encounter event - it only keeps an already-engaged weapon engaged.
        /// </remarks>
        public void MarkCombatActivity()
        {
            _combatIntentUntilTime = Time.time + Mathf.Max(0f, combatIntentHoldSeconds);
        }


        /// <summary>
        ///     Records that the unit is acting like it is in combat, and keeps the weapon drawn from now on.
        /// </summary>
        /// <remarks>
        ///     THIS IS THE STICKINESS, and it replaces a manual toggle. The encounter predicate alone was too
        ///     narrow to describe a drawn weapon: measured, <c>engageRange</c> is 1.4 m, so walking away from an
        ///     enemy - or simply not standing next to one - read as "out of combat" and stowed the sword. Each
        ///     stow then rebuilt the visual, which is what made the weapon look like it refused to stay in hand.
        ///
        ///     So the drawn state is held whenever combat was seen RECENTLY, not only while it is happening. The
        ///     window has to comfortably exceed the gaps between attacks, otherwise the weapon flickers between
        ///     swings - which is the same fault in a slower form.
        /// </remarks>
        public void MarkCombatIntent()
        {
            _combatIntentUntilTime = Time.time + Mathf.Max(0f, combatIntentHoldSeconds);

            // DRAW IMMEDIATELY, DO NOT WAIT FOR THE TICK.
            //
            // The player's attack does NOT come through WeaponSystem at all - clicking a hostile starts an
            // encounter (PlayerInputController.TryStartPlayerEncounter) and returns before any direct attack is
            // issued. So the only thing that ever brings the sword out is this combat signal, and leaving it to
            // the quarter-second tick meant the draw could be delayed or, worse, REFUSED by the dwell lock if
            // the state had changed within the last few seconds. A combat signal is not a convenience - it is
            // the moment the weapon must appear - so it forces the state directly.
            SetSheathed(false);
        }

        /// <summary>True when the unit is fighting, or fought recently enough to still be considered engaged.</summary>
        private bool ShouldBeDrawn()
        {
            if (Time.time <= _combatIntentUntilTime) return true;
            return IsInCombatEncounter();
        }

        /// <summary>
        ///     Puts the weapon away or brings it to hand. Safe to call repeatedly — an unchanged state is a
        ///     no-op, so this can be driven from <c>Update</c> without rebuilding visuals every frame.
        /// </summary>
        public void SetSheathed(bool sheathed)
        {
            if (_sheathWasEvaluated && _isSheathed == sheathed) return;

            _isSheathed = sheathed;
            _sheathWasEvaluated = true;

            // Start the dwell clock. Every state change rebuilds the visual, so this is what bounds how often
            // the weapon can be re-instantiated.
            _sheathStateLockedUntilTime = Time.time + Mathf.Max(0f, sheathDwellSeconds);

            // THE VISUALS ARE REBUILT, AND THAT IS WHAT MOVES THE BLADE.
            //
            // A sheathed weapon is presented on its holster socket and a drawn one on the hand socket, so the
            // two states attach to different bones and the rebuild IS the transition. RefreshSlotVisual also
            // owns the item's extra pieces, which is what keeps the scabbard on the hip while the blade leaves
            // it - skipping the rebuild left the sword with nowhere to go and removed the scabbard entirely.
            //
            // An earlier revision short-circuited here for a "self-animating" compound weapon whose controller
            // moved the blade between scabbard and hand internally. That design is gone - the katana is two
            // prefabs on two sockets, which is what stops the scabbard swinging with the arm - so the shortcut
            // only ever fired when there was nothing for it to drive.
            RebuildVisuals();

            if (logSheathTransitions)
                Debug.Log($"[WeaponSystem] {(sheathed ? "Sheathed" : "Drawn")} weapon." +
                          $" Holster socket = {_lastResolvedHolsterSocketName}", this);
        }

        /// <summary>
        ///     Hands the sheath state to a self-animating weapon, if the equipped weapon has one.
        /// </summary>
        /// <returns>True when a controller took the state, so no rebuild is needed.</returns>
        private bool TryDriveSheathController(bool sheathed)
        {
            var controller = ResolveEquippedSheathController();
            if (controller == null) return false;

            controller.SetSheathed(sheathed);

            if (logSheathTransitions)
                Debug.Log($"[WeaponSystem] {(sheathed ? "Sheathed" : "Drawn")} weapon via " +
                          $"{nameof(KatanaSheathController)} on '{controller.gameObject.name}'.", this);

            return true;
        }

        /// <summary>
        ///     The sheath controller on the currently attached right-hand weapon visual, or null.
        /// </summary>
        /// <remarks>
        ///     Read from the INSTANCE rather than the item's prefab so the state goes to the object actually on
        ///     the character. A preview or a pooled copy can hold its own controller, and driving the asset
        ///     instead would animate nothing.
        ///     <para>
        ///         Kept for weapons authored as a single compound prefab, where the scabbard is a child and the
        ///         blade moves between it and the hand internally. The katana is NOT one of those any more - it
        ///         is a blade prefab and a saya prefab on separate sockets, because a child scabbard swings with
        ///         whatever bone the compound hangs from, and hanging it on the hand made it swing with the arm.
        ///     </para>
        /// </remarks>
        private KatanaSheathController ResolveEquippedSheathController()
        {
            if (!_visualInstances.TryGetValue(WeaponSlot.Hand_R, out var visual) || visual == null) return null;

            return visual.GetComponent<KatanaSheathController>()
                   ?? visual.GetComponentInChildren<KatanaSheathController>(true);
        }

        /// <summary>
        ///     Recomputes the sheathed state from the encounter the unit is in.
        /// </summary>
        /// <remarks>
        ///     STICKY IN BOTH DIRECTIONS. The hold window alone was not enough: it only delayed the SHEATHE, so a
        ///     blip in the encounter state still flipped the weapon the instant the window lapsed, and each flip
        ///     rebuilds the visual. Measured, the blade sat on the hand socket for 2 frames out of 614 and was
        ///     back on the hip for the rest - which is exactly what "it will not stay in the hand" looks like
        ///     from the player's side, and what the re-instantiation makes look like the sword jumping.
        ///
        ///     <see cref="sheathDwellSeconds" /> is the missing half: once a state is entered it is held for at
        ///     least that long, so a momentary encounter cannot thrash it. Dwell applies to the DRAW too, which
        ///     is what makes the weapon commit to being in hand rather than flickering back on the next tick.
        /// </remarks>
        public void EvaluateSheathState()
        {
            // Any combat activity refreshes the intent window, so the weapon stays out across the gaps between
            // attacks rather than snapping back to the hip in the middle of a fight.
            if (IsInCombatEncounter()) MarkCombatIntent();

            var desired = !ShouldBeDrawn();

            // Dwell only limits how often a change may happen; it does not decide the state.
            if (_sheathWasEvaluated && Time.time < _sheathStateLockedUntilTime) return;
            if (_sheathWasEvaluated && _isSheathed == desired) return;

            SetSheathed(desired);
        }

        /// <summary>
        ///     Ticks the sheath state on an interval.
        /// </summary>
        /// <remarks>
        ///     THROTTLED, AND THAT IS THE DESIGN. There is no animator parameter-changed callback in this Unity
        ///     version, and polling the encounter manager is cheap but not free — so this checks a few times a
        ///     second rather than every frame. <c>SetSheathed</c> is a no-op when the state has not changed, so
        ///     the cost per tick is one dictionary lookup and one comparison.
        /// </remarks>
        private void TickSheathState()
        {
            if (Time.time < _nextSheathCheckTime) return;

            _nextSheathCheckTime = Time.time + Mathf.Max(0.05f, sheathCheckIntervalSeconds);
            EvaluateSheathState();
        }

        /// <summary>
        ///     Seeds the initial state. A unit that starts play already in combat must be drawn immediately
        ///     rather than on its first transition, so the first evaluation is forced.
        /// </summary>
        private void InitialiseSheathState()
        {
            _sheathWasEvaluated = false;
            _nextSheathCheckTime = 0f;

            // THE ENCOUNTER EVENT IS THE SIGNAL THAT ACTUALLY FIRES WHEN THE PLAYER ATTACKS.
            //
            // Clicking a hostile reaches TryStartPlayerEncounter and returns from there - it never issues a
            // direct attack through this system, so TryAttackTarget's Draw() is not on the player's path at all.
            // The bus event is published by CombatEncounterManager.TryStartEncounter, which IS on that path, so
            // subscribing here is what makes the sword come out at the moment the fight begins.
            CoreEventBus.Instance?.Subscribe<CombatEncounterStartedEvent>(OnCombatEncounterStarted);

            EvaluateSheathState();
        }

        private void OnCombatEncounterStarted(CombatEncounterStartedEvent gameEvent)
        {
            // The unit may be the initiator or the one being attacked; either way it is now fighting.
            if (OwnerUnit == null) OwnerUnit = GetComponent<Unit>();
            if (OwnerUnit == null) return;
            if (gameEvent.Initiator != OwnerUnit && gameEvent.Defender != OwnerUnit) return;

            MarkCombatIntent();
        }

        private void ReleaseSheathState()
        {
            CoreEventBus.Instance?.Unsubscribe<CombatEncounterStartedEvent>(OnCombatEncounterStarted);
            _sheathWasEvaluated = false;
        }

        private bool IsInCombatEncounter()
        {
            if (_encounterManager == null)
                _encounterManager = CombatEncounterManager.Instance != null
                    ? CombatEncounterManager.Instance
                    : FindFirstObjectByType<CombatEncounterManager>();

            if (_encounterManager == null)
            {
                // No manager is NOT combat. Logged once, because "the sword never sheathes" is otherwise
                // indistinguishable from a broken predicate, and an absent manager is the usual cause.
                if (!_hasLoggedMissingEncounterManager && logSheathTransitions)
                {
                    _hasLoggedMissingEncounterManager = true;
                    Debug.LogWarning(
                        "[WeaponSystem] No CombatEncounterManager found; sheath state will treat the unit as " +
                        "out of combat. A weapon with a sheath will therefore sit sheathed.", this);
                }

                return false;
            }

            if (OwnerUnit == null) OwnerUnit = GetComponent<Unit>();
            return OwnerUnit != null && _encounterManager.IsUnitInEncounter(OwnerUnit);
        }

        /// <summary>
        ///     The socket a weapon attaches to: its holster while stowed, otherwise the slot it was equipped in.
        /// </summary>
        /// <remarks>
        ///     Only the PRIMARY mesh moves between the two states. An item's extra pieces — a katana's saya —
        ///     stay on their own sockets regardless, because a scabbard does not follow the sword into the
        ///     hand; the sword goes to the scabbard.
        /// </remarks>
        private WeaponSlot ResolveVisualSlot(ItemDefinition item, WeaponSlot slot)
        {
            if (!_isSheathed || item == null || !item.canBeSheathed) return slot;
            if (slot != WeaponSlot.Hand_R) return slot;

            return item.sheathedSlot;
        }
    }
}

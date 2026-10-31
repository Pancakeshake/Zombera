// Firearm runtime state and public weapon API. One partial, one owner of the state: the existing
// WeaponSystem keeps equip/visuals/sheath; this file owns cadence, magazine, reload, bloom and the
// per-unit random stream. Shot resolution lives in WeaponSystem.Firearm.Shot.cs.
using System.Collections.Generic;
using UnityEngine;
using Zombera.Characters;
using Zombera.Combat.Firearms;
using Zombera.Core;
using Zombera.Data;

namespace Zombera.Combat
{
    public sealed partial class WeaponSystem
    {
        private sealed class FirearmRuntime
        {
            public WeaponData Data;
            public string WeaponId;
            public FireCadence Cadence;
            public MagazineState Magazine;
            public ReloadState Reload;
            public RecoilBloom Bloom;
        }

        [Header("Firearm")]
        [Tooltip("Start a reload automatically when the trigger is pulled on an empty magazine.")]
        [SerializeField] private bool autoReloadOnEmpty = true;

        [Tooltip("Minimum seconds between two gunshot NoiseEvents from the same shooter.")]
        [SerializeField] [Min(0f)] private float gunshotNoiseIntervalSeconds = 0.25f;

        [Tooltip("Noise radius multiplier for a suppressed weapon.")]
        [SerializeField] [Range(0f, 1f)] private float suppressedNoiseRadiusMultiplier = 0.3f;

        [Tooltip("Seconds an aimed-at or hit unit stays cached for TryGetAimTarget.")]
        [SerializeField] [Min(0f)] private float aimTargetMemorySeconds = 3f;

        [Tooltip("Shooting XP for a lethal ranged hit. Confirmed hits pay 3 XP in DamageSystem.")]
        [SerializeField] [Min(0f)] private float rangedKillExperience = 10f;

        [Tooltip("Global accuracy tuning. Must match tools\\offline-weapons\\tests\\Curves\\CurveGenerator.cs.")]
        [SerializeField] private FirearmAccuracyTuning firearmAccuracyTuning = new();

        private readonly Dictionary<string, int> _reserveRoundsByWeapon = new();
        private readonly ShotVictimAggregator _victimAggregator = new();

        private IAmmoSource _ammoSource;
        private ReserveAmmoSource _defaultAmmoSource;

        private FirearmRuntime _firearm;
        private IRandomSource _firearmRandom;
        private FirearmTriggerLatch _triggerLatch;
        private GunshotNoiseThrottle _noiseThrottle;
        private double _lastFirearmTick;
        private bool _isAiming;
        private int _roundsSinceTracer;
        private Vector3 _aimPoint;
        private GameObject _aimTargetObject;
        private float _aimTargetExpiresAt;

        // ── Public API (promised to direct control, NPC dialogue and AI) ─────────────────────

        public bool HasFirearmEquipped => _firearm != null && equippedWeapon != null && equippedWeapon.IsFirearm;

        public bool IsAiming => _isAiming && HasFirearmEquipped;

        public float AimMoveSpeedMultiplier =>
            IsAiming && equippedWeapon != null ? equippedWeapon.AimMoveSpeedMultiplier : 1f;

        public bool IsReloading => _firearm != null && _firearm.Reload.IsReloading;

        public float ReloadProgress01 =>
            _firearm != null ? _firearm.Reload.Progress01(Time.timeAsDouble) : 0f;

        /// <summary>Rounds currently in the magazine (the saved `currentAmmo` value).</summary>
        public int LoadedRounds => _firearm != null ? _firearm.Magazine.Rounds : CurrentAmmo;

        /// <summary>
        ///     Reserve rounds for the equipped firearm. Reads the bound source when inventory owns the
        ///     ammo (a HUD may poll this every frame); unchanged magazine value otherwise.
        /// </summary>
        public int ReserveRounds => ReadReserveRounds();

        /// <summary>
        ///     Where reloads read and take reserve ammo. Null (the default) uses the per-weapon reserve
        ///     dictionary; inventory can swap in a shared pool without touching the firearm runtime.
        ///     Setting it rebinds the reload already in progress, so a swap finishes on the new source.
        /// </summary>
        public IAmmoSource AmmoSource
        {
            get
            {
                if (_ammoSource != null) return _ammoSource;
                _defaultAmmoSource ??= new ReserveAmmoSource(_reserveRoundsByWeapon, CurrentReserveKey);
                return _defaultAmmoSource;
            }
            set
            {
                _ammoSource = value;
                if (_firearm == null)
                {
                    return;
                }

                _firearm.Reload.Rebind(value);
                if (value != null)
                {
                    // A gun equipped before this bind has no later EquipWeapon to settle it.
                    SettleActiveReserve();
                }
            }
        }

        // The existing reserve dictionary is keyed by weaponId; the seam speaks ammoId. Today's default
        // therefore maps every ammoId to the equipped weapon's own reserve.
        private string CurrentReserveKey(string ammoId)
        {
            return _firearm != null ? _firearm.WeaponId : string.Empty;
        }

        public Vector3 AimPoint => _aimPoint;

        public bool HasMeleeEquipped =>
            equippedWeapon != null && equippedWeapon.weaponCategory == WeaponCategory.Melee;

        /// <summary>True while the existing sheath state machine reports the weapon in hand.</summary>
        public bool IsWeaponDrawn => !IsSheathed;

        public void SetAiming(bool aiming)
        {
            _isAiming = aiming;
        }

        /// <summary>The last aimed-at or hit unit, cached until `aimTargetMemorySeconds` elapses.</summary>
        public bool TryGetAimTarget(out GameObject target)
        {
            if (_aimTargetObject != null && Time.time <= _aimTargetExpiresAt)
            {
                target = _aimTargetObject;
                return true;
            }

            _aimTargetObject = null;
            target = null;
            return false;
        }

        public bool TryReload()
        {
            if (_firearm == null || _firearm.Reload.IsReloading)
            {
                return false;
            }

            // A full bag kept the starting grant out of the bag, so ReserveRounds still reads 0. Retry
            // before the reserve guard: this is the "next reload" event the debt is owed at.
            RetrySettleActiveReserve();

            if (_firearm.Magazine.IsFull || ReserveRounds <= 0)
            {
                return false;
            }

            if (!_firearm.Reload.TryStart(Time.timeAsDouble, SpecialityReloadSeconds(_firearm.Data)))
            {
                return false;
            }

            PublishReload(WeaponReloadPhase.Started);
            return true;
        }

        /// <summary>
        ///     Trigger-controlled fire. Direct control calls this every frame while LMB is held and
        ///     not at all on release, so a "press" is a call after a frame with no call.
        /// </summary>
        public bool TryFireAt(Vector3 aimPoint, bool triggerHeld)
        {
            if (!HasFirearmEquipped)
            {
                return false;
            }

            var pressed = _triggerLatch.Update(triggerHeld, Time.frameCount);
            return TryFireAtInternal(aimPoint, triggerHeld, pressed);
        }

        // One press per call for the RTS/AI path: cadence still gates the actual shots.
        private bool TryFireAtInternal(Vector3 aimPoint, bool triggerHeld, bool pressed)
        {
            _aimPoint = aimPoint;
            if (!triggerHeld || _firearm == null)
            {
                return false;
            }

            var now = Time.timeAsDouble;
            var shots = _firearm.Cadence.ConsumeShots(now, true, pressed);
            if (shots <= 0)
            {
                return false;
            }

            if (_firearm.Magazine.IsEmpty)
            {
                // The cadence gate above already rate-limits this branch: Semi needs a fresh press, Auto one
                // shot interval. Keying it on `pressed` alone is why the play test measured NEITHER a reload nor
                // a dry fire - a held trigger never produces a second press, so an empty magazine was silent.
                //
                // Publish the click only when no reload starts: a gun with reserve ammo auto-reloads, and a
                // click before that reload was the reported nit. Reserve 0 still clicks every cadence slot.
                // Re-offer a debt the full bag refused BEFORE the gate reads ReserveRounds, so the shot that
                // empties the magazine also pays the grant if there is room again. Cadence-gated: the
                // per-frame HUD path (ReadReserveRounds) never settles.
                RetrySettleActiveReserve();
                var reloading = _firearm.Reload.IsReloading;
                var reloadStarted = false;
                if (EmptyMagazineResponse.ShouldAttemptReload(
                        autoReloadOnEmpty,
                        _firearm.Magazine.IsFull,
                        reloading,
                        ReserveRounds))
                {
                    reloadStarted = TryReload();
                }

                if (EmptyMagazineResponse.ShouldPublishDryFire(reloadStarted, reloading))
                {
                    PublishDryFire();
                }

                return false;
            }

            FaceAimPointIfAllowed(aimPoint);
            var fired = false;
            for (var i = 0; i < shots; i++)
            {
                if (!_firearm.Magazine.TryConsumeRound())
                {
                    break;
                }

                CurrentAmmo = _firearm.Magazine.Rounds;
                _reserveRoundsByWeapon[_firearm.WeaponId] = _firearm.Magazine.Reserve;
                FireShot(_firearm.Data, aimPoint);
                fired = true;
            }

            // Reload the moment the magazine runs dry, not on the next trigger pull: the expected behaviour is
            // that a held trigger empties the gun and the reload starts by itself.
            if (fired && autoReloadOnEmpty && _firearm.Magazine.IsEmpty)
            {
                TryReload();
            }

            return fired;
        }

        // ── Equip / tick ────────────────────────────────────────────────────────────────────

        // Its own lifecycle method (not a hook inside the existing Update) so bow.diff's Update
        // hunk keeps applying byte-for-byte. Ordering against the sheath FSM does not matter.
        private void LateUpdate()
        {
            TickFirearm(Time.timeAsDouble);
            TickGripLateUpdate();
        }

        private void SyncFirearmState(WeaponData weaponData)
        {
            if (_firearm != null)
            {
                // Remember what this gun had BEFORE it leaves the hand (see WeaponSystem.Firearm.MagazineMemory.cs).
                RememberLoadedRounds(_firearm);

                if (_firearm.Reload.IsReloading)
                {
                    _firearm.Reload.Cancel();
                    PublishReload(WeaponReloadPhase.Cancelled);
                }

                _firearm = null;
            }

            _isAiming = false;
            _triggerLatch.Reset();
            _roundsSinceTracer = 0;
            _aimTargetObject = null;
            _aimPoint = transform.position;

            if (weaponData == null || !weaponData.IsFirearm)
            {
                return;
            }

            if (_firearmRandom == null)
            {
                var seed = OwnerUnit != null ? OwnerUnit.GetInstanceID() : GetInstanceID();
                _firearmRandom = new SystemRandomSource(seed);
            }

            var weaponId = weaponData.weaponId ?? string.Empty;

            // Grant once per weapon: an entry left AT ZERO by ClearActiveReserve is "already granted"
            // and must never be refilled, or unequip/re-equip (or a save round-trip) would duplicate it.
            var reserve = AmmoReserveLedger.GrantIfAbsent(
                _reserveRoundsByWeapon,
                weaponId,
                weaponData.StartingReserveRounds);

            var capacity = weaponData.magazineSize > 0 ? weaponData.magazineSize : 0;

            // A weaponId seen for the first time is still a full magazine. A weapon that was put away
            // restores the rounds it actually had instead of a free refill.
            var loaded = ResolveLoadedOnEquip(weaponId, capacity);
            var magazine = new MagazineState(capacity, loaded, reserve);
            magazine.Reserve = reserve;
            CurrentAmmo = magazine.Rounds;
            _reserveRoundsByWeapon[weaponId] = magazine.Reserve;

            var rpm = weaponData.RoundsPerMinute > 0f
                ? weaponData.RoundsPerMinute
                : weaponData.fireRate * 60f;
            _firearm = new FirearmRuntime
            {
                Data = weaponData,
                WeaponId = weaponId,
                Magazine = magazine,
                // The RAW field, not the getter: null is the explicit default path in ReloadState (the
                // magazine's own reserve). Passing the default ReserveAmmoSource here would hide which
                // store owns the rounds and make an external reload spend Magazine.Reserve twice.
                Reload = new ReloadState(magazine, _ammoSource, weaponData.ammoId),
                Cadence = new FireCadence(weaponData.TriggerMode, rpm, weaponData.BurstCount),
                Bloom = default
            };
            _lastFirearmTick = Time.timeAsDouble;

            // Every EquipWeapon path (police AI, grip slot switch, quick swap) lands here, so one call
            // here pays the starting reserve the bag was owed without repeating it in each caller.
            SettleActiveReserve();
        }

        private void TickFirearm(double now)
        {
            if (_firearm == null)
            {
                return;
            }

            if (_firearm.Reload.IsReloading && _firearm.Reload.Tick(now))
            {
                CurrentAmmo = _firearm.Magazine.Rounds;
                _reserveRoundsByWeapon[_firearm.WeaponId] = _firearm.Magazine.Reserve;
                PublishReload(WeaponReloadPhase.Completed);
            }

            var deltaSeconds = (float)(now - _lastFirearmTick);
            _lastFirearmTick = now;
            if (deltaSeconds > 0f && _firearm.Data.BloomPerShotDegrees > 0f)
            {
                _firearm.Bloom.Decay(deltaSeconds, _firearm.Data.BloomRecoveryDegreesPerSecond);
            }
        }

        private void FaceAimPointIfAllowed(Vector3 aimPoint)
        {
            if (OwnerUnit == null || OwnerUnit.Controller == null)
            {
                return;
            }

            var controller = OwnerUnit.Controller;
            if (controller.IsDirectDriving)
            {
                return;
            }

            var planar = aimPoint - transform.position;
            planar.y = 0f;
            if (planar.sqrMagnitude < 0.0001f)
            {
                return;
            }

            controller.RotateTowardsPosition(aimPoint, 720f);
        }

        // ── Persistence helpers (save provider owns the DTO; no runtime types leak into it) ──

        public void WriteReserveRounds(List<WeaponReserveSaveEntry> target)
        {
            if (target == null)
            {
                return;
            }

            target.Clear();
            foreach (var pair in _reserveRoundsByWeapon)
            {
                target.Add(new WeaponReserveSaveEntry { weaponId = pair.Key, rounds = pair.Value });
            }
        }

        public void SetReserveRounds(string weaponId, int rounds)
        {
            if (string.IsNullOrEmpty(weaponId))
            {
                return;
            }

            var clamped = Mathf.Max(0, rounds);
            _reserveRoundsByWeapon[weaponId] = clamped;
            if (_firearm != null && _firearm.WeaponId == weaponId)
            {
                _firearm.Magazine.Reserve = clamped;
            }
        }

        public int GetReserveRounds(string weaponId)
        {
            if (string.IsNullOrEmpty(weaponId))
            {
                return 0;
            }

            if (_firearm != null && _firearm.WeaponId == weaponId)
            {
                return _firearm.Magazine.Reserve;
            }

            return _reserveRoundsByWeapon.TryGetValue(weaponId, out var rounds) ? rounds : 0;
        }

        // ── Events / small shared helpers ───────────────────────────────────────────────────

        private void PublishReload(WeaponReloadPhase phase)
        {
            if (_firearm == null)
            {
                return;
            }

            CoreEventBus.PublishGlobal(new WeaponReloadEvent
            {
                Shooter = OwnerUnit,
                Position = EventPosition(),
                Kind = ResolveWeaponKind(_firearm.Data.FirearmClass),
                Phase = phase
            });
        }

        private void PublishDryFire()
        {
            CoreEventBus.PublishGlobal(new WeaponDryFireEvent
            {
                Shooter = OwnerUnit,
                Position = EventPosition(),
                Kind = ResolveWeaponKind(_firearm.Data.FirearmClass)
            });
        }

        private Vector3 EventPosition()
        {
            return _muzzlePoint != null ? _muzzlePoint.position : transform.position;
        }

        private static WeaponKind ResolveWeaponKind(FirearmClass firearmClass)
        {
            switch (firearmClass)
            {
                case FirearmClass.Rifle:
                    return WeaponKind.Rifle;
                case FirearmClass.Shotgun:
                    return WeaponKind.Shotgun;
                default:
                    return WeaponKind.Pistol;
            }
        }

        private void RememberAimTarget(GameObject target)
        {
            if (target == null)
            {
                return;
            }

            _aimTargetObject = target;
            _aimTargetExpiresAt = Time.time + aimTargetMemorySeconds;
        }
    }
}

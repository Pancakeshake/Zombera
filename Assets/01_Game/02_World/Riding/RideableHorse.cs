// Scope: one rideable horse body — state, health, tuning, rider binding, input and the per-frame pose write.
using System;
using UnityEngine;
using UnityEngine.InputSystem;
using Zombera.Characters;
using Zombera.Characters.Riding;
using Zombera.Combat;
using Zombera.Core;
using Zombera.Driving;
using Zombera.Riding;
using Zombera.World.Traffic;

namespace Zombera.World.Riding
{
    /// <summary>
    ///     Runs the Unity-free horse model while a rider is seated, then resolves obstacles, grounds the body
    ///     and writes the pose. A riderless horse stands and regenerates stamina. Yaw follows Unity: 0 faces
    ///     +Z and 90 faces +X.
    /// </summary>
    public sealed partial class RideableHorse : MonoBehaviour, IDamageable, IMountMotion
    {
        private const float MinMovingSpeed = 0.0001f;

        /// <summary>Height of the horse body from the root, shared by the shot collider and the obstacle cast.</summary>
        public const float BodyHeight = HorseShotBox.DefaultBodyHeight;

        [Header("Gait")]
        [SerializeField] private float _walkSpeed = 1.8f;
        [SerializeField] private float _trotSpeed = 4f;
        [SerializeField] private float _canterSpeed = 7.5f;
        [SerializeField] private float _gallopSpeedScale = 1f;
        [SerializeField] private float _lanceReferenceSpeed = 13f;
        [SerializeField] private float _acceleration = 3.5f;
        [SerializeField] private float _deceleration = 5f;
        [SerializeField] private float _hardHaltDeceleration = 9f;
        [SerializeField] private float _walkTurnRateDegrees = 140f;

        [Header("Stamina")]
        [SerializeField] private float _staminaMax = 100f;
        [SerializeField] private float _staminaDrainGallopPerSecond = 100f / 45f;

        [Header("Health")]
        [SerializeField] private float _horseMaxHealth = 300f;

        [Header("Crash")]
        [Tooltip("Seed for the thrown-rider roll; the same seed replays the same crash outcomes.")]
        [SerializeField] private int _crashRandomSeed = 20261031;

        [Header("Tack")]
        [SerializeField] private Transform _saddle;
        [SerializeField] private Transform _stirrupLeft;
        [SerializeField] private Transform _stirrupRight;
        [SerializeField] private Transform _reinLeft;
        [SerializeField] private Transform _reinRight;

        [Header("Footprint")]
        [SerializeField] private float _halfWidth = 0.45f;
        [SerializeField] private float _halfLength = 1.1f;

        /// <summary>
        ///     Tuning nudge added on top of the rider's measured hips height. Zero puts the hips on the saddle
        ///     for any UMA body; a positive Y lifts the rider, a negative Y sinks them.
        /// </summary>
        [SerializeField] private Vector3 _riderSeatOffset = Vector3.zero;

        private const float DeathRollSeconds = 0.6f;

        private HorseTuning _tuning;
        private HorseState _state;
        private HorseHealth _health;
        private RidingSkillEffects _effects = RidingSkillEffects.ForLevel(1);
        private readonly RidingXpMeter _xpMeter = new();
        private string _persistentId;
        private Unit _rider;
        private IRandomSource _crashRandom;
        private NoiseRateGate _noiseGate;
        private Quaternion _deathRollBaseRotation;
        private float _deathRollElapsed;
        private bool _deathTriggered;

        /// <summary>Raised after body damage is applied, with the amount that was taken.</summary>
        public event Action<float> Damaged;

        /// <summary>Raised after a rider takes the saddle.</summary>
        public event Action Mounted;

        public HorseState State => _state;
        public float Speed => _state.Speed;
        public HorseGait Gait => _state.Gait;
        public HorseHealth Health => _health;
        public HorseTuning Tuning => _tuning;
        public Unit Rider => _rider;
        public bool IsDead => _health.IsDead;
        public bool IsAvailable => _rider == null && !_health.IsDead;

        /// <summary>The reason from the last ridden tick; <see cref="BlockReason.None" /> while it moved.</summary>
        public BlockReason LastBlockReason { get; private set; }

        /// <summary>True once a rider has taken the saddle; a stray is saved only after it is owned.</summary>
        public bool Owned { get; private set; }

        /// <summary>Stable across saves and reloads; assigned on spawn and adopted from the save row.</summary>
        public string PersistentId => _persistentId;

        /// <summary>Save row kind; one placeholder horse exists, so the value is informational today.</summary>
        public string Kind => HorseSaveMapper.DefaultKind;

        public float HalfWidth => _halfWidth;
        public float HalfLength => _halfLength;
        public HorseShotBox BodyBox => new HorseShotBox(_halfWidth, _halfLength, BodyHeight);
        public Vector3 RiderSeatOffset => _riderSeatOffset;
        public Transform Saddle => _saddle;
        public Transform StirrupLeft => _stirrupLeft;
        public Transform StirrupRight => _stirrupRight;
        public Transform ReinLeft => _reinLeft;
        public Transform ReinRight => _reinRight;

        private void Awake()
        {
            BuildTuning();
            if (string.IsNullOrEmpty(_persistentId)) _persistentId = NewPersistentId();
            _crashRandom = new SystemRandomSource(_crashRandomSeed);
            _noiseGate.MinIntervalSeconds = 1f;
            _health = new HorseHealth(_horseMaxHealth);
            _state.X = transform.position.x;
            _state.Z = transform.position.z;
            _state.YawDegrees = NormalizeYaw(transform.eulerAngles.y);
            _state.Speed = 0f;
            _state.Gait = HorseGait.Halt;
            _state.Stamina = _tuning.StaminaMax;
            SnapGrounding();
        }

        private void OnEnable()
        {
            RideableHorseRegistry.Register(this);
        }

        private void OnDisable()
        {
            SetShotColliderEnabled(true);
            RideableHorseRegistry.Unregister(this);
        }

        private void OnDestroy()
        {
            var service = RidingService.Instance;
            if (service != null) service.NotifyHorseDestroyed(this);
        }

        private void Update()
        {
            var manager = GameManager.Instance;
            if (manager == null || manager.CurrentState != GameState.Playing) return;

            var deltaSeconds = Time.deltaTime;
            if (deltaSeconds <= 0f) return;

            // A dead horse never ticks its model again; it only finishes the side roll.
            if (IsDead)
            {
                TickDeathRoll(deltaSeconds);
                return;
            }

            if (_rider == null)
            {
                TickRiderless(deltaSeconds);
                return;
            }

            TickRidden(deltaSeconds);
        }

        /// <summary>Binds a rider and resets the pose to the horse's current transform.</summary>
        public void Seat(Unit rider, in RidingSkillEffects effects)
        {
            if (rider == null) return;

            _rider = rider;
            _effects = effects.WithGallopSpeedScale(_gallopSpeedScale);
            Owned = true;
            LastBlockReason = BlockReason.None;
            _state.X = transform.position.x;
            _state.Z = transform.position.z;
            _state.YawDegrees = NormalizeYaw(transform.eulerAngles.y);
            _state.Speed = 0f;
            _state.Gait = HorseGait.Halt;
            SnapGrounding();
            WritePose();
            // Ridden: the root box must not block the rider's shots or melee LOS; contact/crash still damage it.
            SetShotColliderEnabled(false);
            Mounted?.Invoke();
        }

        /// <summary>Points the body at a yaw without moving it; probes use this to face a slope, water or wall.</summary>
        public void FaceHeading(float yawDegrees)
        {
            _state.YawDegrees = NormalizeYaw(yawDegrees);
            WritePose();
        }

        /// <summary>Forgets the rider and stops the horse; health and stamina stay with the horse.</summary>
        public void Release()
        {
            _rider = null;
            _state.Speed = 0f;
            _state.Gait = HorseGait.Halt;
            LastBlockReason = BlockReason.None;
            SetShotColliderEnabled(true);
        }

        /// <summary>Applies body damage from any source; never below zero. Zero health kills the horse once.</summary>
        public void ApplyDamage(float amount)
        {
            if (amount <= 0f || _health.IsDead) return;

            _health.Apply(amount);
            Damaged?.Invoke(amount);
            if (_health.IsDead) HandleDeath(_state.Speed);
        }

        /// <summary>IDamageable route: a bullet or blast goes through the same health pool and death path.</summary>
        public void TakeDamage(float amount, GameObject source = null)
        {
            ApplyDamage(amount);
        }

        /// <summary>Restores health up to the pool's maximum; a dead horse stays dead.</summary>
        public void Heal(float amount)
        {
            if (amount <= 0f || _health.IsDead) return;

            _health.Current = Mathf.Min(_health.Max, _health.Current + amount);
        }

        /// <summary>Kills the horse through the same path as lethal damage, so the rider is still thrown.</summary>
        public void Die()
        {
            if (_health.IsDead) return;

            ApplyDamage(_health.Current);
        }

        private void TickRidden(float deltaSeconds)
        {
            var sample = BuildTerrainSample(deltaSeconds);
            var verdict = TerrainRules.Evaluate(in sample, _tuning);
            LastBlockReason = verdict.Blocked ? verdict.Reason : BlockReason.None;

            // The model clears speed when blocked, so the crash has to be classified before Advance.
            if (HorseCrash.IsCrash(verdict.Reason, _state.Speed, _tuning))
            {
                HandleCrash(_state.Speed);
                if (IsDead || _rider == null) return;
            }

            var input = ReadInput();
            var previousX = _state.X;
            var previousZ = _state.Z;
            HorseModel.Advance(ref _state, in input, _tuning, in _effects, in verdict, deltaSeconds);
            TickGrounding(deltaSeconds);
            WritePose();
            TickTrample(previousX, previousZ);
            TickExperience(previousX, previousZ);
            PublishRideNoise();
        }

        /// <summary>Damages the horse once, then rolls the skill's throw chance and throws the rider if it lands.</summary>
        private void HandleCrash(float speed)
        {
            ApplyDamage(HorseCrash.HorseDamage(speed, _effects.GallopTopSpeed, _tuning));
            if (IsDead) return;
            if (!HorseCrash.RollThrown(speed, _effects.GallopTopSpeed, in _effects, _tuning, _crashRandom)) return;

            var riderDamage = HorseCrash.RiderDamage(speed, _effects.GallopTopSpeed, _tuning);
            var service = RidingService.Instance;
            if (service != null)
            {
                service.NotifyHorseCrash(this, riderDamage);
                return;
            }

            ThrowRiderDirect(riderDamage);
        }

        /// <summary>Zero health: the rider is thrown, the horse stays dead and the body rolls onto its side.</summary>
        private void HandleDeath(float speed)
        {
            if (_deathTriggered) return;

            _deathTriggered = true;
            _state.Speed = 0f;
            _state.Gait = HorseGait.Halt;
            // The rider is thrown, so the body is riderless and shootable from here on.
            SetShotColliderEnabled(true);
            _deathRollBaseRotation = transform.rotation;
            _deathRollElapsed = 0f;

            var rider = _rider;
            var riderDamage = HorseCrash.RiderDamage(speed, _effects.GallopTopSpeed, _tuning);
            var service = RidingService.Instance;
            if (service != null) service.NotifyHorseKilled(this, riderDamage);
            else ThrowRiderDirect(riderDamage);

            CoreEventBus.PublishGlobal(new HorseKilledEvent
            {
                Rider = rider,
                Horse = gameObject,
                HorseKey = gameObject.GetHashCode(),
                Position = transform.position
            });
        }

        /// <summary>Host absent: still separates rider and horse and routes the rider damage through the damage system.</summary>
        private void ThrowRiderDirect(float riderDamage)
        {
            var rider = _rider;
            if (rider == null) return;

            Release();
            if (rider.Health != null)
            {
                DamageSystem.ApplyDamage(rider.Health, riderDamage, DamageType.Generic, gameObject);
            }
        }

        /// <summary>No death clip exists, so the dead body eases onto its side over 0.6 s instead.</summary>
        private void TickDeathRoll(float deltaSeconds)
        {
            if (_deathRollElapsed >= DeathRollSeconds) return;

            _deathRollElapsed += deltaSeconds;
            var t = Mathf.Clamp01(_deathRollElapsed / DeathRollSeconds);
            var eased = t * t * (3f - 2f * t);
            var target = _deathRollBaseRotation * Quaternion.AngleAxis(90f, Vector3.forward);
            var rotation = Quaternion.Slerp(_deathRollBaseRotation, target, eased);
            var y = _grounding.Initialized ? _grounding.Y : transform.position.y;
            transform.SetPositionAndRotation(new Vector3(_state.X, y, _state.Z), rotation);
        }

        /// <summary>Hoofbeats use the same NoiseEvent path and one-per-second gate as the car's engine.</summary>
        private void PublishRideNoise()
        {
            if (_state.Speed <= MinMovingSpeed) return;
            if (!_noiseGate.TryFire(Time.time)) return;

            // A hoof NoiseType belongs to Stealth; until it lands, hoofbeats are Generic.
            CoreEventBus.PublishGlobal(new NoiseEvent
            {
                Position = transform.position,
                Radius = _tuning.NoiseRadiusForGait(_state.Gait),
                NoiseType = NoiseType.Generic,
                Source = gameObject
            });
        }

        /// <summary>No rider: stand still and let the model regenerate stamina at the halt rate.</summary>
        private void TickRiderless(float deltaSeconds)
        {
            _state.Gait = HorseGait.Halt;
            _state.Speed = 0f;
            HorseInput idle = default;
            HorseModel.Advance(ref _state, in idle, _tuning, in _effects, in TerrainVerdict.Open, deltaSeconds);
        }

        private HorseInput ReadInput()
        {
            HorseInput input = default;
            var keyboard = Keyboard.current;
            if (keyboard != null)
            {
                input.GaitUp = keyboard.wKey.wasPressedThisFrame;
                input.GaitDown = keyboard.sKey.wasPressedThisFrame;
                input.Steer = (keyboard.dKey.isPressed ? 1f : 0f) - (keyboard.aKey.isPressed ? 1f : 0f);
                input.HardHalt = keyboard.spaceKey.isPressed;
            }

            if (!RidingSyntheticInput.Enabled) return input;

            // |= is non-short-circuit, so a queued synthetic gait press is still consumed when W is held.
            input.GaitUp |= RidingSyntheticInput.ConsumeGaitUp();
            input.GaitDown |= RidingSyntheticInput.ConsumeGaitDown();
            input.Steer += RidingSyntheticInput.Steer;
            input.HardHalt |= RidingSyntheticInput.ConsumeHardHalt();
            return input;
        }

        private void WritePose()
        {
            var y = _grounding.Initialized ? _grounding.Y : transform.position.y;
            var yaw = Quaternion.Euler(0f, _state.YawDegrees, 0f);
            var rotation = TrafficCarGrounding.Compose(yaw, in _grounding);
            transform.SetPositionAndRotation(new Vector3(_state.X, y, _state.Z), rotation);
        }

        private static float NormalizeYaw(float degrees)
        {
            var wrapped = degrees % 360f;
            if (wrapped < 0f) wrapped += 360f;
            return wrapped >= 360f ? 0f : wrapped;
        }

        /// <summary>Meters moved since the last tick; pays Riding XP at the driving flush cadence.</summary>
        private void TickExperience(float previousX, float previousZ)
        {
            var deltaX = _state.X - previousX;
            var deltaZ = _state.Z - previousZ;
            var distance = Mathf.Sqrt((deltaX * deltaX) + (deltaZ * deltaZ));
            _xpMeter.Advance(distance, _state.Speed);
            if (!_xpMeter.TryFlush(out var xp)) return;

            var stats = _rider != null ? _rider.Stats : null;
            if (stats == null) return;

            stats.RecordSkillUse(UnitStatKey.Riding, xp);
            // UnitStats has no level-up event, so every paid flush re-reads the effect bundle.
            _effects = RidingSkillEffects.ForLevel(RidingLevel.For(_rider)).WithGallopSpeedScale(_gallopSpeedScale);
        }

        /// <summary>Capture for the save provider; dead horses keep health 0 and still save.</summary>
        public HorseSaveState ToSaveState()
        {
            var position = transform.position;
            return new HorseSaveState(
                _persistentId,
                position.x,
                position.y,
                position.z,
                _state.YawDegrees,
                _health.Current,
                _state.Stamina,
                Owned,
                Kind);
        }

        /// <summary>Restores one saved row; a zero-health row comes back dead, on its side and unavailable.</summary>
        public void RestoreFromSave(in HorseSaveState state)
        {
            if (!string.IsNullOrEmpty(state.Id)) _persistentId = state.Id;
            Owned = state.Owned;

            var yaw = NormalizeYaw(state.Yaw);
            transform.SetPositionAndRotation(
                new Vector3(state.X, state.Y, state.Z),
                Quaternion.Euler(0f, yaw, 0f));

            _state.X = state.X;
            _state.Z = state.Z;
            _state.YawDegrees = yaw;
            _state.Speed = 0f;
            _state.Gait = HorseGait.Halt;
            _state.Stamina = Mathf.Clamp(state.Stamina, 0f, _tuning.StaminaMax);
            _health.Current = Mathf.Clamp(state.Health, 0f, _health.Max);
            SetShotColliderEnabled(true);

            SnapGrounding();

            if (!_health.IsDead)
            {
                WritePose();
                return;
            }

            _deathTriggered = true;
            _deathRollElapsed = DeathRollSeconds;
            _deathRollBaseRotation = Quaternion.Euler(0f, yaw, 0f);
            var target = _deathRollBaseRotation * Quaternion.AngleAxis(90f, Vector3.forward);
            var y = _grounding.Initialized ? _grounding.Y : transform.position.y;
            transform.SetPositionAndRotation(new Vector3(_state.X, y, _state.Z), target);
        }

        private static string NewPersistentId()
        {
            return "horse-" + Guid.NewGuid().ToString("N");
        }

        private void BuildTuning()
        {
            _tuning = new HorseTuning
            {
                WalkSpeed = _walkSpeed,
                TrotSpeed = _trotSpeed,
                CanterSpeed = _canterSpeed,
                LanceReferenceSpeed = _lanceReferenceSpeed,
                Acceleration = _acceleration,
                Deceleration = _deceleration,
                HardHaltDeceleration = _hardHaltDeceleration,
                WalkTurnRateDegrees = _walkTurnRateDegrees,
                StaminaMax = _staminaMax,
                StaminaDrainGallopPerSecond = _staminaDrainGallopPerSecond,
                HorseMaxHealth = _horseMaxHealth
            };
        }

        /// <summary>True only while the model is moving; used by the gait player's weight read.</summary>
        public bool IsMoving => _state.Speed > MinMovingSpeed;
    }
}

// ArenaFighterState.cs — Per-fighter runtime state data container for CombatArenaSim.
// Gate G2 parity: netstandard2.1, C# 9, zero UnityEngine refs, zero System.Text.Json.

using Zombera.Sim;

namespace Zombera.Combat.Melee.Actions
{
    /// <summary>Complete per-fighter runtime state inside the pure 30 Hz combat simulation.</summary>
    public sealed class ArenaFighterState
    {
        public int Id;
        public string Name;
        public CombatFaction Faction;
        public string Sex;
        public CombatWeaponKind Weapon;
        public float SkillLevel;
        public float Strength;
        public float Agility;

        public float Hp;
        public float MaxHp;
        public float Stamina;
        public float MaxStamina;
        public float Poise;
        public float MaxPoise;

        public SimVec3 Pos;
        public SimVec3 Vel;
        public float YawDeg;

        public MeleePhase Phase;
        public float PhaseTimer;
        public float PhaseDuration;
        public string ActiveClip;
        public float ClipNormTime;
        public float ClipDuration;
        public float ReleaseStartNorm;
        public float ReleaseEndNorm;
        public float RecoveryStartNorm;
        public float RecoveryEndNorm = 1f;
        public SwingDirection SwingDir;
        public SwingDirection GuardDir;
        public int SwingSerial;
        public bool IsHeavySwing;
        public bool IsShove;
        public bool WasDeflected;

        private readonly int[] _hitTargets = new int[8];
        private int _hitTargetCount;

        public SimVec3 PrevBladeBase;
        public SimVec3 PrevBladeTip;
        public SimVec3 LastBladeBase;
        public SimVec3 LastBladeTip;
        public bool HasPrevBlade;

        public float RiposteReadyUntil;
        public float GuardRaisedAt;
        public float ParryCooldownUntil;
        public float GuardLockoutUntil;
        public float DodgeCooldownUntil;
        public float ShoveCooldownUntil;
        public float RetreatAfterKickUntil;
        public float GrabCooldownUntil;
        public float NextDecisionTime;
        public float LastSwingEndTime;
        public int ComboCount;
        public SimVec2 DodgeDirXZ;

        public int GrabPartnerId;
        public float GrabTimer;
        public float GrabBreakProgress;
        public float GrabPropensityBonus;

        public int Ammo;
        public int MaxAmmo;
        public int GrenadesLeft;
        public int AimTargetId;
        public bool HasAnchor;
        public SimVec3 AnchorPos;
        public bool HasFormationSlot;
        public float FormationAnchorX;
        public float FormationAnchorZ;
        public float FormationFacingRad;
        public FormationRole FormationRole;
        public float FormationMaxDriftM;
        public float FormationSlotLocalX;
        public float FormationSlotLocalZ;
        public bool IsFlanking;
        public FormationTacticalMode FormationTacticalMode;
        public int EngagedTargetId = -1;

        public MountKind MountKind;
        public MountedAttackMode MountedAttackMode;
        public int MountId = -1;
        public float MountSpeedMps;
        public float MountHeadingRad;
        public float LeanOutRatio;
        public float PeakLeanOutRatio;
        public bool LanceCouched;
        public float MountPosX;
        public float MountPosY;
        public float MountPosZ;
        public float MountHalfWidth;
        public float MountHalfLength;
        public float SeatLocalX;
        public float SeatLocalY;
        public float SeatLocalZ;
        public float LanceCooldownUntil;

        public CombatStance Stance;
        public float AimPitchRad;
        public float ElevationY;
        public float MuzzleClearanceM;
        public bool IsElevationManaged;
        public float StandUpUntil;

        public long LastHitReceivedTick = -100;
        public long LastReactionEnteredTick = -100;

        public int StaggerCount;
        public int BlocksCount;
        public int ParriesCount;
        public int HitsLanded;
        public int SwingsStarted;
        public int ComboSwings;
        public int DodgesCount;
        public int ShovesCount;
        public int GrabsSuffered;
        public int BitesSuffered;
        public int Kills;
        public float DamageDealt;
        public float DamageTaken;

        public bool IsAlive => Phase != MeleePhase.Dead && Hp > 0f;
        public bool IsDown => Phase == MeleePhase.Down || Phase == MeleePhase.GettingUp;
        public bool IsBlocking => Phase == MeleePhase.Guard || Phase == MeleePhase.Parry;

        /// <summary>0 while upright or early in airborne fall; ramps 0..1 as knockdown reaches the floor.</summary>
        public float DownProgress01
        {
            get
            {
                if (Phase == MeleePhase.Dead) return SimMath.Clamp01((ClipNormTime - 0.25f) / 0.50f);
                if (Phase == MeleePhase.GettingUp) return SimMath.Clamp01(1f - ClipNormTime / 0.70f);
                if (Phase != MeleePhase.Down) return 0f;
                if (ActiveClip == "KI_Knockdown_Ground") return 1f;
                return SimMath.Clamp01((ClipNormTime - 0.42f) / 0.42f);
            }
        }

        public bool IsIncapacitated =>
            Phase == MeleePhase.Dead || Phase == MeleePhase.StaggerLight || Phase == MeleePhase.StaggerHeavy ||
            Phase == MeleePhase.Down || Phase == MeleePhase.GettingUp || Phase == MeleePhase.GuardBroken ||
            Phase == MeleePhase.Grabbed || Phase == MeleePhase.Grabbing;

        public int HitTargetsCount => _hitTargetCount;

        public bool HasHitTarget(int targetId)
        {
            for (var i = 0; i < _hitTargetCount; i++)
            {
                if (_hitTargets[i] == targetId) return true;
            }
            return false;
        }

        public void RecordHitTarget(int targetId)
        {
            if (_hitTargetCount >= _hitTargets.Length || HasHitTarget(targetId)) return;
            _hitTargets[_hitTargetCount++] = targetId;
        }

        public void ClearHitTargets()
        {
            _hitTargetCount = 0;
        }
    }
}

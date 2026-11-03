using UnityEngine;

namespace Zombera.Audio
{
    /// <summary>Every cue authored for v1, A1, A2, A3, A4, the v3j player-vehicle crash, the v3m RPR blast and the v3p casings, plus <see cref="None" />.</summary>
    public enum SfxCueKind
    {
        None = 0,
        FootstepConcrete,
        FootstepDirt,
        FootstepWood,
        FootstepZombie,
        MeleeSwing,
        MeleeHitFlesh,
        MeleeBlock,
        MeleeDodge,
        ZombieGroan,
        ZombieAttack,
        ZombieDeath,
        ZombieRise,
        BodyFall,
        DoorOpen,
        DoorClose,
        CarEngineLoop,
        CarHorn,
        BikeEngineLoop,
        UiClick,
        UiConfirm,
        LootPickup,
        BuildPlace,
        Gunshot,
        AmbDay,
        AmbNight,
        AmbCity,
        AmbWind,
        TakedownKnifeStab,
        TakedownChoke,
        TakedownBluntHit,
        TakedownFailStruggle,
        VoiceAlarmShout,
        PickpocketFumble,
        AmbRainLight,
        AmbRainHeavy,
        AmbStormWind,
        ThunderStrike,
        ThunderDistant,
        MeleeParry,
        MeleeBlockBreak,
        VehicleCrash,
        GunPistolFire,
        GunShotgunFire,
        GunSuppressedFire,
        GunReload,
        GunReloadShotgun,
        GunReloadDone,
        GunPump,
        GunDryFire,
        BulletImpactWorld,
        BulletImpactFlesh,
        GunExplosion,
        CasingPistol,
        CasingRifle,
        CasingShotgun,
        CasingHeavy
    }

    /// <summary>Scene-visible index of the 33 v1 + A1 cues, 5 A2 weather cues, 2 A3 combat cues, the v3j crash, 10 A4 firearm cues, the v3m RPR blast, the four v3p casing cues and the three v3t fire loops (fields only; no SfxCueKind value yet).</summary>
    [CreateAssetMenu(menuName = "Zombera/Audio/Sfx Cue Library", fileName = "SfxCueLibrary")]
    public sealed class SfxCueLibrary : ScriptableObject
    {
        [SerializeField] private SfxCue _footstepConcrete;
        [SerializeField] private SfxCue _footstepDirt;
        [SerializeField] private SfxCue _footstepWood;
        [SerializeField] private SfxCue _footstepZombie;
        [SerializeField] private SfxCue _meleeSwing;
        [SerializeField] private SfxCue _meleeHitFlesh;
        [SerializeField] private SfxCue _meleeBlock;
        [SerializeField] private SfxCue _meleeDodge;
        [SerializeField] private SfxCue _zombieGroan;
        [SerializeField] private SfxCue _zombieAttack;
        [SerializeField] private SfxCue _zombieDeath;
        [SerializeField] private SfxCue _zombieRise;
        [SerializeField] private SfxCue _bodyFall;
        [SerializeField] private SfxCue _doorOpen;
        [SerializeField] private SfxCue _doorClose;
        [SerializeField] private SfxCue _carEngineLoop;
        [SerializeField] private SfxCue _carHorn;
        [SerializeField] private SfxCue _bikeEngineLoop;
        [SerializeField] private SfxCue _uiClick;
        [SerializeField] private SfxCue _uiConfirm;
        [SerializeField] private SfxCue _lootPickup;
        [SerializeField] private SfxCue _buildPlace;
        [SerializeField] private SfxCue _gunshot;
        [SerializeField] private SfxCue _ambDay;
        [SerializeField] private SfxCue _ambNight;
        [SerializeField] private SfxCue _ambCity;
        [SerializeField] private SfxCue _ambWind;
        [SerializeField] private SfxCue _takedownKnifeStab;
        [SerializeField] private SfxCue _takedownChoke;
        [SerializeField] private SfxCue _takedownBluntHit;
        [SerializeField] private SfxCue _takedownFailStruggle;
        [SerializeField] private SfxCue _voiceAlarmShout;
        [SerializeField] private SfxCue _pickpocketFumble;
        [SerializeField] private SfxCue _ambRainLight;
        [SerializeField] private SfxCue _ambRainHeavy;
        [SerializeField] private SfxCue _ambStormWind;
        [SerializeField] private SfxCue _thunderStrike;
        [SerializeField] private SfxCue _thunderDistant;
        [SerializeField] private SfxCue _meleeParry;
        [SerializeField] private SfxCue _meleeBlockBreak;
        [SerializeField] private SfxCue _vehicleCrash;
        [SerializeField] private SfxCue _gunPistolFire;
        [SerializeField] private SfxCue _gunShotgunFire;
        [SerializeField] private SfxCue _gunSuppressedFire;
        [SerializeField] private SfxCue _gunReload;
        [SerializeField] private SfxCue _gunReloadShotgun;
        [SerializeField] private SfxCue _gunReloadDone;
        [SerializeField] private SfxCue _gunPump;
        [SerializeField] private SfxCue _gunDryFire;
        [SerializeField] private SfxCue _bulletImpactWorld;
        [SerializeField] private SfxCue _bulletImpactFlesh;
        [SerializeField] private SfxCue _gunExplosion;
        [SerializeField] private SfxCue _casingPistol;
        [SerializeField] private SfxCue _casingRifle;
        [SerializeField] private SfxCue _casingShotgun;
        [SerializeField] private SfxCue _casingHeavy;
        [SerializeField] private SfxCue _fireSmall;
        [SerializeField] private SfxCue _fireMedium;
        [SerializeField] private SfxCue _fireBig;

        public SfxCue FootstepConcrete => _footstepConcrete;
        public SfxCue FootstepDirt => _footstepDirt;
        public SfxCue FootstepWood => _footstepWood;
        public SfxCue FootstepZombie => _footstepZombie;
        public SfxCue MeleeSwing => _meleeSwing;
        public SfxCue MeleeHitFlesh => _meleeHitFlesh;
        public SfxCue MeleeBlock => _meleeBlock;
        public SfxCue MeleeDodge => _meleeDodge;
        public SfxCue ZombieGroan => _zombieGroan;
        public SfxCue ZombieAttack => _zombieAttack;
        public SfxCue ZombieDeath => _zombieDeath;
        public SfxCue ZombieRise => _zombieRise;
        public SfxCue BodyFall => _bodyFall;
        public SfxCue DoorOpen => _doorOpen;
        public SfxCue DoorClose => _doorClose;
        public SfxCue CarEngineLoop => _carEngineLoop;
        public SfxCue CarHorn => _carHorn;
        public SfxCue BikeEngineLoop => _bikeEngineLoop;
        public SfxCue UiClick => _uiClick;
        public SfxCue UiConfirm => _uiConfirm;
        public SfxCue LootPickup => _lootPickup;
        public SfxCue BuildPlace => _buildPlace;
        public SfxCue Gunshot => _gunshot;
        public SfxCue AmbDay => _ambDay;
        public SfxCue AmbNight => _ambNight;
        public SfxCue AmbCity => _ambCity;
        public SfxCue AmbWind => _ambWind;
        public SfxCue TakedownKnifeStab => _takedownKnifeStab;
        public SfxCue TakedownChoke => _takedownChoke;
        public SfxCue TakedownBluntHit => _takedownBluntHit;
        public SfxCue TakedownFailStruggle => _takedownFailStruggle;
        public SfxCue VoiceAlarmShout => _voiceAlarmShout;
        public SfxCue PickpocketFumble => _pickpocketFumble;
        public SfxCue AmbRainLight => _ambRainLight;
        public SfxCue AmbRainHeavy => _ambRainHeavy;
        public SfxCue AmbStormWind => _ambStormWind;
        public SfxCue ThunderStrike => _thunderStrike;
        public SfxCue ThunderDistant => _thunderDistant;
        public SfxCue MeleeParry => _meleeParry;
        public SfxCue MeleeBlockBreak => _meleeBlockBreak;
        public SfxCue VehicleCrash => _vehicleCrash;
        public SfxCue GunPistolFire => _gunPistolFire;
        public SfxCue GunShotgunFire => _gunShotgunFire;
        public SfxCue GunSuppressedFire => _gunSuppressedFire;
        public SfxCue GunReload => _gunReload;
        public SfxCue GunReloadShotgun => _gunReloadShotgun;
        public SfxCue GunReloadDone => _gunReloadDone;
        public SfxCue GunPump => _gunPump;
        public SfxCue GunDryFire => _gunDryFire;
        public SfxCue BulletImpactWorld => _bulletImpactWorld;
        public SfxCue BulletImpactFlesh => _bulletImpactFlesh;
        public SfxCue GunExplosion => _gunExplosion;
        public SfxCue CasingPistol => _casingPistol;
        public SfxCue CasingRifle => _casingRifle;
        public SfxCue CasingShotgun => _casingShotgun;
        public SfxCue CasingHeavy => _casingHeavy;
        public SfxCue FireSmall => _fireSmall;
        public SfxCue FireMedium => _fireMedium;
        public SfxCue FireBig => _fireBig;

        /// <summary>Switch lookup: no dictionary and no allocation.</summary>
        public SfxCue Get(SfxCueKind kind)
        {
            switch (kind)
            {
                case SfxCueKind.FootstepConcrete: return _footstepConcrete;
                case SfxCueKind.FootstepDirt: return _footstepDirt;
                case SfxCueKind.FootstepWood: return _footstepWood;
                case SfxCueKind.FootstepZombie: return _footstepZombie;
                case SfxCueKind.MeleeSwing: return _meleeSwing;
                case SfxCueKind.MeleeHitFlesh: return _meleeHitFlesh;
                case SfxCueKind.MeleeBlock: return _meleeBlock;
                case SfxCueKind.MeleeDodge: return _meleeDodge;
                case SfxCueKind.ZombieGroan: return _zombieGroan;
                case SfxCueKind.ZombieAttack: return _zombieAttack;
                case SfxCueKind.ZombieDeath: return _zombieDeath;
                case SfxCueKind.ZombieRise: return _zombieRise;
                case SfxCueKind.BodyFall: return _bodyFall;
                case SfxCueKind.DoorOpen: return _doorOpen;
                case SfxCueKind.DoorClose: return _doorClose;
                case SfxCueKind.CarEngineLoop: return _carEngineLoop;
                case SfxCueKind.CarHorn: return _carHorn;
                case SfxCueKind.BikeEngineLoop: return _bikeEngineLoop;
                case SfxCueKind.UiClick: return _uiClick;
                case SfxCueKind.UiConfirm: return _uiConfirm;
                case SfxCueKind.LootPickup: return _lootPickup;
                case SfxCueKind.BuildPlace: return _buildPlace;
                case SfxCueKind.Gunshot: return _gunshot;
                case SfxCueKind.AmbDay: return _ambDay;
                case SfxCueKind.AmbNight: return _ambNight;
                case SfxCueKind.AmbCity: return _ambCity;
                case SfxCueKind.AmbWind: return _ambWind;
                case SfxCueKind.TakedownKnifeStab: return _takedownKnifeStab;
                case SfxCueKind.TakedownChoke: return _takedownChoke;
                case SfxCueKind.TakedownBluntHit: return _takedownBluntHit;
                case SfxCueKind.TakedownFailStruggle: return _takedownFailStruggle;
                case SfxCueKind.VoiceAlarmShout: return _voiceAlarmShout;
                case SfxCueKind.PickpocketFumble: return _pickpocketFumble;
                case SfxCueKind.AmbRainLight: return _ambRainLight;
                case SfxCueKind.AmbRainHeavy: return _ambRainHeavy;
                case SfxCueKind.AmbStormWind: return _ambStormWind;
                case SfxCueKind.ThunderStrike: return _thunderStrike;
                case SfxCueKind.ThunderDistant: return _thunderDistant;
                case SfxCueKind.MeleeParry: return _meleeParry;
                case SfxCueKind.MeleeBlockBreak: return _meleeBlockBreak;
                case SfxCueKind.VehicleCrash: return _vehicleCrash;
                case SfxCueKind.GunPistolFire: return _gunPistolFire;
                case SfxCueKind.GunShotgunFire: return _gunShotgunFire;
                case SfxCueKind.GunSuppressedFire: return _gunSuppressedFire;
                case SfxCueKind.GunReload: return _gunReload;
                case SfxCueKind.GunReloadShotgun: return _gunReloadShotgun;
                case SfxCueKind.GunReloadDone: return _gunReloadDone;
                case SfxCueKind.GunPump: return _gunPump;
                case SfxCueKind.GunDryFire: return _gunDryFire;
                case SfxCueKind.BulletImpactWorld: return _bulletImpactWorld;
                case SfxCueKind.BulletImpactFlesh: return _bulletImpactFlesh;
                case SfxCueKind.GunExplosion: return _gunExplosion;
                case SfxCueKind.CasingPistol: return _casingPistol;
                case SfxCueKind.CasingRifle: return _casingRifle;
                case SfxCueKind.CasingShotgun: return _casingShotgun;
                case SfxCueKind.CasingHeavy: return _casingHeavy;
                default: return null;
            }
        }
    }
}

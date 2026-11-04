using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Serialization;
using Zombera.Needs;

namespace Zombera.Core
{
    [Serializable]
    public sealed class EquipmentSaveData
    {
        public int slot; // EquipmentSlot enum cast to int
        public string itemInstanceId;
        public string itemId;
    }

    [Serializable]
    public sealed class WeaponRuntimeSaveData
    {
        public string equippedWeaponId;
        public int currentAmmo;
        public string activeMode = string.Empty;
        public float reloadProgress = 0f;
        public List<WeaponReserveSaveEntry> reserves = new();
    }

    [Serializable]
    public sealed class WeaponReserveSaveEntry
    {
        public string weaponId;
        public int rounds;
    }

    [Serializable]
    public sealed class PlayerSaveData
    {
        [FormerlySerializedAs("Position")] public Vector3 position;
        [FormerlySerializedAs("Rotation")] public Quaternion rotation;
        [FormerlySerializedAs("Health")] public float health;
        [FormerlySerializedAs("Stats")] public UnitStatsSaveData stats = new();
        public string appearanceProfileJson = string.Empty;
        public List<EquipmentSaveData> equipment = new();
        public WeaponRuntimeSaveData weaponRuntime = new();
        public FormationSaveData formation = new();

        // Body needs (weight, fed buffer, hydration). Additive: an old save has no key, so `body` is
        // null and BodySaveData.FromSave reads that as the healthy default.
        public BodySaveData body;
    }

    [Serializable]
    public sealed class SquadMemberSaveData
    {
        [FormerlySerializedAs("UnitId")] public string unitId;
        [FormerlySerializedAs("Position")] public Vector3 position;
        [FormerlySerializedAs("Rotation")] public Quaternion rotation;
        public int squadRole = -1;
        [FormerlySerializedAs("Health")] public float health;
        [FormerlySerializedAs("Stats")] public UnitStatsSaveData stats = new();
        public string appearanceProfileJson = string.Empty;
        public List<EquipmentSaveData> equipment = new();
        public WeaponRuntimeSaveData weaponRuntime = new();

        // Social identity of a recruited NPC (P2). Additive: old saves load both as null.
        public string npcKey;
        public string npcProfileJson;

        // Body/recruit state (F1). Additive like npcKey: an old save has no bodyKind key, reads the UMA
        // default 0 and the absent morale -1, and keeps the survivor body on the normal path.
        public int bodyKind;
        public int survivorMorale = -1;
        public List<string> survivorTraits = new();
        public string survivorLookJson = string.Empty;

        // Body needs, additive. Absent means the old-save default in BodySaveData.FromSave.
        public BodySaveData body;
    }

    [Serializable]
    public sealed class UnitStatsSaveData
    {
        [FormerlySerializedAs("HasSkillProgressionData")]
        public bool hasSkillProgressionData;

        [FormerlySerializedAs("Stamina")] public float stamina;

        // The chosen pool, separate from current stamina. An old save has no staminaPool key and
        // reads 0; the load path then keeps the unit's own pool and restores current stamina only.
        public float staminaPool;

        [FormerlySerializedAs("Strength")] public int strength;
        [FormerlySerializedAs("StrengthXp")] public float strengthXp;
        [FormerlySerializedAs("Shooting")] public int shooting;
        [FormerlySerializedAs("ShootingXp")] public float shootingXp;
        [FormerlySerializedAs("Melee")] public int melee;
        [FormerlySerializedAs("MeleeXp")] public float meleeXp;
        [FormerlySerializedAs("Medical")] public int medical;
        [FormerlySerializedAs("MedicalXp")] public float medicalXp;
        [FormerlySerializedAs("Engineering")] public int engineering;

        [FormerlySerializedAs("EngineeringXp")]
        public float engineeringXp;

        // NOTE: toughness / toughnessXp were removed with the attribute split. Toughness is derived
        // from Constitution now and holds no level. JsonUtility ignores the unknown keys still present
        // in older save files, so old saves load with the value simply dropped.

        [FormerlySerializedAs("Constitution")] public int constitution;

        [FormerlySerializedAs("ConstitutionXp")]
        public float constitutionXp;

        [FormerlySerializedAs("Agility")] public int agility;
        [FormerlySerializedAs("AgilityXp")] public float agilityXp;
        [FormerlySerializedAs("Endurance")] public int endurance;
        [FormerlySerializedAs("EnduranceXp")] public float enduranceXp;
        [FormerlySerializedAs("Scavenging")] public int scavenging;
        [FormerlySerializedAs("ScavengingXp")] public float scavengingXp;
        [FormerlySerializedAs("Stealth")] public int stealth;
        [FormerlySerializedAs("StealthXp")] public float stealthXp;

        // ── Stats appended with the attribute/skill split ────────────────────────────────────
        // These are new in the schema, so they carry no [FormerlySerializedAs].
        //
        // FRAGILITY, DELIBERATELY GUARDED BY A TEST: these named fields cover keys up to 25 only.
        // UnitStatCatalogTests reflects over them (EveryNamedStat_HasLevelAndXpFieldsInTheSaveDto) so a
        // named stat added without a pair here cannot be silently dropped. Keys from 26 up are covered
        // by extendedStats below instead; do not add a named field for a table row.

        public int perception;
        public float perceptionXp;
        public int crafting;
        public float craftingXp;
        public int cooking;
        public float cookingXp;
        public int vigilance;
        public float vigilanceXp;
        public int negotiation;
        public float negotiationXp;
        public int mechanics;
        public float mechanicsXp;
        public int leadership;
        public float leadershipXp;

        // ── Appended with the perception / stealth feature ──────────────────────────────────
        // A save written before these fields existed deserialises them as 0. SetStatProgress
        // clamps a level of 0 up to MinSkillLevel, so such a save loads both skills at level 1
        // with 0 XP. UnitStatsSaveTests pins that behaviour.
        public int thieving;
        public float thievingXp;
        public int takedown;
        public float takedownXp;

        // ── Appended with the driving / electrician / smithing feature ─────────────────────
        // Old saves have no driving/electrician/smithing keys; JsonUtility leaves the ints at 0,
        // and SetStatProgress clamps each up to MinSkillLevel, so they load at level 1 with 0 XP.
        public int driving;
        public float drivingXp;
        public int electrician;
        public float electricianXp;
        public int smithing;
        public float smithingXp;

        // ── Table-backed stats (keys from 26 up) ────────────────────────────────────────────
        // Old saves have no extendedStats key; JsonUtility leaves this empty, and every row then
        // loads at level 1 with 0 XP unless its row has a seed source.
        public List<ExtendedStatSaveEntry> extendedStats = new();
    }

    [Serializable]
    public sealed class ExtendedStatSaveEntry
    {
        public int key;
        public int level;
        public float xp;
    }
}

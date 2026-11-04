using Zombera.Characters;
using Zombera.Core;
using Zombera.Inventory;

namespace Zombera.Systems
{
    public sealed partial class PlayerSaveProvider
    {
        // ──────────────────────────────────────────────
        //  Stats + inventory serialization
        // ──────────────────────────────────────────────
        //
        // Named keys up to 25 use the name-keyed fields (JsonUtility + [FormerlySerializedAs]); keys
        // from 26 up use the extendedStats list and the catalog table. A named stat missing from either
        // path is silently never persisted, so UnitStatCatalogTests.EveryNamedStat_HasLevelAndXpFieldsInTheSaveDto
        // fails when the named pair drifts.

        private static UnitStatsSaveData BuildUnitStatsSaveData(UnitStats stats)
        {
            var data = new UnitStatsSaveData();
            if (stats == null) return data;

            data.hasSkillProgressionData = true;
            data.stamina = stats.Stamina;
            data.staminaPool = stats.BaseMaxStamina;

            // ── Attributes (tier 1 — trained by living) ──────────────────────────────────────
            data.strength = stats.Strength;
            data.strengthXp = stats.GetStatExperience(UnitStatKey.Strength);
            data.agility = stats.Agility;
            data.agilityXp = stats.GetStatExperience(UnitStatKey.Agility);
            data.constitution = stats.Constitution;
            data.constitutionXp = stats.GetStatExperience(UnitStatKey.Constitution);
            data.endurance = stats.Endurance;
            data.enduranceXp = stats.GetStatExperience(UnitStatKey.Endurance);
            data.perception = stats.Perception;
            data.perceptionXp = stats.GetStatExperience(UnitStatKey.Perception);

            // ── Skills (tier 2 — trained by doing the job) ───────────────────────────────────
            data.shooting = stats.Shooting;
            data.shootingXp = stats.GetStatExperience(UnitStatKey.Shooting);
            data.melee = stats.Melee;
            data.meleeXp = stats.GetStatExperience(UnitStatKey.Melee);
            data.medical = stats.Medical;
            data.medicalXp = stats.GetStatExperience(UnitStatKey.Medical);
            data.engineering = stats.Engineering;
            data.engineeringXp = stats.GetStatExperience(UnitStatKey.Engineering);
            data.scavenging = stats.Scavenging;
            data.scavengingXp = stats.GetStatExperience(UnitStatKey.Scavenging);
            data.stealth = stats.Stealth;
            data.stealthXp = stats.GetStatExperience(UnitStatKey.Stealth);
            data.crafting = stats.Crafting;
            data.craftingXp = stats.GetStatExperience(UnitStatKey.Crafting);
            data.cooking = stats.Cooking;
            data.cookingXp = stats.GetStatExperience(UnitStatKey.Cooking);
            data.vigilance = stats.Vigilance;
            data.vigilanceXp = stats.GetStatExperience(UnitStatKey.Vigilance);
            data.negotiation = stats.Negotiation;
            data.negotiationXp = stats.GetStatExperience(UnitStatKey.Negotiation);
            data.mechanics = stats.Mechanics;
            data.mechanicsXp = stats.GetStatExperience(UnitStatKey.Mechanics);
            data.leadership = stats.Leadership;
            data.leadershipXp = stats.GetStatExperience(UnitStatKey.Leadership);
            data.thieving = stats.Thieving;
            data.thievingXp = stats.GetStatExperience(UnitStatKey.Thieving);
            data.takedown = stats.Takedown;
            data.takedownXp = stats.GetStatExperience(UnitStatKey.Takedown);
            data.driving = stats.Driving;
            data.drivingXp = stats.GetStatExperience(UnitStatKey.Driving);
            data.electrician = stats.Electrician;
            data.electricianXp = stats.GetStatExperience(UnitStatKey.Electrician);
            data.smithing = stats.Smithing;
            data.smithingXp = stats.GetStatExperience(UnitStatKey.Smithing);
            stats.WriteExtendedStats(data.extendedStats);

            return data;
        }

        private static void ApplyUnitStatsSaveData(UnitStats stats, UnitStatsSaveData data)
        {
            if (stats == null || data is not { hasSkillProgressionData: true }) return;

            // Attributes
            stats.SetStatProgress(UnitStatKey.Strength, data.strength, data.strengthXp);
            stats.SetStatProgress(UnitStatKey.Agility, data.agility, data.agilityXp);
            stats.SetStatProgress(UnitStatKey.Constitution, data.constitution, data.constitutionXp);
            stats.SetStatProgress(UnitStatKey.Endurance, data.endurance, data.enduranceXp);
            stats.SetStatProgress(UnitStatKey.Perception, data.perception, data.perceptionXp);

            // Skills
            stats.SetStatProgress(UnitStatKey.Shooting, data.shooting, data.shootingXp);
            stats.SetStatProgress(UnitStatKey.Melee, data.melee, data.meleeXp);
            stats.SetStatProgress(UnitStatKey.Medical, data.medical, data.medicalXp);
            stats.SetStatProgress(UnitStatKey.Engineering, data.engineering, data.engineeringXp);
            stats.SetStatProgress(UnitStatKey.Scavenging, data.scavenging, data.scavengingXp);
            stats.SetStatProgress(UnitStatKey.Stealth, data.stealth, data.stealthXp);
            stats.SetStatProgress(UnitStatKey.Crafting, data.crafting, data.craftingXp);
            stats.SetStatProgress(UnitStatKey.Cooking, data.cooking, data.cookingXp);
            stats.SetStatProgress(UnitStatKey.Vigilance, data.vigilance, data.vigilanceXp);
            stats.SetStatProgress(UnitStatKey.Negotiation, data.negotiation, data.negotiationXp);
            stats.SetStatProgress(UnitStatKey.Mechanics, data.mechanics, data.mechanicsXp);
            stats.SetStatProgress(UnitStatKey.Leadership, data.leadership, data.leadershipXp);

            // Perception / stealth and driving / electrician / smithing features. A save written before
            // these fields existed carries 0/0 here; SetStatProgress clamps a 0 level up to MinSkillLevel,
            // so the skills load at level 1 with 0 XP. Do not "fix" that by skipping the call — then an
            // old save would keep whatever level the freshly spawned unit happened to have.
            stats.SetStatProgress(UnitStatKey.Thieving, data.thieving, data.thievingXp);
            stats.SetStatProgress(UnitStatKey.Takedown, data.takedown, data.takedownXp);
            stats.SetStatProgress(UnitStatKey.Driving, data.driving, data.drivingXp);
            stats.SetStatProgress(UnitStatKey.Electrician, data.electrician, data.electricianXp);
            stats.SetStatProgress(UnitStatKey.Smithing, data.smithing, data.smithingXp);

            // Table-backed stats load after the named stats because a seed source may be a named key.
            stats.ApplyExtendedStats(data.extendedStats);

            // Toughness is deliberately absent: it is derived from Constitution and holds no level.
            // Old saves carry toughness/toughnessXp keys, which JsonUtility ignores.

            // Stamina loads after Endurance because RestoreStamina clamps to MaxStamina, which is
            // baseMaxStamina * the Endurance multiplier. A save written before staminaPool existed
            // has no such key and reads 0, and its stamina of 0 can't be told from a missing key, so
            // the > 0 guard stays. A new save carries the pool, so a stamina of exactly 0 is restored.
            if (data.staminaPool > 0f)
                stats.RestoreStamina(data.staminaPool, data.stamina);
            else if (data.stamina > 0f)
                stats.RestoreStamina(0f, data.stamina);
        }

        private static InventorySaveData BuildInventorySaveData(UnitInventory inventory)
        {
            var inventoryData = new InventorySaveData();
            var stacks = inventory.Items;

            foreach (var stack in stacks)
            {
                if (stack.item == null) continue;

                inventoryData.itemIds.Add(stack.item.itemId);
                inventoryData.quantities.Add(stack.quantity);

                inventoryData.itemInstances.Add(new ItemInstanceSaveData
                {
                    instanceId = string.Empty,
                    itemId = stack.item.itemId,
                    quantity = stack.quantity,
                    durability = 1f
                });
            }

            inventoryData.currentWeight = inventory.CurrentWeight;
            return inventoryData;
        }
    }
}

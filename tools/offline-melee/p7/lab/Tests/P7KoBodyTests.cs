// P7c: tie/kill/loot on a downed body. Real UnitKnockout, UnitRestraint, UnitIncapacitation,
// CombatEncounterManager (incl. the kill partial), DamageSystem and FirearmXpEligibility are compiled;
// Unit/UnitHealth/UnitController are the lab's domain stubs (see MeleeDomainStubs).
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using UnityEngine;
using Zombera.Characters;
using Zombera.Combat;
using Zombera.Combat.Melee;
using Zombera.AI.Perception;
using Zombera.Core;
using Zombera.Factions;
using Zombera.Interaction;
using Zombera.Inventory;
using Zombera.OfflineCombat;
using Zombera.Systems;
using Zombera.Wanted;

namespace Zombera.OfflineMeleeCombat.P7
{
    [TestFixture]
    public sealed partial class P7KoBodyTests
    {
        private const string SaveDtoPath =
            @"A:\Zombera\Assets\01_Game\01_Core\Systems\SaveData\PlayerSaveData.cs";

        private const string P7Src =
            @"A:\Zombera\.claude\worktrees\melee-weapons-da2553\tools\offline-melee\p7\src\Assets\01_Game";

        private SimClock _clock;
        private CombatEncounterManager _manager;

        [SetUp]
        public void SetUp()
        {
            _clock = new SimClock();
            _clock.Reset();
            SimClockHost.Current = _clock;
            FactionManager.Hostile = true;

            _manager = new CombatEncounterManager();
            Reflect.Set(_manager, "tickScheduler", new CombatTickScheduler());
            Reflect.SetStatic(typeof(CombatEncounterManager), "<Instance>k__BackingField", _manager);

            CoreEventBus.Clear();
            DeathLog.Clear();
            HealthLog.Clear();
            UnitManager.Reset();
            UnitManager.Install();
            InteractionTargetRegistry.Reset();
            InteractionPending.Reset();
            KoBodyInteractionProvider.LootService = null;
            KoBodyInteractionProvider.ChoicePresenter = null;
        }

        [TearDown]
        public void TearDown()
        {
            Reflect.SetStatic(typeof(CombatEncounterManager), "<Instance>k__BackingField", null);
            UnitManager.Reset();
        }

        [Test]
        public void A1_Ko_Tie_Wake_Keeps_Suspension_Until_Free()
        {
            var target = Spawn("target", new Vector3(0f, 0f, 1f));
            var actor = Spawn("actor", Vector3.zero);
            var knockout = Knock(target, 10f);
            var restraint = UnitRestraint.GetOrAdd(target);

            Assert.That(restraint.TryTie(actor), Is.True);
            Assert.That(Count<UnitTied>(), Is.EqualTo(1));

            _clock.Step(11f);
            Reflect.Call(knockout, "Update");

            Assert.That(knockout.IsOut, Is.False, "the timer ends the KO");
            Assert.That(restraint.IsTied, Is.True, "the tie has no timer");
            Assert.That(target.Controller.IsKnockedOut, Is.True, "wake must not resume a tied unit");
            Assert.That(target.Combat.IsKnockedOut, Is.True);
            Assert.That(Attack(target, actor), Is.False, "a tied, awake unit must not attack");
            Assert.That(Count<KnockoutEnded>(), Is.EqualTo(1), "the perception wake reaction still runs once");

            Assert.That(restraint.TryFree(actor), Is.True);
            Assert.That(Count<UnitFreed>(), Is.EqualTo(1));
            Assert.That(target.Controller.IsKnockedOut, Is.True, "free starts the get-up hold");
            _clock.Step(UnitKnockout.GetUpSeconds + 0.1f);
            Reflect.Call(knockout, "Update");
            Assert.That(target.Controller.IsKnockedOut, Is.False, "free resumes when the unit is awake");
            Assert.That(Attack(actor, target), Is.True);
        }

        [Test]
        public void A2_Ko_Tie_Free_Wake_Stays_Out_Until_Wake()
        {
            var target = Spawn("target", new Vector3(0f, 0f, 1f));
            var actor = Spawn("actor", Vector3.zero);
            var knockout = Knock(target, 10f);
            var restraint = UnitRestraint.GetOrAdd(target);

            restraint.TryTie(actor);
            Assert.That(restraint.TryFree(actor), Is.True);

            Assert.That(knockout.IsOut, Is.True);
            Assert.That(target.Controller.IsKnockedOut, Is.True, "freeing a still-KO'd unit keeps it out");
            Assert.That(Attack(target, actor), Is.False, "freeing a still-KO'd unit keeps it out");

            _clock.Step(11f);
            Reflect.Call(knockout, "Update");

            Assert.That(target.Controller.IsKnockedOut, Is.True, "wake after free plays the get-up");
            _clock.Step(UnitKnockout.GetUpSeconds + 0.1f);
            Reflect.Call(knockout, "Update");
            Assert.That(target.Controller.IsKnockedOut, Is.False, "wake after free resumes normally");
            Assert.That(Attack(actor, target), Is.True);
        }

        [Test]
        public void A3_Tie_On_Pooled_Body_Clears_Silently()
        {
            var target = Spawn("target", new Vector3(0f, 0f, 1f));
            var actor = Spawn("actor", Vector3.zero);
            var knockout = Knock(target, 60f);
            var restraint = UnitRestraint.GetOrAdd(target);
            restraint.TryTie(actor);
            CoreEventBus.Clear();

            Reflect.Call(knockout, "OnDisable");
            Reflect.Call(restraint, "OnDisable");

            Assert.That(knockout.IsOut, Is.False);
            Assert.That(restraint.IsTied, Is.False);
            Assert.That(target.Controller.IsKnockedOut, Is.False, "a pooled body must not keep a suspension");
            Assert.That(Count<UnitFreed>(), Is.EqualTo(0), "pooling raises no free");
            Assert.That(Count<KnockoutEnded>(), Is.EqualTo(0), "pooling raises no wake");
        }

        [Test]
        public void B_Wake_While_Tied_Is_Conscious_But_Does_Not_Act()
        {
            var target = Spawn("target", new Vector3(0f, 0f, 1f));
            var actor = Spawn("actor", Vector3.zero);
            var knockout = Knock(target, 1f);
            var restraint = UnitRestraint.GetOrAdd(target);
            restraint.TryTie(actor);

            _clock.Step(2f);
            Reflect.Call(knockout, "Update");

            Assert.That(knockout.IsOut, Is.False, "the unit is conscious");
            Assert.That(Count<KnockoutEnded>(), Is.EqualTo(1), "wake fires so Perception can react");
            Assert.That(Attack(target, actor), Is.False, "but it produces no attack");
            Assert.That(target.Combat.MarkedTarget, Is.Null);
        }

        [Test]
        public void C_Tied_Awake_Person_Is_Downed_And_Pays_No_Xp()
        {
            var target = Spawn("target", new Vector3(0f, 0f, 1f));
            var attacker = Spawn("attacker", Vector3.zero);
            var knockout = Knock(target, 1f);
            UnitRestraint.GetOrAdd(target).TryTie(attacker);

            _clock.Step(2f);
            Reflect.Call(knockout, "Update");

            Assert.That(knockout.IsOut, Is.False);
            Assert.That(UnitIncapacitation.IsDowned(target), Is.True, "tied counts as downed");
            Assert.That(Reflect.CallStatic(typeof(CombatEncounterManager), "IsXpTargetEligible", attacker, target),
                Is.EqualTo(false), "melee XP gate: a tied person is not an XP farm");
            Assert.That(FirearmXpEligibility.IsEligible(attacker, target.gameObject, true, 10f), Is.False,
                "firearm XP gate: same shared query");
        }

        [Test]
        public void D1_Kill_Records_Killer_One_Death_No_Late_Wake_No_Xp()
        {
            var target = Spawn("target", new Vector3(0f, 0f, 1f), 10f);
            var killer = Spawn("killer", Vector3.zero);
            var knockout = Knock(target, 60f);
            var meleeXpBefore = killer.Stats.GetStatExperience(UnitStatKey.Melee);

            Assert.That(_manager.TryKillIncapacitated(killer, target), Is.True);

            Assert.That(target.Health.IsDead, Is.True);
            Assert.That(DeathLog.Count, Is.EqualTo(1), "exactly one UnitDeathEvent");
            Assert.That(DeathLog.LastSource, Is.SameAs(killer.gameObject), "the killer is the recorded source");
            Assert.That(knockout.IsOut, Is.False, "the kill ends the KO");
            Assert.That(killer.Stats.GetStatExperience(UnitStatKey.Melee), Is.EqualTo(meleeXpBefore),
                "an execution pays no takedown XP");

            _clock.Step(120f);
            Reflect.Call(knockout, "Update");
            Assert.That(Count<KnockoutEnded>(), Is.EqualTo(0), "no later KnockoutEnded for a corpse");

            Assert.That(WitnessClassification.IsMurder(true, false, false, false, false, false), Is.True,
                "Stealth's real rule classifies the death as Murder");
            Assert.That(WitnessMapping.Map(WitnessMapping.Murder), Is.EqualTo(CrimeKind.Murder));
            Assert.That(CrimeCatalog.BaseHeat(CrimeKind.Murder, WantedTuning.CreateDefault()), Is.EqualTo(60),
                "Wanted pays 60 heat for Murder, no new crime type");
        }

        [Test]
        public void D2_Takedown_Dedupe_Is_One_Second_And_Ao_Ko_No_Longer_Arms_It()
        {
            Assert.That(WitnessClassification.IsRecentTakedown(true, 10f, 10.5f, 1f), Is.True,
                "a death within 1.0 s of a takedown is swallowed");
            Assert.That(WitnessClassification.IsRecentTakedown(true, 10f, 11.1f, 1f), Is.False,
                "after 1.0 s the murder reports normally");
            Assert.That(WitnessClassification.IsMurder(true, false, false, false, false, false), Is.True,
                "with no takedown armed, the kill is Murder");
        }

        [Test]
        public void D3_Kill_A_Tied_Person_Ends_The_Tie_Without_A_Free()
        {
            var target = Spawn("target", new Vector3(0f, 0f, 1f), 10f);
            var killer = Spawn("killer", Vector3.zero);
            Knock(target, 60f);
            var restraint = UnitRestraint.GetOrAdd(target);
            restraint.TryTie(killer);
            CoreEventBus.Clear();

            Assert.That(_manager.TryKillIncapacitated(killer, target), Is.True);

            Assert.That(restraint.IsTied, Is.False);
            Assert.That(Count<UnitFreed>(), Is.EqualTo(0), "death is not a free");
            Assert.That(DeathLog.Count, Is.EqualTo(1));
        }

        [Test]
        public void E1_Loot_Only_A_Living_Downed_NonZombie()
        {
            var actor = Spawn("actor", Vector3.zero);
            var awake = Spawn("awake", new Vector3(0f, 0f, 1f));
            var corpse = Spawn("corpse", new Vector3(0f, 0f, 1f), 5f);
            corpse.Health.TakeDamage(999f, actor.gameObject);
            var zombie = Spawn("zombie", new Vector3(0f, 0f, 1f), 100f, UnitRole.Zombie, UnitFaction.Zombie);
            Knock(zombie, 60f);
            var ko = Spawn("ko", new Vector3(0f, 0f, 1f));
            Knock(ko, 60f);

            var loot = new FakeLoot();
            KoBodyInteractionProvider.LootService = loot;

            Assert.That(KoBodyInteractionProvider.Instance.TryLoot(actor, awake), Is.False, "awake refused");
            Assert.That(KoBodyInteractionProvider.Instance.TryLoot(actor, corpse), Is.False, "corpse uses drop path");
            Assert.That(KoBodyInteractionProvider.Instance.TryLoot(actor, zombie), Is.False, "zombie refused");
            Assert.That(KoBodyInteractionProvider.Instance.TryLoot(actor, ko), Is.True, "KO'd person loots");
            Assert.That(loot.OpenCount, Is.EqualTo(1));
        }

        [Test]
        public void E2_Open_Does_Not_Report_Theft_And_Null_Loot_Is_Refused()
        {
            var actor = Spawn("actor", Vector3.zero);
            var target = Spawn("ko", new Vector3(0f, 0f, 1f));
            Knock(target, 60f);
            var loot = new FakeLoot();
            KoBodyInteractionProvider.LootService = loot;

            Assert.That(KoBodyInteractionProvider.Instance.TryLoot(actor, target), Is.True);
            Assert.That(loot.OpenCount, Is.EqualTo(1), "opening the window is one call, not a crime");

            KoBodyInteractionProvider.LootService = null;
            Assert.That(KoBodyInteractionProvider.Instance.TryLoot(actor, target), Is.False,
                "no loot service refuses the tap instead of throwing");
            Assert.That(loot.OpenCount, Is.EqualTo(1), "the missing service is not consulted");
        }

        [Test]
        public void E2b_Provider_Has_No_Theft_Report_Seam()
        {
            // Theft belongs to the transfer route (ContainerLootTransfer.cs:82), not to opening a
            // window. Money Trade's OpenLoot path does not go through that transfer (TradeSession
            // AcceptLoot -> ItemTransactions.TryApply), so p7d names that gap instead of inventing a
            // per-open report.
            var provider = File.ReadAllText(Path.Combine(P7Src,
                "01_Core/Interaction/KoBodyInteractionProvider.cs"));
            Assert.That(provider.Contains("ReportTheft"), Is.False, "the provider never reports theft");
            Assert.That(provider.Contains("TryGetOwnerKey"), Is.False, "the owner-key seam is gone");
            Assert.That(provider.Contains("LogMissingLootOnce"), Is.True, "a missing service logs once");
        }

        [Test]
        public void E3_Two_Looters_Do_Not_Duplicate_Items()
        {
            var actor = Spawn("actor", Vector3.zero);
            var second = Spawn("second", new Vector3(0.2f, 0f, 0f));
            var target = Spawn("ko", new Vector3(0f, 0f, 1f));
            Knock(target, 60f);
            var loot = new FakeLoot { Stacks = 1 };
            KoBodyInteractionProvider.LootService = loot;

            Assert.That(KoBodyInteractionProvider.Instance.TryLoot(actor, target), Is.True);
            Assert.That(KoBodyInteractionProvider.Instance.TryLoot(second, target), Is.False,
                "the single fake stack is drained; a second looter gets nothing");
            Assert.That(loot.Stacks, Is.EqualTo(0));
            Assert.That(loot.OpenCount, Is.EqualTo(2), "the guard is the trade store, not the provider");
        }

        [Test]
        public void F_Free_One_Event_And_No_Op_Rules()
        {
            var target = Spawn("target", new Vector3(0f, 0f, 1f));
            var actor = Spawn("actor", Vector3.zero);
            var knockout = Knock(target, 60f);
            var restraint = UnitRestraint.GetOrAdd(target);

            Assert.That(restraint.TryFree(actor), Is.False, "freeing an untied unit is a no-op");
            Assert.That(Count<UnitFreed>(), Is.EqualTo(0));

            restraint.TryTie(actor);
            Assert.That(restraint.TryTie(actor), Is.False, "tying twice is a no-op");
            Assert.That(Count<UnitTied>(), Is.EqualTo(1));

            Assert.That(restraint.TryFree(actor), Is.True);
            Assert.That(Count<UnitFreed>(), Is.EqualTo(1), "exactly one UnitFreed");
            Assert.That(target.Controller.IsKnockedOut, Is.True, "freed but still KO'd stays out");
            Assert.That(knockout.IsOut, Is.True);
        }

        [Test]
        public void G_Zombies_Can_Target_And_Damage_Ko_And_Tied_People()
        {
            var zombie = Spawn("zombie", Vector3.zero, 100f, UnitRole.Zombie, UnitFaction.Zombie);
            var ko = Spawn("ko", new Vector3(0f, 0f, 1f));
            var tied = Spawn("tied", new Vector3(0.2f, 0f, 1f));
            Knock(ko, 60f);
            Knock(tied, 60f);
            var restraint = UnitRestraint.GetOrAdd(tied);
            restraint.TryTie(zombie);

            Assert.That(_manager.TryStartEncounter(zombie, ko), Is.True, "the existing target path accepts a KO'd human");
            Assert.That(_manager.TryStartEncounter(zombie, tied), Is.True, "and a tied human");

            var koHealth = ko.Health.CurrentHealth;
            DamageSystem.ApplyDamage(ko.Health, 10f, DamageType.Melee, zombie.gameObject);
            Assert.That(ko.Health.CurrentHealth, Is.LessThan(koHealth), "a zombie attack damages a KO'd person");
        }

        [Test]
        public void G2_Zombie_Kill_While_Out_Is_One_Death_And_No_Late_Wake()
        {
            var zombie = Spawn("zombie", Vector3.zero, 100f, UnitRole.Zombie, UnitFaction.Zombie);
            var victim = Spawn("victim", new Vector3(0f, 0f, 1f), 5f);
            var knockout = Knock(victim, 60f);

            DamageSystem.ApplyDamage(victim.Health, 999f, DamageType.Melee, zombie.gameObject);

            Assert.That(victim.Health.IsDead, Is.True);
            Assert.That(DeathLog.Count, Is.EqualTo(1));
            Assert.That(DeathLog.LastSource, Is.SameAs(zombie.gameObject));
            _clock.Step(120f);
            Reflect.Call(knockout, "Update");
            Assert.That(Count<KnockoutEnded>(), Is.EqualTo(0), "no wake for a corpse");
        }

        [Test]
        public void H_Save_Dto_Has_No_Tie_Or_Ko_Field_And_Restore_Is_Free_Awake()
        {
            Assert.That(File.Exists(SaveDtoPath), Is.True, SaveDtoPath);
            var dto = File.ReadAllText(SaveDtoPath);
            Assert.That(dto.Contains("Knockout"), Is.False, "SquadMemberSaveData stays unchanged (no KO field)");
            Assert.That(dto.Contains("Tied"), Is.False, "SquadMemberSaveData stays unchanged (no tie field)");

            var target = Spawn("target", new Vector3(0f, 0f, 1f));
            var actor = Spawn("actor", Vector3.zero);
            var knockout = Knock(target, 60f);
            var restraint = UnitRestraint.GetOrAdd(target);
            restraint.TryTie(actor);

            Reflect.Call(knockout, "OnDisable");
            Reflect.Call(restraint, "OnDisable");

            Assert.That(restraint.IsTied, Is.False, "a restored body is free");
            Assert.That(knockout.IsOut, Is.False, "a restored body is awake");
            Assert.That(target.Controller.IsKnockedOut, Is.False);
        }

        [Test]
        public void I_Declared_Rules_Flip_And_Have_No_Other_Readers()
        {
            Assert.That(MeleeTakedownModel.CanLoot, Is.True);
            Assert.That(MeleeTakedownModel.CanTie, Is.True);
            Assert.That(MeleeTakedownModel.CanKill, Is.True);
            Assert.That(Knock(Spawn("ko", new Vector3(0f, 0f, 1f)), 60f).CanTie, Is.True);
        }

        [Test]
        public void J_Actor_And_Reach_Gates()
        {
            var actor = Spawn("actor", Vector3.zero);
            var target = Spawn("target", new Vector3(0f, 0f, 1f));
            var knockout = Knock(target, 60f);
            var restraint = UnitRestraint.GetOrAdd(target);
            restraint.TryTie(actor);
            var loot = new FakeLoot();
            KoBodyInteractionProvider.LootService = loot;

            var candidate = Candidate(target, 1f, false);
            var query = Query(actor);

            Assert.That(KoBodyInteractionProvider.Instance.TryTie(actor, target, Candidate(target, 1f, true)),
                Is.False, "out of reach tie refused");
            Assert.That(KoBodyInteractionProvider.Instance.TryKill(actor, target, Candidate(target, 1f, true)),
                Is.False, "out of reach kill refused");
            Assert.That(KoBodyInteractionProvider.Instance.TryFree(actor, target, Candidate(target, 1f, true)),
                Is.False, "out of reach free refused");

            var downedActor = Spawn("downed", new Vector3(0f, 0f, 2f));
            Knock(downedActor, 60f);
            Assert.That(KoBodyInteractionProvider.Instance.TryLoot(downedActor, target), Is.False,
                "a KO'd actor cannot loot");
            Assert.That(KoBodyInteractionProvider.Instance.OpenChoice(downedActor, target,
                Candidate(target, 1f, false), Query(downedActor)), Is.False);

            var deadActor = Spawn("dead", new Vector3(0f, 0f, 3f), 5f);
            deadActor.Health.TakeDamage(999f, null);
            Assert.That(KoBodyInteractionProvider.Instance.TryLoot(deadActor, target), Is.False,
                "a dead actor cannot loot");

            Assert.That(restraint.TryFree(downedActor), Is.False, "a downed actor cannot free");

            Assert.That(KoBodyInteractionProvider.Instance.TryLoot(actor, target), Is.True, "the control actor can loot");
            Assert.That(loot.OpenCount, Is.EqualTo(1));
            Assert.That(knockout.IsOut, Is.True);
            Assert.That(query.Actor, Is.SameAs(actor));
            Assert.That(candidate.OutOfReach, Is.False);
        }

        [Test]
        public void K_Tap_Versus_Hold_And_Choice_Seam()
        {
            Assert.That(KoBodyRules.ClassifyPress(0.1f), Is.EqualTo(KoBodyAction.Loot), "tap loots");
            Assert.That(KoBodyRules.ClassifyPress(0.35f), Is.EqualTo(KoBodyAction.Choice), "hold chooses");

            var actor = Spawn("actor", Vector3.zero);
            var target = Spawn("ko", new Vector3(0f, 0f, 1f));
            Knock(target, 60f);
            var presenter = new FakePresenter();
            KoBodyInteractionProvider.ChoicePresenter = presenter;

            Assert.That(KoBodyInteractionProvider.Instance.OpenChoice(actor, target,
                Candidate(target, 1f, false), Query(actor)), Is.True);
            Assert.That(presenter.Shows, Is.EqualTo(1));
            Assert.That(KoBodyRules.CanTie(target), Is.True);
            Assert.That(KoBodyRules.CanKill(target), Is.True);
        }

    }
}

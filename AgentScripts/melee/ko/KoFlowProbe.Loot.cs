// KoFlowProbe.Loot.cs - p7: the real tap on a living KO'd body through the landed E5a seam.
// Money's E5a is live at HEAD 41f271b52: EconomyService.RegisterDownedQuery(Func<Unit,bool>) plus
// OpenLoot(looter, target), which takes a living downed unit's own bag. The melee adapter
// (KoBodyLootAdapter) registers UnitIncapacitation.IsDowned at its own install point, so
// KoBodyInteractionProvider.TryLoot is the real tap and its service is never null in the world.
// This partial records what actually happens: the query answer before and after Wake, the tap result,
// whether OpenLoot opened (and why not), the window the probe closes itself, and any take. It never
// clicks Accept and never installs a theft reporter; the subject comes from SurvivorSpawner.SpawnSingle,
// which assigns no population person id, so the theft path is notExercised with that reason.
using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using Zombera.Characters;
using Zombera.Combat;
using Zombera.Core;
using Zombera.Economy;
using Zombera.Economy.Host;
using Zombera.Interaction;
using Zombera.Inventory;
using Zombera.Inventory.Runtime;
using Zombera.World.Economy.UI;

public static partial class KoFlowProbe
{
    private sealed class LootResult
    {
        public string Status = "notExercised";
        public string Why = string.Empty;
        public bool ServiceInstalled;
        public string ServiceType = "<none>";
        public bool EconomyPresent;
        public bool QueryBefore;
        public bool QueryAfterWake;
        public bool IsOutBefore;
        public bool IsOutAfterWake;
        public bool IsTied;
        public bool Lootable;
        public int PersonId = -1;
        public bool Tap;
        public string Refusal = "<none>";
        public bool Opened;
        public bool OwnBag;
        public bool WindowOpen;
        public bool ClosedByProbe;
        public int Lines;
        public bool StockAdded;
        public int StockBefore;
        public int StockAfter;
        public int Take;
        public bool AcceptClicked;
        public int NewLogLines;
        public string Target = "<none>";
        public string DeadTarget = "<none>";
        public string Order = "<none>";
        public string KoClaims = "<none>";
        public string DeadClaims = "<none>";
        public string KoWinner = "<none>";
        public string DeadWinner = "<none>";
        public bool DeadTap;
        public string TheftStatus = "notExercised";
        public string TheftWhy = string.Empty;
    }

    private static LootResult _loot;
    private static bool _lootListening;
    private static int _lootLogLines;

    /// <summary>Counts a real loot-seam warning while the scenario is listening (expected 0).</summary>
    private static void NoteLootLog(string condition, LogType type)
    {
        if (!_lootListening || type != LogType.Warning) return;
        if (condition.IndexOf("[KoBody]", StringComparison.OrdinalIgnoreCase) >= 0) _lootLogLines++;
    }

    private static void RunLootScenario()
    {
        _loot = new LootResult();
        var economy = EconomyService.Instance;
        try
        {
            _loot.EconomyPresent = economy != null;
            var service = GetStatic("Zombera.Interaction.KoBodyInteractionProvider", "LootService");
            _loot.ServiceInstalled = service != null;
            _loot.ServiceType = service != null ? service.GetType().Name : "<none>";

            var providers = ProviderOrder();
            _loot.Order = DescribeProviders(providers);

            var target = PickProbeSubjectForLoot();
            if (target == null)
            {
                _loot.Why = "no living, untied probe subject from SurvivorSpawner.SpawnSingle was left";
                Gaps.Add("loot: " + _loot.Why);
                return;
            }

            // UnitKnockout is added by the first KO, so a fresh probe subject has none yet. Ask the
            // real takedown instead of refusing on the missing component, then read it back.
            var ko = target.GetComponent<UnitKnockout>();
            _loot.Target = NameOf(target);
            _loot.PersonId = PopulationPersonId.Of(target);
            if (ko == null || !GetBool(ko, "CanLoot"))
            {
                if (!KnockOutSubject(target))
                {
                    _loot.Why = "could not put the probe subject out through the real takedown";
                    Gaps.Add("loot: " + _loot.Why);
                    return;
                }
            }

            ko = target.GetComponent<UnitKnockout>();
            if (ko == null)
            {
                _loot.Why = "the takedown returned true but added no UnitKnockout";
                Gaps.Add("loot: " + _loot.Why);
                return;
            }
            _loot.IsOutBefore = GetBool(ko, "IsOut");
            _loot.IsTied = IsTied(target);
            _loot.QueryBefore = QueryDowned(target);
            _loot.Lootable = KoBodyRules.IsLootable(target);
            _loot.KoClaims = Claims(providers, target, out var koWinner);
            _loot.KoWinner = koWinner;

            AddLootStock(target);
            var bag = BagOf(target);
            _loot.StockBefore = bag != null ? bag.Contents.Count : 0;

            var provider = KoBodyInteractionProvider.Instance;
            _lootLogLines = 0;
            _lootListening = true;
            _loot.Tap = provider.TryLoot(_player, target);
            _lootListening = false;
            _loot.NewLogLines = _lootLogLines;

            var session = economy != null ? economy.CurrentSession : null;
            var window = economy != null ? economy.GetComponent<TradeWindow>() : null;
            _loot.Opened = session != null;
            _loot.WindowOpen = window != null && window.IsOpen;
            _loot.Refusal = economy != null ? economy.LastRefusal.ToString() : "<no economy>";
            if (session != null)
            {
                _loot.Lines = session.NpcLines.Count;
                _loot.OwnBag = session.NpcStore != null && bag != null && ReferenceEquals(session.NpcStore, bag);
            }

            // No UI click on Accept: the probe closes the window through the real owner API.
            _loot.AcceptClicked = false;
            if (economy != null) economy.CloseSession();
            _loot.ClosedByProbe = (window == null || !window.IsOpen) &&
                                  (economy == null || economy.CurrentSession == null);
            _loot.StockAfter = bag != null ? bag.Contents.Count : 0;
            _loot.Take = _loot.StockBefore - _loot.StockAfter;

            InvokeVoid(ko, "Wake");
            _loot.IsOutAfterWake = GetBool(ko, "IsOut");
            _loot.QueryAfterWake = QueryDowned(target);

            _loot.Status = "exercised";
            Events.Add("loot tap=" + Bool(_loot.Tap) + " opened=" + Bool(_loot.Opened) +
                       " refusal=" + _loot.Refusal + " ownBag=" + Bool(_loot.OwnBag) +
                       " queryDowned=" + Bool(_loot.QueryBefore) + " queryWoken=" + Bool(_loot.QueryAfterWake) +
                       " closed=" + Bool(_loot.ClosedByProbe) + " take=" + _loot.Take +
                       " warnings=" + _loot.NewLogLines);

            if (!_loot.ServiceInstalled)
                Errors.Add("loot: no loot service is installed; the adapter did not install");
            if (_loot.Tap && !_loot.Opened)
                Errors.Add("loot: TryLoot returned true but EconomyService has no session");
            if (!_loot.QueryBefore)
                Errors.Add("loot: the registered query did not report the KO body as downed");
            if (_loot.QueryAfterWake)
                Errors.Add("loot: the registered query still reported the woken body as downed");
            if (!_loot.ClosedByProbe)
                Errors.Add("loot: the probe could not close the window it opened");

            ReportLootIdentity(target);
            MeasureDeadBody(providers);
        }
        catch (Exception e)
        {
            _loot.Status = "error";
            _loot.Why = e.GetType().Name + ": " + e.Message;
            Errors.Add("loot: " + _loot.Why);
        }
        finally
        {
            _lootListening = false;
            if (economy != null) economy.CloseSession();
            _phase = "pose";
            _next = Time.time + HoverSeconds;
            BeginPoseScenario();
        }
    }

    /// <summary>SurvivorSpawner.SpawnSingle assigns no PopulationPersonId; state the theft gap as a fact.</summary>
    private static void ReportLootIdentity(Unit target)
    {
        if (_loot.PersonId < 0)
        {
            _loot.TheftStatus = "notExercised";
            _loot.TheftWhy = "SurvivorSpawner.SpawnSingle does not assign a population PersonId; " +
                             "LootTheftRules.Decide is NotTheft and no theft report can fire";
            Gaps.Add("loot theft: " + _loot.TheftWhy);
            return;
        }

        _loot.TheftStatus = "notExercised";
        _loot.TheftWhy = "no Accept click and no take were made; a theft report is not exercised";
        Gaps.Add("loot theft: " + _loot.TheftWhy);
    }

    /// <summary>One known cash stack on the probe subject's own bag, so the window has stock to open on.</summary>
    private static void AddLootStock(Unit target)
    {
        var bag = BagOf(target);
        if (bag == null || bag.Contents.Count > 0) return;

        var key = new ItemStackKey(EconomyIds.CurrencyCash, (byte)ItemQuality.Common, 0L);
        if (bag.TryAdd(in key, 1)) _loot.StockAdded = true;
    }

    private static IItemStore BagOf(Unit target)
    {
        return target != null && UnitItemStores.TryGet(target, out var bag) ? bag : null;
    }

    /// <summary>The query EconomyService is actually holding, read through the landed internal accessor.</summary>
    private static bool QueryDowned(Unit unit)
    {
        const string typeName = "Zombera.Economy.Host.EconomyService";
        var info = Require(typeName, ResolveType(typeName), "IsDowned");
        if (!(info is MethodInfo call)) throw new MissingMemberException("not a method: " + typeName + ".IsDowned");
        return call.Invoke(null, new object[] { unit }) is bool downed && downed;
    }

    private static bool IsTied(Unit unit)
    {
        var restraint = unit != null ? unit.GetComponent<UnitRestraint>() : null;
        return restraint != null && restraint.IsTied;
    }

    /// <summary>A living, untied probe-created human (never a world human, never the zombie subject).</summary>
    private static Unit PickProbeSubjectForLoot()
    {
        for (var i = 0; i < _probeSubjects.Count; i++)
        {
            var unit = _probeSubjects[i];
            if (unit == null || !unit.IsAlive) continue;
            if (UnitIncapacitation.IsZombie(unit)) continue;
            if (IsTied(unit)) continue;
            return unit;
        }
        return null;
    }

    /// <summary>The body already killed by the real TryKillIncapacitated path (scenario 4 or the panel kill).</summary>
    private static void MeasureDeadBody(IInteractionTargetProvider[] providers)
    {
        var dead = _third != null && _third.Health != null && _third.Health.IsDead
            ? _third
            : _panelKillSubject != null && _panelKillSubject.Health != null && _panelKillSubject.Health.IsDead
                ? _panelKillSubject
                : null;
        if (dead == null)
        {
            Gaps.Add("loot: no body killed through TryKillIncapacitated was available for the dead-body check");
            return;
        }
        _loot.DeadTarget = NameOf(dead);
        _loot.DeadClaims = Claims(providers, dead, out var winner);
        _loot.DeadWinner = winner;
        _loot.DeadTap = KoBodyInteractionProvider.Instance.TryLoot(_player, dead);
        Events.Add("loot dead tap=" + Bool(_loot.DeadTap) + " winner=" + _loot.DeadWinner +
                   " claims=" + _loot.DeadClaims + " (the dead provider owns the corpse route)");
        if (_loot.DeadTap) Errors.Add("loot: TryLoot returned true on a body killed through TryKillIncapacitated");
    }

    /// <summary>The registry's real order: the same stable CopyByPriority the resolver uses.</summary>
    private static IInteractionTargetProvider[] ProviderOrder()
    {
        var copy = typeof(InteractionTargetRegistry).GetMethod("CopyByPriority",
            BindingFlags.Static | BindingFlags.NonPublic);
        if (copy == null)
        {
            Gaps.Add("loot: InteractionTargetRegistry.CopyByPriority not found; provider order not recorded");
            return new IInteractionTargetProvider[0];
        }
        var buffer = new IInteractionTargetProvider[32];
        var count = (int)copy.Invoke(null, new object[] { buffer });
        var ordered = new IInteractionTargetProvider[count];
        Array.Copy(buffer, ordered, count);
        return ordered;
    }

    private static string DescribeProviders(IInteractionTargetProvider[] providers)
    {
        var text = string.Empty;
        for (var i = 0; i < providers.Length; i++)
        {
            if (providers[i] == null) continue;
            text += (text.Length > 0 ? "," : "") + providers[i].Kind + ":" + providers[i].Priority;
        }
        return text.Length > 0 ? text : "<none registered>";
    }

    /// <summary>Each provider's own claim on the target, in registry order; the first claimer wins a tie.</summary>
    private static string Claims(IInteractionTargetProvider[] providers, Unit target, out string winner)
    {
        winner = "<none>";
        var query = new InteractionQuery
        {
            Actor = _player,
            ActorPosition = target != null ? target.transform.position : _player.transform.position,
            ActorForward = _player.transform.forward,
            DirectMode = true,
            Reach = 3f
        };
        var text = string.Empty;
        for (var i = 0; i < providers.Length; i++)
        {
            var provider = providers[i];
            if (provider == null) continue;
            var claimed = provider.TryGetNearest(in query, out var candidate) && candidate.Target == (object)target;
            text += (text.Length > 0 ? "," : "") + provider.Kind + "=" + Bool(claimed);
            if (claimed && winner == "<none>") winner = provider.Kind;
        }
        return text.Length > 0 ? text : "<none>";
    }

    private static void LootJson(System.Text.StringBuilder json)
    {
        var loot = _loot ?? new LootResult();
        json.AppendLine("  \"loot\": { \"status\": \"" + Escape(loot.Status) + "\", \"why\": \"" + Escape(loot.Why) +
                        "\", \"target\": \"" + Escape(loot.Target) + "\", \"deadTarget\": \"" + Escape(loot.DeadTarget) + "\",");
        json.AppendLine("    \"serviceInstalled\": " + Bool(loot.ServiceInstalled) + ", \"serviceType\": \"" +
                        Escape(loot.ServiceType) + "\", \"economyPresent\": " + Bool(loot.EconomyPresent) +
                        ", \"personId\": " + loot.PersonId + ",");
        json.AppendLine("    \"queryDowned\": " + Bool(loot.QueryBefore) + ", \"queryWoken\": " +
                        Bool(loot.QueryAfterWake) + ", \"isOutBefore\": " + Bool(loot.IsOutBefore) +
                        ", \"isOutAfterWake\": " + Bool(loot.IsOutAfterWake) + ", \"isTied\": " + Bool(loot.IsTied) +
                        ", \"lootable\": " + Bool(loot.Lootable) + ",");
        json.AppendLine("    \"tap\": " + Bool(loot.Tap) + ", \"opened\": " + Bool(loot.Opened) + ", \"ownBag\": " +
                        Bool(loot.OwnBag) + ", \"windowOpen\": " + Bool(loot.WindowOpen) + ", \"closedByProbe\": " +
                        Bool(loot.ClosedByProbe) + ", \"acceptClicked\": " + Bool(loot.AcceptClicked) + ",");
        json.AppendLine("    \"refusal\": \"" + Escape(loot.Refusal) + "\", \"lines\": " + loot.Lines +
                        ", \"stockAdded\": " + Bool(loot.StockAdded) + ", \"stockBefore\": " + loot.StockBefore +
                        ", \"stockAfter\": " + loot.StockAfter + ", \"take\": " + loot.Take +
                        ", \"newWarningLines\": " + loot.NewLogLines + ",");
        json.AppendLine("    \"providerOrder\": \"" + Escape(loot.Order) + "\", \"koClaims\": \"" + Escape(loot.KoClaims) +
                        "\", \"koWinner\": \"" + Escape(loot.KoWinner) + "\", \"deadClaims\": \"" + Escape(loot.DeadClaims) +
                        "\", \"deadWinner\": \"" + Escape(loot.DeadWinner) + "\", \"deadTap\": " + Bool(loot.DeadTap) + ",");
        json.AppendLine("    \"theftStatus\": \"" + Escape(loot.TheftStatus) + "\", \"theftWhy\": \"" +
                        Escape(loot.TheftWhy) + "\" },");
    }
}

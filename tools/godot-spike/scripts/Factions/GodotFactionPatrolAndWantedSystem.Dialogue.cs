// GodotFactionPatrolAndWantedSystem.Dialogue.cs — Faction NPC roster (Government, Ironhaven,
// Traders, Bandits) branching dialogue graphs, skill/reputation/money checks, and outcomes.

using System;
using Godot;
using Zombera.Economy;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotFactionPatrolAndWantedSystem
    {
        private uint _dialogueSalt;

        public string GetFreshNpcChatter(DialogueNpcProfile npc, float outbreak01 = 0f)
        {
            if (npc == null) return "";
            var place = ResolveSettlementForFaction(npc.FactionId);
            var lib = GodotOrchDialogueLibrary.EnsureLoaded();
            var simHours = (float)_simGameHours;
            var cat = GodotOrchDialogueLibrary.ResolveWorldCategory(
                simHours, outbreak01, _wanted.WantedLevel, npc.FactionId, fleeing: false);
            return lib.PickLine(cat, ++_dialogueSalt, place, npc.Name);
        }

        private string ResolveSettlementForFaction(string factionId)
        {
            return TryGetOutpostForFaction(factionId, out var op) && !string.IsNullOrWhiteSpace(op.SettlementName)
                ? op.SettlementName
                : "Westbridge";
        }

        public DialogueOutcomeResult ResolveDialogueChoice(string npcId, string nodeId, int choiceIndex)
        {
            var res = new DialogueOutcomeResult();
            if (!_npcById.TryGetValue(npcId ?? "", out var npc)) { res.Summary = "NPC unavailable"; return res; }
            if (!npc.Nodes.TryGetValue(nodeId ?? npc.RootNodeId, out var node)) { res.Summary = "Node missing"; return res; }
            if (choiceIndex < 0 || choiceIndex >= node.Choices.Length) { res.Summary = "Invalid choice"; return res; }

            var c = node.Choices[choiceIndex];
            if (!EvaluateCheck(npc, c))
            {
                res.Success = false;
                res.NextNodeId = string.IsNullOrEmpty(c.FailNextNodeId) ? node.NodeId : c.FailNextNodeId;
                res.Summary = string.IsNullOrEmpty(c.FailReason) ? "Check failed" : c.FailReason;
                return res;
            }

            res.Success = true;
            res.Outcome = c.Outcome;
            res.NextNodeId = c.NextNodeId;
            ApplyDialogueOutcome(npc, c, res);
            RefreshDynamicNodeText(npc, res);
            return res;
        }

        private void RefreshDynamicNodeText(DialogueNpcProfile npc, DialogueOutcomeResult res)
        {
            if (res.Outcome != DialogueOutcomeKind.GainRumors || string.IsNullOrEmpty(res.NextNodeId)) return;
            if (!npc.Nodes.TryGetValue(res.NextNodeId, out var target)) return;
            var fresh = GetFreshNpcChatter(npc);
            if (!string.IsNullOrWhiteSpace(fresh)) target.Text = fresh;
        }

        private void BuildDefaultNpcRoster()
        {
            AddNpc(CreateGovNpc(_outposts[0]), _outposts[0]);
            AddNpc(CreateIronhavenNpc(_outposts[1]), _outposts[1]);
            AddNpc(CreateTraderNpc(_outposts[2]), _outposts[2]);
            AddNpc(CreateBanditNpc(_outposts[3]), _outposts[3]);
        }

        private void AddNpc(DialogueNpcProfile npc, FactionOutpostDescriptor op)
        {
            var nx = op.CenterXZ.X + 1.8f;
            var nz = op.CenterXZ.Y + 2.2f;
            npc.WorldPos = new Vector3(nx, SampleTerrainY(nx, nz), nz);
            npc.Reputation = GetReputation(npc.FactionId);
            _npcs.Add(npc);
            _npcById[npc.NpcId] = npc;
        }

        private DialogueNpcProfile CreateGovNpc(FactionOutpostDescriptor op)
        {
            var npc = new DialogueNpcProfile
            {
                NpcId = op.LeaderNpcId, Name = "Sgt. Cole Vance", FactionId = FactionRoster.Government,
                RoleTitle = $"Precinct Watch · {op.SettlementName}", PortraitFile = "portrait_01.jpg"
            };
            npc.Nodes["root"] = new DialogueNode
            {
                NodeId = "root", SpeakerName = npc.Name, FactionId = npc.FactionId, RoleTitle = npc.RoleTitle,
                Text = $"Keep your hands visible around {op.SettlementName}. State your business with the Municipal Watch.",
                Choices = new[]
                {
                    new DialogueChoice { Label = "Pay Bounty & Clear Record", NextNodeId = "bounty_done", Outcome = DialogueOutcomeKind.PayBounty, CheckKind = DialogueCheckKind.Money, FailNextNodeId = "bounty_fail", FailReason = "Insufficient cash to settle bounty." },
                    new DialogueChoice { Label = "Ask Local Rumors", NextNodeId = "rumors", Outcome = DialogueOutcomeKind.GainRumors },
                    new DialogueChoice { Label = "Request Security Contract", NextNodeId = "quest", Outcome = DialogueOutcomeKind.ReceiveQuest, CheckKind = DialogueCheckKind.Reputation, RequiredValue = 0, FailNextNodeId = "root", FailReason = "Government standing too low." },
                    new DialogueChoice { Label = "Leave", NextNodeId = "", Outcome = DialogueOutcomeKind.Close }
                }
            };
            npc.Nodes["bounty_done"] = MakeLeaf(npc, "bounty_done", "Record expunged. Stay clear of restricted zones and stolen containers.");
            npc.Nodes["bounty_fail"] = MakeLeaf(npc, "bounty_fail", "Not enough cash on hand. Surrender at the gate or bring the full fine.");
            npc.Nodes["rumors"] = MakeLeaf(npc, "rumors", "Dispatch logs show raider scouts probing the outer highway and heavy infected pressure east of the depot.");
            npc.Nodes["quest"] = MakeLeaf(npc, "quest", "Contract logged: sweep the perimeter highway and report any bandit roadblocks.");
            return npc;
        }

        private DialogueNpcProfile CreateIronhavenNpc(FactionOutpostDescriptor op)
        {
            var npc = new DialogueNpcProfile
            {
                NpcId = op.LeaderNpcId, Name = "Warden Mara Hollis", FactionId = FactionRoster.Ironhaven,
                RoleTitle = $"Quartermaster · {op.SettlementName}", PortraitFile = "portrait_02.jpg"
            };
            npc.Nodes["root"] = new DialogueNode
            {
                NodeId = "root", SpeakerName = npc.Name, FactionId = npc.FactionId, RoleTitle = npc.RoleTitle,
                Text = "Ironhaven holds this line with discipline and spare parts. You looking to pitch in or trade?",
                Choices = new[]
                {
                    new DialogueChoice { Label = "Recruit Ironhaven Scout [REP 15+]", NextNodeId = "recruited", Outcome = DialogueOutcomeKind.RecruitSurvivor, CheckKind = DialogueCheckKind.Reputation, RequiredValue = 15, FailNextNodeId = "recruit_no", FailReason = "Need Ironhaven Rep >= 15." },
                    new DialogueChoice { Label = "Ask Local Rumors", NextNodeId = "rumors", Outcome = DialogueOutcomeKind.GainRumors },
                    new DialogueChoice { Label = "Request Trade Discount [SKILL 2+]", NextNodeId = "discount", Outcome = DialogueOutcomeKind.TradeDiscount, OutcomeValue = 15, CheckKind = DialogueCheckKind.Skill, CheckKey = "Speech", RequiredValue = 2, FailNextNodeId = "root", FailReason = "Speech check failed." },
                    new DialogueChoice { Label = "Leave", NextNodeId = "", Outcome = DialogueOutcomeKind.Close }
                }
            };
            npc.Nodes["recruited"] = MakeLeaf(npc, "recruited", "Scout Jonah Reyes is assigned to your squad. Keep him fed and armed.");
            npc.Nodes["recruit_no"] = MakeLeaf(npc, "recruit_no", "Earn our trust first. Clear infected around the perimeter and check back.");
            npc.Nodes["rumors"] = MakeLeaf(npc, "rumors", "Our patrols spotted a caravan convoy heading south and fresh fuel drums near the rail yard.");
            npc.Nodes["discount"] = MakeLeaf(npc, "discount", "Fair enough — Ironhaven depot prices are marked down 15% for your crew.");
            return npc;
        }

        private DialogueNpcProfile CreateTraderNpc(FactionOutpostDescriptor op)
        {
            var npc = new DialogueNpcProfile
            {
                NpcId = op.LeaderNpcId, Name = "Eli 'Ledger' Cho", FactionId = FactionRoster.Traders,
                RoleTitle = $"Caravan Broker · {op.SettlementName}", PortraitFile = "portrait_03.jpg"
            };
            npc.Nodes["root"] = new DialogueNode
            {
                NodeId = "root", SpeakerName = npc.Name, FactionId = npc.FactionId, RoleTitle = npc.RoleTitle,
                Text = "Clean ammo, canned rations, and rumors — everything moves faster with cash on the table.",
                Choices = new[]
                {
                    new DialogueChoice { Label = "Request Trade Terms", NextNodeId = "trade_branch", Outcome = DialogueOutcomeKind.None },
                    new DialogueChoice { Label = "Ask Local Rumors", NextNodeId = "rumors", Outcome = DialogueOutcomeKind.GainRumors },
                    new DialogueChoice { Label = "Take Supply Run Quest", NextNodeId = "quest", Outcome = DialogueOutcomeKind.ReceiveQuest },
                    new DialogueChoice { Label = "Leave", NextNodeId = "", Outcome = DialogueOutcomeKind.Close }
                }
            };
            npc.Nodes["trade_branch"] = new DialogueNode
            {
                NodeId = "trade_branch", SpeakerName = npc.Name, FactionId = npc.FactionId, RoleTitle = npc.RoleTitle,
                Text = "Regulars get better margins. Show good standing and I will knock 20% off caravan stock.",
                Choices = new[]
                {
                    new DialogueChoice { Label = "Lock In 20% Trade Discount [REP 10+]", NextNodeId = "discount_ok", Outcome = DialogueOutcomeKind.TradeDiscount, OutcomeValue = 20, CheckKind = DialogueCheckKind.Reputation, RequiredValue = 10, FailNextNodeId = "root", FailReason = "Need Trader Rep >= 10." },
                    new DialogueChoice { Label = "Back", NextNodeId = "root", Outcome = DialogueOutcomeKind.None }
                }
            };
            npc.Nodes["discount_ok"] = MakeLeaf(npc, "discount_ok", "Deal sealed — 20% Caravan Broker discount active across regional stalls.");
            npc.Nodes["rumors"] = MakeLeaf(npc, "rumors", "Watch the precinct cruisers if you crack locked crates; stolen tags trigger instant heat.");
            npc.Nodes["quest"] = MakeLeaf(npc, "quest", "Quest added: deliver medical supplies between the Crossroads Hub and Ironhaven Bastion.");
            return npc;
        }

        private DialogueNpcProfile CreateBanditNpc(FactionOutpostDescriptor op)
        {
            var npc = new DialogueNpcProfile
            {
                NpcId = op.LeaderNpcId, Name = "Raze Kalloway", FactionId = FactionRoster.Bandits,
                RoleTitle = $"Raider Scout · {op.SettlementName}", PortraitFile = "portrait_04.jpg"
            };
            npc.Nodes["root"] = new DialogueNode
            {
                NodeId = "root", SpeakerName = npc.Name, FactionId = npc.FactionId, RoleTitle = npc.RoleTitle,
                Text = "Wrong turn, drifter. Drop $200 road toll or draw iron right here.",
                Choices = new[]
                {
                    new DialogueChoice { Label = "Pay $200 Toll", NextNodeId = "toll_paid", Outcome = DialogueOutcomeKind.GainRumors, CheckKind = DialogueCheckKind.Money, RequiredValue = 200, FailNextNodeId = "ambush", FailReason = "Not enough cash — raiders turn hostile!" },
                    new DialogueChoice { Label = "Provoke Ambush", NextNodeId = "ambush", Outcome = DialogueOutcomeKind.ProvokeAmbush },
                    new DialogueChoice { Label = "Leave", NextNodeId = "", Outcome = DialogueOutcomeKind.Close }
                }
            };
            npc.Nodes["toll_paid"] = MakeLeaf(npc, "toll_paid", "Smart choice. Our boys will leave your convoy alone for now.");
            npc.Nodes["ambush"] = MakeLeaf(npc, "ambush", "Big mistake! Raiders! Take them down!");
            return npc;
        }

        private static DialogueNode MakeLeaf(DialogueNpcProfile npc, string id, string text) => new()
        {
            NodeId = id, SpeakerName = npc.Name, FactionId = npc.FactionId, RoleTitle = npc.RoleTitle, Text = text,
            Choices = new[] { new DialogueChoice { Label = "Done", NextNodeId = "", Outcome = DialogueOutcomeKind.Close } }
        };

        private bool EvaluateCheck(DialogueNpcProfile npc, DialogueChoice c) => c.CheckKind switch
        {
            DialogueCheckKind.Reputation => GetReputation(npc.FactionId) >= c.RequiredValue,
            DialogueCheckKind.Money => GetPlayerCash() >= (c.Outcome == DialogueOutcomeKind.PayBounty ? _wanted.BountyAmount : c.RequiredValue),
            DialogueCheckKind.Skill => 4 >= c.RequiredValue,
            _ => true
        };

        private void ApplyDialogueOutcome(DialogueNpcProfile npc, DialogueChoice c, DialogueOutcomeResult res)
        {
            switch (c.Outcome)
            {
                case DialogueOutcomeKind.TradeDiscount:
                    _tradeDiscountPct = Math.Max(_tradeDiscountPct, c.OutcomeValue > 0 ? c.OutcomeValue : 15);
                    res.TradeDiscountPct = _tradeDiscountPct;
                    res.Summary = $"Trade discount active ({_tradeDiscountPct}% off)";
                    break;
                case DialogueOutcomeKind.RecruitSurvivor:
                    var recruit = $"{npc.FactionId} Scout #{_recruitedSurvivors.Count + 1}";
                    _recruitedSurvivors.Add(recruit);
                    res.RecruitedName = recruit;
                    res.Summary = $"Recruited {recruit}";
                    break;
                case DialogueOutcomeKind.PayBounty:
                    var paid = _wanted.BountyAmount;
                    res.BountyCleared = PayBail(allowCredit: paid == 0);
                    res.CashDelta = -paid;
                    res.Summary = res.BountyCleared ? $"Bounty cleared (${CashFormat.Compact(paid)})" : "No active bounty to clear";
                    break;
                case DialogueOutcomeKind.ReceiveQuest:
                    var q = $"{npc.FactionId} Patrol Contract #{_activeQuests.Count + 1}";
                    _activeQuests.Add(q);
                    res.QuestGranted = q;
                    res.Summary = $"Quest received: {q}";
                    break;
                case DialogueOutcomeKind.ProvokeAmbush:
                    res.AmbushTriggered = true;
                    AdjustReputation(npc.FactionId, -20);
                    res.ReputationDelta = -20;
                    res.Summary = $"{npc.FactionId} ambush triggered!";
                    break;
                case DialogueOutcomeKind.GainRumors:
                    if (c.CheckKind == DialogueCheckKind.Money && c.RequiredValue > 0) { SpendCash(c.RequiredValue); res.CashDelta = -c.RequiredValue; }
                    AdjustReputation(npc.FactionId, 3);
                    res.ReputationDelta = 3;
                    res.Summary = "Learned regional intel (+3 rep)";
                    break;
                default:
                    res.Summary = c.Label;
                    break;
            }
            npc.Reputation = GetReputation(npc.FactionId);
        }
    }
}

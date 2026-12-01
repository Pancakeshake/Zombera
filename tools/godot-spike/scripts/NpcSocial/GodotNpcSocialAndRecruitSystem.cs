// GodotNpcSocialAndRecruitSystem.cs — Milestone G53: Procedural 24-NPC population roster
// generated via Tier-1 Zombera.Social.NpcProfileGenerator, skill-checked SocialCheckModel +
// SocialConsequenceApplier engine, dynamic survivor recruitment wired to G45 SquadJobs, and
// contextual ambient CrowdTalk chatter ring buffer.

using System;
using System.Collections.Generic;
using Godot;
using Zombera.Factions;
using Zombera.Social;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike.NpcSocial
{
    public sealed class GodotNpcSocialAndRecruitSystem
    {
        public const int RosterCount = 24;
        public const int MaxBubbles = 12;
        public const float DefaultBubbleTtlSec = 4.5f;
        private const float AmbientChatterIntervalSec = 6.5f;

        private readonly List<ProceduralNpcRecord> _roster = new(RosterCount);
        private readonly Dictionary<string, ProceduralNpcRecord> _byId = new(StringComparer.OrdinalIgnoreCase);
        private readonly List<string> _recruitedIds = new(8);
        private readonly CrowdTalkBubble[] _bubbles = new CrowdTalkBubble[MaxBubbles];
        private readonly Dictionary<SocialCheckKind, SocialOptionDefinition> _options = new(4);

        private ZomberaMain _host;
        private NamePoolSet _namePools;
        private XorShiftSocialRandom _rng;
        private int _bubbleWriteIdx, _nextBubbleId;
        private float _chatterAccum;

        public IReadOnlyList<ProceduralNpcRecord> Roster => _roster;
        public IReadOnlyList<string> RecruitedIds => _recruitedIds;
        public string LastStatusMessage { get; private set; } = "24 procedural survivors active.";

        public GodotNpcSocialAndRecruitSystem()
        {
            for (var i = 0; i < MaxBubbles; i++) _bubbles[i] = new CrowdTalkBubble();
            BuildTier1OptionDefinitions();
        }

        public void Initialize(ZomberaMain host)
        {
            _host = host;
            _namePools = NpcSocialPools.CreateNamePools();
            var worldSeed = (ulong)Math.Max(1, host?.WorldScene?.Seed ?? 1);
            _rng = new XorShiftSocialRandom(SocialHash.SplitMix64(worldSeed ^ 0x53A9C2E1UL));
            GenerateProceduralRoster(worldSeed);
        }

        public void Dispose()
        {
            _roster.Clear();
            _byId.Clear();
            _recruitedIds.Clear();
            for (var i = 0; i < MaxBubbles; i++) _bubbles[i].Active = false;
        }

        public ProceduralNpcRecord GetNpc(string npcId) =>
            !string.IsNullOrEmpty(npcId) && _byId.TryGetValue(npcId, out var r) ? r : null;

        public ProceduralNpcRecord FindNearestNpc(Vector3 playerPos, float maxDistM = 18f)
        {
            ProceduralNpcRecord best = null;
            var bestSq = maxDistM * maxDistM;
            for (var i = 0; i < _roster.Count; i++)
            {
                var r = _roster[i];
                var dx = r.WorldPos.X - playerPos.X;
                var dz = r.WorldPos.Z - playerPos.Z;
                var dSq = dx * dx + dz * dz;
                if (dSq <= bestSq) { bestSq = dSq; best = r; }
            }
            return best;
        }

        public ProceduralNpcRecord FindBestNpcForFaction(string factionId)
        {
            for (var i = 0; i < _roster.Count; i++)
                if (string.Equals(_roster[i].FactionId, factionId, StringComparison.OrdinalIgnoreCase) && !_roster[i].Hostile)
                    return _roster[i];
            return _roster.Count > 0 ? _roster[0] : null;
        }

        public int PreviewCheckChancePct(string npcId, SocialCheckKind checkKind, int playerLeadershipSkill)
        {
            var npc = GetNpc(npcId);
            if (npc == null) return 0;
            var day = Math.Max(0, (_host?.LastFrame?.DayNumber ?? 1) - 1);
            var ctx = SocialCheckContext.Create(npc.Profile, npc.SocialState, day);
            var skill = Math.Clamp(playerLeadershipSkill, 1, 100);
            ctx = ctx.WithTalkerSkills(skill, skill, Math.Max(1, skill - 5), Math.Max(1, skill));
            ctx.RepeatCountToday = npc.ChecksToday;
            ctx.FactionStanding = _host?.FactionsWanted?.GetReputation(npc.FactionId) ?? 0;
            ctx.WantedStars = _host?.FactionsWanted?.WantedState?.WantedLevel ?? 0;
            ctx.HasCurrency = true;
            var check = SocialCheckModel.Resolve(in ctx, _options[checkKind], new FixedRollSocialRandom(0.5f));
            return Math.Clamp(check.Chance, 5, 95);
        }

        public CrowdTalkBubble EmitReactionCrowdTalk(ProceduralNpcRecord npc, string text, CrowdTalkTopic topic = CrowdTalkTopic.Ambient)
        {
            if (npc == null || string.IsNullOrWhiteSpace(text)) return null;
            var slot = _bubbles[_bubbleWriteIdx];
            slot.Id = ++_nextBubbleId;
            slot.NpcId = npc.NpcId;
            slot.SpeakerName = npc.FullName;
            slot.Topic = topic;
            slot.Text = text;
            slot.SpeakerPos = npc.WorldPos;
            slot.MaxTtlSec = DefaultBubbleTtlSec;
            slot.RemainingSec = DefaultBubbleTtlSec;
            slot.Active = true;
            _bubbleWriteIdx = (_bubbleWriteIdx + 1) % MaxBubbles;
            return slot;
        }

        public void Tick(float dt)
        {
            if (dt <= 0f) return;
            for (var i = 0; i < MaxBubbles; i++)
            {
                if (!_bubbles[i].Active) continue;
                _bubbles[i].RemainingSec -= dt;
                if (_bubbles[i].RemainingSec <= 0f) _bubbles[i].Active = false;
            }

            _chatterAccum += dt;
            if (_chatterAccum < AmbientChatterIntervalSec || _roster.Count == 0) return;
            _chatterAccum = 0f;
            EmitContextualCrowdTalk();
        }

        public SocialAttemptResult AttemptSocialCheck(
            string npcId, SocialCheckKind checkKind, int playerLeadershipSkill, float? forcedRoll01 = null)
        {
            var npc = GetNpc(npcId);
            if (npc == null)
                return new SocialAttemptResult(false, checkKind, SocialOutcome.Fail, 0, 0, 0, 0, false, "", "Unknown NPC.");

            var day = Math.Max(0, (_host?.LastFrame?.DayNumber ?? 1) - 1);
            var ctx = SocialCheckContext.Create(npc.Profile, npc.SocialState, day);
            var skill = Math.Clamp(playerLeadershipSkill, 1, 100);
            ctx = ctx.WithTalkerSkills(skill, skill, Math.Max(1, skill - 5), Math.Max(1, skill));
            ctx.RepeatCountToday = npc.ChecksToday;
            ctx.FactionStanding = _host?.FactionsWanted?.GetReputation(npc.FactionId) ?? 0;
            ctx.WantedStars = _host?.FactionsWanted?.WantedState?.WantedLevel ?? 0;
            ctx.HasCurrency = true;

            var option = _options[checkKind];
            ISocialRandom roller = forcedRoll01.HasValue ? new FixedRollSocialRandom(forcedRoll01.Value) : _rng;
            var dispBefore = npc.Disposition;

            var check = SocialCheckModel.Resolve(in ctx, option, roller);
            SocialConsequenceApplier.Apply(option, in check, npc.Profile, npc.SocialState, in ctx, npc.Profile.Cash);
            npc.ChecksToday++;

            var delta = ComputeDispositionDelta(checkKind, check.Outcome);
            npc.Disposition = Math.Clamp(npc.Disposition + delta, -100, 100);
            npc.SocialState.Trust = Math.Clamp(npc.Disposition, SocialTuning.TrustMin, SocialTuning.TrustMax);

            var provoked = check.Outcome == SocialOutcome.CritFail && (checkKind == SocialCheckKind.Intimidation || npc.Disposition <= -45);
            if (provoked) npc.Hostile = true;

            if (check.Success && checkKind == SocialCheckKind.Barter)
                npc.TradeDiscountPct = Math.Clamp(npc.TradeDiscountPct + (check.Outcome == SocialOutcome.CritSuccess ? 15 : 10), 0, 25);

            var rumor = check.Success ? BuildContextualRumor(npc, checkKind) : "";
            LastStatusMessage = $"{npc.FullName}: {checkKind} {check.Outcome} ({check.Chance}% -> disp {dispBefore}..{npc.Disposition})";
            return new SocialAttemptResult(
                check.Success, checkKind, check.Outcome, check.Chance,
                dispBefore, npc.Disposition, npc.TradeDiscountPct, provoked, rumor, LastStatusMessage);
        }

        public RecruitAttemptResult AttemptRecruitSurvivor(
            string npcId, int playerCash, int squadCount, int playerLeadership = 30)
        {
            var npc = GetNpc(npcId);
            if (npc == null) return new RecruitAttemptResult(false, npcId ?? "", "", 0, SquadJobType.HaulLoot, squadCount, "NPC not found.");
            if (npc.Recruited) return new RecruitAttemptResult(false, npc.NpcId, npc.FullName, 0, npc.PrimaryJob, squadCount, "Already in squad.");
            if (!npc.Recruitable || npc.Hostile || RecruitRankGate.Refuses(npc.Profile))
                return new RecruitAttemptResult(false, npc.NpcId, npc.FullName, 0, npc.PrimaryJob, squadCount, RecruitRankGate.RefusalReason);

            var leadershipCap = 3 + Math.Max(0, playerLeadership) / 15;
            if (squadCount >= leadershipCap)
                return new RecruitAttemptResult(false, npc.NpcId, npc.FullName, 0, npc.PrimaryJob, squadCount, $"Leadership squad cap reached ({leadershipCap}).");

            var factionRep = _host?.FactionsWanted?.GetReputation(npc.FactionId) ?? 0;
            if (npc.Disposition < 15 && factionRep < 25)
                return new RecruitAttemptResult(false, npc.NpcId, npc.FullName, 0, npc.PrimaryJob, squadCount, "Needs higher disposition (>= 15) or faction standing.");
            if (playerCash < npc.RecruitCostCash)
                return new RecruitAttemptResult(false, npc.NpcId, npc.FullName, 0, npc.PrimaryJob, squadCount, $"Requires ${npc.RecruitCostCash} signing stipend.");

            npc.Recruited = true;
            if (!_recruitedIds.Contains(npc.NpcId)) _recruitedIds.Add(npc.NpcId);

            // Wire newly recruited survivor straight into G45 autonomous camp SquadJobs!
            var jobs = _host?.SquadJobs;
            if (jobs != null)
            {
                jobs.AddMember(npc.NpcId);
                jobs.SetPriority(npc.NpcId, npc.PrimaryJob, 1);
                jobs.SetPriority(npc.NpcId, npc.SecondaryJob, 2);
            }

            var newSquadCount = Math.Max(squadCount + 1, jobs?.MemberCount ?? (squadCount + 1));
            LastStatusMessage = $"Recruited {npc.FullName} ({npc.Occupation}) -> assigned G45 job [{npc.PrimaryJob}].";
            return new RecruitAttemptResult(true, npc.NpcId, npc.FullName, npc.RecruitCostCash, npc.PrimaryJob, newSquadCount, LastStatusMessage);
        }

        public CrowdTalkBubble EmitContextualCrowdTalk(CrowdTalkTopic? topicOverride = null, int? speakerIndex = null)
        {
            if (_roster.Count == 0 || !CrowdTalkPresenceRule.AllowsTalkState(0)) return null;
            var idx = speakerIndex.HasValue
                ? Math.Clamp(speakerIndex.Value, 0, _roster.Count - 1)
                : (int)(_rng.NextFloat01() * _roster.Count) % _roster.Count;
            var npc = _roster[idx];
            var topic = topicOverride ?? DetectActiveTopic();
            var line = ComposeCrowdTalkLine(npc, topic);

            var slot = _bubbles[_bubbleWriteIdx];
            slot.Id = ++_nextBubbleId;
            slot.NpcId = npc.NpcId;
            slot.SpeakerName = npc.FullName;
            slot.Topic = topic;
            slot.Text = line;
            slot.SpeakerPos = npc.WorldPos;
            slot.MaxTtlSec = DefaultBubbleTtlSec;
            slot.RemainingSec = DefaultBubbleTtlSec;
            slot.Active = true;

            _bubbleWriteIdx = (_bubbleWriteIdx + 1) % MaxBubbles;
            return slot;
        }

        public int CopyActiveBubbles(List<CrowdTalkBubble> dest)
        {
            if (dest == null) return 0;
            dest.Clear();
            for (var i = 0; i < MaxBubbles; i++)
                if (_bubbles[i].Active && _bubbles[i].RemainingSec > 0f) dest.Add(_bubbles[i]);
            return dest.Count;
        }

        public NpcSocialSelfTestResult RunHeadlessSelfTest(
            GodotCrowdTalkOverlay crowdTalkUi = null,
            GodotNpcSocialOverlay socialUi = null)
        {
            // 1. Verify 24 distinct procedural profiles with unique names, traits & backstories
            var uniqueNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var profilesValid = _roster.Count == RosterCount;
            for (var i = 0; i < _roster.Count; i++)
            {
                var r = _roster[i];
                uniqueNames.Add(r.FullName);
                if (!r.Profile.IsValid() || r.Traits.Length == 0 || string.IsNullOrWhiteSpace(r.Backstory))
                    profilesValid = false;
            }
            profilesValid &= uniqueNames.Count == RosterCount;

            // 2. Skill-checked Persuasion (success) & Intimidation (crit-fail) shift disposition cleanly
            var targetA = _roster[0];
            var targetB = _roster[1];
            var pers = AttemptSocialCheck(targetA.NpcId, SocialCheckKind.Persuasion, playerLeadershipSkill: 70, forcedRoll01: 0.08f);
            var barter = AttemptSocialCheck(targetA.NpcId, SocialCheckKind.Barter, playerLeadershipSkill: 65, forcedRoll01: 0.12f);
            var intimFail = AttemptSocialCheck(targetB.NpcId, SocialCheckKind.Intimidation, playerLeadershipSkill: 15, forcedRoll01: 0.99f);
            var socialChecksOk = pers.Success && pers.DispositionAfter > pers.DispositionBefore
                && barter.Success && barter.TradeDiscountPct > 0
                && !intimFail.Success && intimFail.Outcome == SocialOutcome.CritFail && intimFail.DispositionAfter < intimFail.DispositionBefore && intimFail.HostileProvoked;

            // 3. Dynamic Survivor Recruitment -> transfers to squad & wires G45 SquadJobs priorities
            targetA.Disposition = Math.Max(targetA.Disposition, 30);
            var jobsBefore = _host?.SquadJobs?.MemberCount ?? 0;
            var rec = AttemptRecruitSurvivor(targetA.NpcId, playerCash: 1000, squadCount: 2, playerLeadership: 40);
            var jobsAfter = _host?.SquadJobs?.MemberCount ?? 0;
            var recruitOk = rec.Success && targetA.Recruited && (_host?.SquadJobs == null || jobsAfter > jobsBefore);

            // 4. Contextual Ambient CrowdTalk + screen-projected tag fade & Crimson social modal wiring
            var bStorm = EmitContextualCrowdTalk(CrowdTalkTopic.StormWeather, 2);
            var bSurge = EmitContextualCrowdTalk(CrowdTalkTopic.OutbreakSurge, 3);
            var bBounty = EmitContextualCrowdTalk(CrowdTalkTopic.WantedBounty, 4);
            var bPower = EmitContextualCrowdTalk(CrowdTalkTopic.PowerShutoff, 5);
            var activeList = new List<CrowdTalkBubble>(8);
            var activeCount = CopyActiveBubbles(activeList);
            var fadeNear = GodotCrowdTalkOverlay.ComputeTagAlpha(15f, 3.0f, DefaultBubbleTtlSec);
            var fadeMid = GodotCrowdTalkOverlay.ComputeTagAlpha(54f, 3.0f, DefaultBubbleTtlSec);
            var fadeFar = GodotCrowdTalkOverlay.ComputeTagAlpha(75f, 3.0f, DefaultBubbleTtlSec);
            var uiOk = fadeNear > 0.9f && fadeMid > 0.1f && fadeMid < fadeNear && fadeFar == 0f;
            if (crowdTalkUi != null)
            {
                crowdTalkUi.Update(0.05f, isPlaying: true, hideHud: false);
                uiOk &= crowdTalkUi.RenderedSurvivorParts >= RosterCount * 4;
            }
            if (socialUi != null)
            {
                var opened = socialUi.OpenForFaction(FactionRoster.Traders);
                var uiCheck = socialUi.RunSocialCheck(SocialCheckKind.Persuasion, forcedRoll01: 0.08f);
                socialUi.Close();
                uiOk &= opened && uiCheck.Success && !socialUi.IsOpen;
            }
            var crowdTalkOk = bStorm != null && bSurge != null && bBounty != null && bPower != null
                && activeCount >= 4 && MathF.Abs(bStorm.RemainingSec - DefaultBubbleTtlSec) < 0.05f && uiOk;

            // Reset test mutations cleanly
            GenerateProceduralRoster((ulong)Math.Max(1, _host?.WorldScene?.Seed ?? 1));
            for (var i = 0; i < MaxBubbles; i++) _bubbles[i].Active = false;

            var ok = profilesValid && socialChecksOk && recruitOk && crowdTalkOk;
            return new NpcSocialSelfTestResult(ok, _roster.Count, socialChecksOk, recruitOk, crowdTalkOk);
        }

        private void GenerateProceduralRoster(ulong worldSeed)
        {
            _roster.Clear();
            _byId.Clear();
            _recruitedIds.Clear();

            var usedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var center = _host?.CityCenter ?? Vector2.Zero;
            var buildings = _host?.WorldScene?.Buildings;
            var factions = new[] { FactionRoster.Ironhaven, FactionRoster.Traders, FactionRoster.Government, FactionRoster.Traders };

            for (var i = 0; i < RosterCount; i++)
            {
                var district = NpcSocialPools.DistrictNames[i % NpcSocialPools.DistrictNames.Length];
                var isFemale = (i & 1) == 1;
                var profile = GenerateUniqueProfile(worldSeed, i, isFemale, district, usedNames);
                var faction = factions[i % factions.Length];
                profile.FactionId = faction;
                profile.BaseTierId = FactionRoster.GetTierId(faction);
                profile.BaseRank = FactionRank.RankAndFile;
                profile.Rank = FactionRank.RankAndFile;

                var state = NpcSocialState.CreateDefault(in profile.Key, profile);
                var fullName = $"{profile.FirstName} {profile.LastName}";
                var backstory = profile.BackstoryHooks.Length > 0 ? profile.BackstoryHooks[0] : $"{fullName} survived in {district}.";
                var (primaryJob, secondaryJob) = NpcSocialPools.JobsForOccupation(profile.Occupation);
                var pos = ResolveDistrictAnchor(i, buildings, center);

                var rec = new ProceduralNpcRecord
                {
                    NpcId = $"npc_soc_{i + 1:D2}",
                    Profile = profile,
                    SocialState = state,
                    FullName = fullName,
                    Occupation = profile.Occupation,
                    Backstory = backstory,
                    Traits = profile.Traits,
                    FactionId = faction,
                    AssignedDistrict = district,
                    WorldPos = pos,
                    Disposition = Math.Clamp(state.Trust, -100, 100),
                    Recruitable = !RecruitRankGate.Refuses(profile),
                    RecruitCostCash = 180 + (profile.Wealth / 2) * 5,
                    PrimaryJob = primaryJob,
                    SecondaryJob = secondaryJob
                };
                _roster.Add(rec);
                _byId[rec.NpcId] = rec;
            }
        }

        private NpcProfile GenerateUniqueProfile(ulong worldSeed, int index, bool isFemale, string district, HashSet<string> usedNames)
        {
            for (var attempt = 0; attempt < 24; attempt++)
            {
                var seed = SocialHash.SplitMix64(worldSeed * 1009UL + (ulong)(index * 97 + attempt * 13 + 7));
                var inputs = new NpcSeedInputs
                {
                    Seed = seed,
                    BodyId = isFemale ? "HumanFemale" : "HumanMale",
                    HouseKind = (NpcHouseKind)((index % 5) + 1),
                    Storeys = (index % 3) + 1,
                    WorkKind = (index % 7 == 0) ? NpcWorkKind.Retiree : NpcWorkKind.Resident,
                    HouseholdSize = (index % 4) + 1,
                    HomePlace = district,
                    SeedSource = "survivor",
                    PersonId = 1000 + index,
                    NpcKey = $"p:{1000 + index}"
                };
                var p = NpcProfileGenerator.Generate(in inputs, _namePools);
                if (usedNames.Add($"{p.FirstName} {p.LastName}")) return p;
            }
            var fb = new NpcSeedInputs { Seed = worldSeed + (ulong)index + 9999UL, BodyId = isFemale ? "HumanFemale" : "HumanMale", HomePlace = district, SeedSource = "survivor", PersonId = 1000 + index, NpcKey = $"p:{1000 + index}" };
            var fallback = NpcProfileGenerator.Generate(in fb, _namePools);
            fallback.LastName = $"{fallback.LastName}-{index + 1}";
            usedNames.Add($"{fallback.FirstName} {fallback.LastName}");
            return fallback;
        }

        private Vector3 ResolveDistrictAnchor(int index, IReadOnlyList<WorldSimBuildingMeta> buildings, Vector2 center)
        {
            float x, z;
            if (buildings != null && buildings.Count >= RosterCount)
            {
                var b = buildings[(index * (buildings.Count / RosterCount)) % buildings.Count];
                x = b.X + 4f; z = b.Z + 4f;
            }
            else
            {
                var ang = (index / (float)RosterCount) * Mathf.Tau;
                var r = 28f + (index % 4) * 24f;
                x = center.X + MathF.Cos(ang) * r; z = center.Y + MathF.Sin(ang) * r;
            }
            return new Vector3(x, _host?.WorldScene?.Terrain?.Sample(x, z) ?? 0f, z);
        }

        private CrowdTalkTopic DetectActiveTopic()
        {
            if (_host?.CurrentWeather == WeatherPreset.Storm) return CrowdTalkTopic.StormWeather;
            if ((_host?.OutbreakHeatmap?.SurgeCount ?? 0) > 0) return CrowdTalkTopic.OutbreakSurge;
            if ((_host?.FactionsWanted?.WantedState?.WantedLevel ?? 0) > 0) return CrowdTalkTopic.WantedBounty;
            if (_host?.UtilitiesSystem?.Grid?.PowerGridActive == false) return CrowdTalkTopic.PowerShutoff;
            return CrowdTalkTopic.Ambient;
        }

        private static string ComposeCrowdTalkLine(ProceduralNpcRecord npc, CrowdTalkTopic topic) => topic switch
        {
            CrowdTalkTopic.StormWeather => $"Storm's rolling over {npc.AssignedDistrict} — dampens gunshots, ruins visibility.",
            CrowdTalkTopic.OutbreakSurge => $"Did you hear that surge near {npc.AssignedDistrict}? Infected are moving in packs!",
            CrowdTalkTopic.WantedBounty => $"Police patrols are sweeping {npc.AssignedDistrict} for a bounty target.",
            CrowdTalkTopic.PowerShutoff => $"Grid just died across {npc.AssignedDistrict}. Keep generators fueled or the food spoils.",
            _ => $"Been working as a {npc.Occupation} in {npc.AssignedDistrict} — staying {npc.Traits[0]} keeps you breathing."
        };

        private static string BuildContextualRumor(ProceduralNpcRecord npc, SocialCheckKind kind) => kind switch
        {
            SocialCheckKind.Barter => $"Agreed to {npc.TradeDiscountPct}% trade discount at {npc.AssignedDistrict}.",
            SocialCheckKind.MedHelp => $"Shared clean triage cache coordinates in {npc.AssignedDistrict}.",
            SocialCheckKind.Intimidation => $"Reluctantly disclosed patrol blind spots around {npc.AssignedDistrict}.",
            _ => $"Tip: supply drops and salvage trucks pass near {npc.AssignedDistrict} before dusk."
        };

        private static int ComputeDispositionDelta(SocialCheckKind kind, SocialOutcome outcome) => (kind, outcome) switch
        {
            (SocialCheckKind.Intimidation, SocialOutcome.CritFail) => -30,
            (SocialCheckKind.Intimidation, SocialOutcome.Fail) => -16,
            (SocialCheckKind.Intimidation, _) => -4,
            (_, SocialOutcome.CritSuccess) => 22,
            (_, SocialOutcome.Success) => 12,
            (_, SocialOutcome.Fail) => -6,
            _ => -18
        };

        private void BuildTier1OptionDefinitions()
        {
            _options[SocialCheckKind.Persuasion] = MakeOption(SocialOptionId.Info, "Persuade", SocialSkillId.Leadership, 42, 12, 6, -4, -14);
            _options[SocialCheckKind.Intimidation] = MakeOption(SocialOptionId.Threaten, "Intimidate", SocialSkillId.Intimidation, 36, -4, -8, -14, -28);
            _options[SocialCheckKind.Barter] = MakeOption(SocialOptionId.Trade, "Barter", SocialSkillId.Negotiation, 40, 10, 5, -4, -12);
            _options[SocialCheckKind.MedHelp] = MakeOption(SocialOptionId.Greet, "Med-Help", SocialSkillId.Charm, 48, 16, 10, -2, -8);
        }

        private static SocialOptionDefinition MakeOption(SocialOptionId id, string label, SocialSkillId skill, int baseChance, int critTrust, int okTrust, int failTrust, int critFailTrust) =>
            new()
            {
                Id = id, Label = label, BaseChance = baseChance, TrustWeight = 0.25f, MoodWeight = 0.10f,
                Skills = new[] { new SocialSkillWeight { Skill = skill, Weight = 0.55f } },
                Consequences = new[]
                {
                    new SocialConsequence { StateDeltas = new[] { new SocialStateDelta { Field = SocialStateField.Trust, Delta = critTrust } } },
                    new SocialConsequence { StateDeltas = new[] { new SocialStateDelta { Field = SocialStateField.Trust, Delta = okTrust } } },
                    new SocialConsequence { StateDeltas = new[] { new SocialStateDelta { Field = SocialStateField.Trust, Delta = failTrust } } },
                    new SocialConsequence { StateDeltas = new[] { new SocialStateDelta { Field = SocialStateField.Trust, Delta = critFailTrust } } }
                }
            };
    }
}

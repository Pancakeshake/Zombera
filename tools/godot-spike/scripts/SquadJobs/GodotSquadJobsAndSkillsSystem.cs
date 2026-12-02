// GodotSquadJobsAndSkillsSystem.cs — Milestone G45. Autonomous [F7] squad-job scheduler +
// Kenshi learn-by-doing skills/perks. Pure logic, headless-safe: it owns an internal camp model
// (generator fuel, mature crops, wounded, loot) that Tick advances, so it runs with no scene.
// shortcut: camp state is self-contained, not read live from UtilitiesSystem; wire live reads when
// the F7 UI lands. Lives in its own SquadJobs/ folder so it never touches ZomberaMain.cs.
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed record SquadJobsSelfTestResult(bool Ok, bool AutonomousExecOk, bool SkillLevelUpOk,
        int PerksUnlocked, bool SaveOk, int JobTypes)
    {
        public string FormatSmokeLine() =>
            $"[SquadJobs] SelfTest={(Ok ? "PASS" : "FAIL")} JobTypes={JobTypes} " +
            $"AutonomousExecOk={AutonomousExecOk} SkillLevelUpOk={SkillLevelUpOk} " +
            $"PerksUnlocked={PerksUnlocked} SaveOk={SaveOk}";
    }

    public sealed class GodotSquadJobsAndSkillsSystem
    {
        private sealed class Member
        {
            public readonly Dictionary<SquadJobType, int> Priority = new();   // 0=off,1=highest..4
            public readonly Dictionary<SquadSkill, float> Xp = new();
            public readonly HashSet<SquadPerk> Perks = new();
            public readonly int[] DraftLevels = new int[15];
            public readonly int[] DraftInspirations = new int[15];
            public readonly float[] DraftExtraXp = new float[15];
            public string DraftSignature = "";
            public SquadJobType? Active;
            public float Progress;
        }

        private static readonly SquadSkill?[] DraftSkillToSquadSkill =
        {
            SquadSkill.Athletics,   // 0 Strength
            SquadSkill.Scavenging,  // 1 Perception
            SquadSkill.Athletics,   // 2 Agility
            SquadSkill.Athletics,   // 3 Endurance
            SquadSkill.Firearms,    // 4 Firearms
            SquadSkill.Melee,       // 5 Melee
            SquadSkill.Stealth,     // 6 Stealth
            SquadSkill.Medical,     // 7 Medical
            SquadSkill.Crafting,    // 8 Crafting
            SquadSkill.Crafting,    // 9 Construction
            SquadSkill.Farming,     // 10 Farming
            SquadSkill.Farming,     // 11 Cooking
            SquadSkill.Mechanics,   // 12 Mechanics
            SquadSkill.Mechanics,   // 13 Electronics
            SquadSkill.Leadership   // 14 Riding / Field Command
        };

        private sealed class CampState { public float Fuel = 1f; public int Crops; public int Wounded; public int Loot; }

        // JSON snapshot DTOs.
        private sealed record MemberDto(Dictionary<string, float> Xp, List<string> Perks);
        private sealed record Snapshot(Dictionary<string, MemberDto> Members, float Fuel, int Crops, int Wounded, int Loot);

        private readonly Dictionary<string, Member> _members = new();
        private readonly CampState _camp = new();
        private ZomberaMain _host;
        private int _completions;

        public int CompletedJobs => _completions;
        public int MemberCount => _members.Count;

        public void Initialize(ZomberaMain host) => _host = host;

        public void AddMember(string unitId)
        {
            if (_members.ContainsKey(unitId)) return;
            var m = new Member();
            foreach (SquadJobType j in System.Enum.GetValues(typeof(SquadJobType))) m.Priority[j] = 2; // default normal
            for (var i = 0; i < m.DraftLevels.Length; i++) m.DraftLevels[i] = 1;
            _members[unitId] = m;
        }

        // Seeds a survivor's 15 starting skills + passion multipliers from GodotSurvivorDraft (idempotent per draft signature)
        // so F1 Squad Dossier and F7 Kenshi bars stay synced and never collapse to flat Lv 15.0 defaults.
        public void SeedMemberFromDraft(string unitId, GodotSurvivorDraft draft)
        {
            if (string.IsNullOrWhiteSpace(unitId) || draft == null) return;
            AddMember(unitId);
            var m = _members[unitId];
            var sig = BuildDraftSkillSignature(draft);
            var wasSeeded = !string.IsNullOrEmpty(m.DraftSignature);
            if (m.DraftSignature == sig) return;
            m.DraftSignature = sig;

            for (var i = 0; i < m.DraftLevels.Length; i++)
            {
                var lvl = draft.SkillLevels != null && i < draft.SkillLevels.Length ? Mathf.Clamp(draft.SkillLevels[i], 1, 20) : 1;
                var insp = draft.SkillInspirations != null && i < draft.SkillInspirations.Length ? Mathf.Clamp(draft.SkillInspirations[i], 0, 2) : 0;
                m.DraftLevels[i] = lvl;
                m.DraftInspirations[i] = insp;
                if (!wasSeeded) m.DraftExtraXp[i] = 0f;
                var mapped = DraftSkillToSquadSkill[i];
                if (!mapped.HasValue) continue;
                var floorXp = SquadJobsCatalog.CumulativeXpForLevel(lvl);
                if (m.Xp.GetValueOrDefault(mapped.Value) < floorXp) m.Xp[mapped.Value] = floorXp;
            }
        }

        public void GetMemberSkillReadout(
            string unitId, int skillIndex, out int level, out float earnedXp, out float progress01, out int inspiration)
        {
            level = 1; earnedXp = 0f; progress01 = 0f; inspiration = 0;
            if (skillIndex < 0 || skillIndex >= 15 || !_members.TryGetValue(unitId, out var m)) return;
            var baseLvl = Mathf.Clamp(m.DraftLevels[skillIndex], 1, SquadJobsCatalog.MaxLevel);
            inspiration = Mathf.Clamp(m.DraftInspirations[skillIndex], 0, 2);
            var baseXp = SquadJobsCatalog.CumulativeXpForLevel(baseLvl);
            var liveGain = Mathf.Max(0f, m.DraftExtraXp[skillIndex]);
            var totalXp = baseXp + liveGain;
            level = SquadJobsCatalog.LevelForXp(totalXp);
            earnedXp = liveGain;
            if (level >= SquadJobsCatalog.MaxLevel) { progress01 = 1f; return; }
            var curFloor = SquadJobsCatalog.CumulativeXpForLevel(level);
            var nextFloor = SquadJobsCatalog.CumulativeXpForLevel(level + 1);
            progress01 = nextFloor > curFloor ? Mathf.Clamp((totalXp - curFloor) / (nextFloor - curFloor), 0f, 1f) : 0f;
        }

        private static string BuildDraftSkillSignature(GodotSurvivorDraft d)
        {
            var h = 17;
            h = h * 31 + (d.Name?.GetHashCode(System.StringComparison.Ordinal) ?? 0);
            h = h * 31 + (d.Role?.GetHashCode(System.StringComparison.Ordinal) ?? 0);
            if (d.SkillLevels != null) for (var i = 0; i < d.SkillLevels.Length; i++) h = h * 31 + d.SkillLevels[i];
            if (d.SkillInspirations != null) for (var i = 0; i < d.SkillInspirations.Length; i++) h = h * 31 + d.SkillInspirations[i];
            return h.ToString();
        }

        public void SetPriority(string unitId, SquadJobType job, int priority)
        {
            if (_members.TryGetValue(unitId, out var m)) m.Priority[job] = Mathf.Clamp(priority, 0, 4);
        }

        public void SetCamp(float fuel, int crops, int wounded, int loot)
        {
            _camp.Fuel = Mathf.Clamp(fuel, 0f, 1f); _camp.Crops = crops; _camp.Wounded = wounded; _camp.Loot = loot;
        }

        private bool JobAvailable(SquadJobType job) => job switch
        {
            SquadJobType.RefuelGenerator => _camp.Fuel < 0.35f,
            SquadJobType.FarmCrops => _camp.Crops > 0,
            SquadJobType.HealWounded => _camp.Wounded > 0,
            SquadJobType.HaulLoot => _camp.Loot > 0,
            _ => true, // GuardGate / ChopWood / CraftAmmo are always-on fallbacks
        };

        // Highest-priority available job for a member (1=highest, 0=disabled). Null if all disabled.
        private SquadJobType? SelectJob(Member m)
        {
            SquadJobType? best = null; int bestPr = int.MaxValue;
            foreach (SquadJobType j in System.Enum.GetValues(typeof(SquadJobType)))
            {
                int pr = m.Priority[j];
                if (pr <= 0 || !JobAvailable(j)) continue;
                if (pr < bestPr || (pr == bestPr && best == null)) { bestPr = pr; best = j; }
            }
            return best;
        }

        public int Level(string unitId, SquadSkill skill) =>
            _members.TryGetValue(unitId, out var m) ? SquadJobsCatalog.LevelForXp(m.Xp.GetValueOrDefault(skill)) : 1;

        public float GetSkillXp(string unitId, SquadSkill skill) =>
            _members.TryGetValue(unitId, out var m) ? m.Xp.GetValueOrDefault(skill) : 0f;

        public float GetSkillLevelProgress01(string unitId, SquadSkill skill)
        {
            float xp = GetSkillXp(unitId, skill);
            int lvl = SquadJobsCatalog.LevelForXp(xp);
            if (lvl >= SquadJobsCatalog.MaxLevel) return 1f;
            float curFloor = SquadJobsCatalog.CumulativeXpForLevel(lvl);
            float nextFloor = SquadJobsCatalog.CumulativeXpForLevel(lvl + 1);
            return nextFloor > curFloor ? Mathf.Clamp((xp - curFloor) / (nextFloor - curFloor), 0f, 1f) : 0f;
        }

        public int GetPriority(string unitId, SquadJobType job) =>
            _members.TryGetValue(unitId, out var m) && m.Priority.TryGetValue(job, out var pr) ? pr : 0;

        public SquadJobType? GetActiveJob(string unitId) =>
            _members.TryGetValue(unitId, out var m) ? m.Active : null;

        public float GetActiveJobProgress01(string unitId)
        {
            if (!_members.TryGetValue(unitId, out var m) || !m.Active.HasValue) return 0f;
            float cost = SquadJobsCatalog.JobWorkCost(m.Active.Value);
            return cost > 0.01f ? Mathf.Clamp(m.Progress / cost, 0f, 1f) : 0f;
        }

        public float GetSkillMultiplier(string unitId, SquadSkill skill) =>
            SquadJobsCatalog.SkillMultiplier(Level(unitId, skill));

        public IReadOnlyCollection<SquadPerk> Perks(string unitId) =>
            _members.TryGetValue(unitId, out var m) ? m.Perks : System.Array.Empty<SquadPerk>();

        // Real learn-by-doing: award XP (scaled by passion multiplier), roll level, unlock milestone perks.
        public void AwardSkillXp(string unitId, SquadSkill skill, float amount)
        {
            if (amount <= 0f || !_members.TryGetValue(unitId, out var m)) return;
            var passionMult = ResolvePassionMultiplier(m, skill);
            var scaled = amount * passionMult;
            int oldLevel = SquadJobsCatalog.LevelForXp(m.Xp.GetValueOrDefault(skill));
            float xp = m.Xp.GetValueOrDefault(skill) + scaled;
            m.Xp[skill] = xp;
            for (var i = 0; i < DraftSkillToSquadSkill.Length; i++)
                if (DraftSkillToSquadSkill[i] == skill) m.DraftExtraXp[i] += scaled;
            int newLevel = SquadJobsCatalog.LevelForXp(xp);
            if (newLevel > oldLevel)
            {
                var perk = SquadJobsCatalog.PerkFor(skill, newLevel, oldLevel);
                if (perk.HasValue) m.Perks.Add(perk.Value);
            }
        }

        private static float ResolvePassionMultiplier(Member m, SquadSkill skill)
        {
            var maxInsp = 0;
            for (var i = 0; i < DraftSkillToSquadSkill.Length; i++)
                if (DraftSkillToSquadSkill[i] == skill && m.DraftInspirations[i] > maxInsp) maxInsp = m.DraftInspirations[i];
            return maxInsp >= 2 ? 2.25f : (maxInsp == 1 ? 1.5f : 1.0f);
        }

        private void CompleteJob(string unitId, SquadJobType job)
        {
            _completions++;
            switch (job) // apply the camp effect
            {
                case SquadJobType.RefuelGenerator: _camp.Fuel = 1f; break;
                case SquadJobType.FarmCrops: if (_camp.Crops > 0) _camp.Crops--; break;
                case SquadJobType.HealWounded: if (_camp.Wounded > 0) _camp.Wounded--; break;
                case SquadJobType.HaulLoot: if (_camp.Loot > 0) _camp.Loot--; break;
            }
            // Learn-by-doing: completing a job trains its skill, scaled a touch by current mastery.
            var skill = SquadJobsCatalog.JobSkill[job];
            AwardSkillXp(unitId, skill, 12f * GetSkillMultiplier(unitId, skill));
        }

        public void Tick(float dt)
        {
            if (dt <= 0f) return;
            _camp.Fuel = Mathf.Max(0f, _camp.Fuel - 0.01f * dt); // generator burns down over time
            foreach (var (id, m) in _members)
            {
                var job = SelectJob(m);
                if (job != m.Active) { m.Active = job; m.Progress = 0f; }
                if (job == null) continue;
                var skill = SquadJobsCatalog.JobSkill[job.Value];
                m.Progress += dt * GetSkillMultiplier(id, skill); // faster as the worker improves
                if (m.Progress >= SquadJobsCatalog.JobWorkCost(job.Value))
                {
                    m.Progress = 0f;
                    CompleteJob(id, job.Value);
                }
            }
        }

        public string SaveSnapshot()
        {
            var dto = new Snapshot(new Dictionary<string, MemberDto>(), _camp.Fuel, _camp.Crops, _camp.Wounded, _camp.Loot);
            foreach (var (id, m) in _members)
            {
                var xp = new Dictionary<string, float>();
                foreach (var (s, v) in m.Xp) xp[s.ToString()] = v;
                var perks = new List<string>();
                foreach (var p in m.Perks) perks.Add(p.ToString());
                dto.Members[id] = new MemberDto(xp, perks);
            }
            return JsonSerializer.Serialize(dto);
        }

        public void RestoreSnapshot(string json)
        {
            var dto = JsonSerializer.Deserialize<Snapshot>(json);
            if (dto == null) return;
            _camp.Fuel = dto.Fuel; _camp.Crops = dto.Crops; _camp.Wounded = dto.Wounded; _camp.Loot = dto.Loot;
            foreach (var (id, md) in dto.Members)
            {
                AddMember(id);
                var m = _members[id];
                m.Xp.Clear(); m.Perks.Clear();
                foreach (var (sName, v) in md.Xp)
                    if (System.Enum.TryParse<SquadSkill>(sName, out var s)) m.Xp[s] = v;
                foreach (var pName in md.Perks)
                    if (System.Enum.TryParse<SquadPerk>(pName, out var p)) m.Perks.Add(p);
            }
        }

        public SquadJobsSelfTestResult RunHeadlessSelfTest()
        {
            var sim = new GodotSquadJobsAndSkillsSystem();
            sim.AddMember("mech"); sim.AddMember("medic"); sim.AddMember("farmer"); sim.AddMember("scav");
            // Each member favours one job (priority 1) so we exercise >= 4 distinct job types.
            sim.SetPriority("mech", SquadJobType.RefuelGenerator, 1);
            sim.SetPriority("medic", SquadJobType.HealWounded, 1);
            sim.SetPriority("farmer", SquadJobType.FarmCrops, 1);
            sim.SetPriority("scav", SquadJobType.HaulLoot, 1);
            sim.SetCamp(fuel: 0.2f, crops: 20, wounded: 20, loot: 20);

            var seen = new HashSet<SquadJobType>();
            for (int i = 0; i < 400; i++)
            {
                int before = sim._completions;
                var activeBefore = new Dictionary<string, SquadJobType?>();
                foreach (var (id, m) in sim._members) activeBefore[id] = sim.SelectJob(m);
                sim.Tick(1f);
                if (sim._completions > before)
                    foreach (var (_, j) in activeBefore) if (j.HasValue) seen.Add(j.Value);
                sim.SetCamp(0.2f, 20, 20, 20); // keep conditions live so every job type stays available
            }
            // 1) autonomous execution across >= 4 job types
            bool autonomousExecOk = sim._completions > 0 && seen.Count >= 4;

            // 2) learn-by-doing level-up across a UnitStatCatalog skill
            sim.AddMember("trainee");
            int startLevel = sim.Level("trainee", SquadSkill.Leadership);
            sim.AwardSkillXp("trainee", SquadSkill.Leadership, 5000f);
            bool skillLevelUpOk = sim.Level("trainee", SquadSkill.Leadership) > startLevel;

            // 3) perk unlock at the milestone threshold
            sim.AwardSkillXp("trainee", SquadSkill.Athletics, 100000f); // past Lv20 -> Parkour
            bool perkOk = sim.Perks("trainee").Contains(SquadPerk.Parkour);
            int perksUnlocked = 0;
            foreach (var (_, m) in sim._members) perksUnlocked += m.Perks.Count;

            // 4) snapshot round-trip
            string json = sim.SaveSnapshot();
            var restored = new GodotSquadJobsAndSkillsSystem();
            restored.RestoreSnapshot(json);
            bool saveOk = restored.Level("trainee", SquadSkill.Athletics) == sim.Level("trainee", SquadSkill.Athletics)
                && restored.Perks("trainee").Contains(SquadPerk.Parkour)
                && restored.SaveSnapshot() == json;

            int jobTypes = System.Enum.GetValues(typeof(SquadJobType)).Length;
            bool ok = autonomousExecOk && skillLevelUpOk && perkOk && saveOk && jobTypes == 7;
            return new SquadJobsSelfTestResult(ok, autonomousExecOk, skillLevelUpOk, perksUnlocked, saveOk, jobTypes);
        }
    }
}

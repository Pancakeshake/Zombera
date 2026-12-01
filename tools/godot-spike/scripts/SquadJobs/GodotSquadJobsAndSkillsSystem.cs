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
            public SquadJobType? Active;
            public float Progress;
        }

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
            _members[unitId] = m;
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

        // Real learn-by-doing: award XP, roll level, unlock milestone perks.
        public void AwardSkillXp(string unitId, SquadSkill skill, float amount)
        {
            if (amount <= 0f || !_members.TryGetValue(unitId, out var m)) return;
            int oldLevel = SquadJobsCatalog.LevelForXp(m.Xp.GetValueOrDefault(skill));
            float xp = m.Xp.GetValueOrDefault(skill) + amount;
            m.Xp[skill] = xp;
            int newLevel = SquadJobsCatalog.LevelForXp(xp);
            if (newLevel > oldLevel)
            {
                var perk = SquadJobsCatalog.PerkFor(skill, newLevel, oldLevel);
                if (perk.HasValue) m.Perks.Add(perk.Value);
            }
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

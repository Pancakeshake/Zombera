// Scope: F5 roaming harness tick: duty cycles, data movement along routes, far encounters and the save (roaming groups design §2, §5).
using System;
using System.Collections.Generic;
using System.Linq;
using Zombera.Factions;

namespace Zombera.OfflineFactionSites
{
    sealed class RoamingSim
    {
        public const float TickSeconds = 60f;
        public const long TicksPerDay = (long)(86400f / TickSeconds);

        readonly RoamingRoutes _routes;
        readonly IReadOnlyDictionary<int, float> _strength;
        readonly int _seed;
        bool[] _fought;

        public readonly List<RoamingGroup> Groups;
        public readonly Dictionary<string, int> Dead = new();
        public readonly Dictionary<string, int> Turned = new();
        public long Tick;
        public int Fights;
        public ulong Fingerprint = 1469598103934665603UL;
        public Action<RoamingGroup, int, bool> Died;
        public Action<RoamingGroup, RoamingGroup> Fought;

        public RoamingSim(List<RoamingGroup> groups, RoamingRoutes routes, IReadOnlyDictionary<int, float> strength, int seed)
        {
            Groups = groups;
            _routes = routes;
            _strength = strength;
            _seed = seed;
            _fought = new bool[groups.Count];
            foreach (var g in groups) g.Route = routes.ForShift(g);
        }

        public float Strength(RoamingGroup g)
        {
            float s = 0f;
            foreach (int id in g.Alive) s += _strength[id];
            return s;
        }

        public void Step()
        {
            Tick++;
            foreach (var g in Groups) Move(g);
            Encounters();
            if (Tick % TicksPerDay == 0) Fingerprint = Mix(Fingerprint, DayHash());
        }

        void Move(RoamingGroup g)
        {
            switch (g.State)
            {
                case GroupState.AtHome: AtHome(g); break;
                case GroupState.OutOnRoute: Out(g); break;
                case GroupState.Returning: Return(g); break;
            }
        }

        void AtHome(RoamingGroup g)
        {
            g.Clock += TickSeconds;
            if (g.Clock < g.DutyOffHours * 3600f) return;
            g.Shift++;
            g.Route = _routes.ForShift(g);
            g.Clock = 0f;
            if (g.Route.Count < 3) return; // no route this shift: stay home and try the next one
            g.State = GroupState.OutOnRoute;
            g.Progress = 0f;
            g.Dwelt = false;
        }

        void Out(RoamingGroup g)
        {
            g.Clock += TickSeconds;
            if (g.DwellLeft > 0f)
            {
                g.DwellLeft -= TickSeconds;
                return;
            }
            var r = g.Route;
            float before = g.Progress;
            g.Progress += SpeedOf(g) * TickSeconds;
            if (!g.Dwelt && r.DwellPoint >= 0 && before < r.DwellMetres && g.Progress >= r.DwellMetres)
            {
                g.Progress = r.DwellMetres;
                g.DwellLeft = r.DwellSeconds;
                g.Dwelt = true;
            }
            if (g.Progress >= r.Length)
            {
                if (g.Shape == RouteShape.Shuttle)
                {
                    GoHome(g);
                    return;
                }
                Wrap(g);
            }
            if (g.Shape != RouteShape.Shuttle && g.Clock >= g.DutyOnHours * 3600f) g.State = GroupState.Returning;
            Place(g);
        }

        void Wrap(RoamingGroup g)
        {
            g.Progress -= g.Route.Length;
            if (g.Shape != RouteShape.Wander) return;
            g.Shift++; // a wander picks a fresh seeded loop each lap
            g.Route = _routes.ForShift(g);
            g.Progress = Math.Min(g.Progress, g.Route.Length);
        }

        void Return(RoamingGroup g)
        {
            float total = g.Route.Length;
            float step = SpeedOf(g) * TickSeconds;
            g.Progress = g.Progress > total * 0.5f ? Math.Min(total, g.Progress + step) : Math.Max(0f, g.Progress - step);
            if (g.Progress <= 0f || g.Progress >= total)
            {
                GoHome(g);
                return;
            }
            Place(g);
        }

        static float SpeedOf(RoamingGroup g) => RoamingFaults.Is("stuck") && g.Id == 1 ? 0f : g.Speed;

        static void GoHome(RoamingGroup g)
        {
            g.State = GroupState.AtHome;
            g.Clock = g.Progress = g.DwellLeft = 0f;
            g.X = g.HomeX;
            g.Z = g.HomeZ;
        }

        static void Place(RoamingGroup g) => g.Route.At(g.Progress, out g.X, out g.Z);

        void Encounters()
        {
            Array.Clear(_fought, 0, _fought.Length);
            for (int i = 0; i < Groups.Count; i++)
            {
                if (_fought[i] || !Groups[i].Active) continue;
                for (int j = i + 1; j < Groups.Count; j++)
                {
                    if (!TryFight(i, j)) continue;
                    _fought[i] = _fought[j] = true;
                    break;
                }
            }
        }

        bool TryFight(int i, int j)
        {
            RoamingGroup a = Groups[i], b = Groups[j];
            if (_fought[j] || !b.Active) return false;
            if (RoamingRoute.Dist(a.X, a.Z, b.X, b.Z) > RoamingEncounterRules.DetectionMetres) return false;
            var relation = RoamingFaults.Is("relation") ? FactionRelation.Hostile : FactionRelations.Get(a.FactionId, b.FactionId);
            float sa = Strength(a), sb = Strength(b);
            if (!RoamingEncounterRules.Engages(relation, sa, sb)) return false;
            ulong seed = Mix(Mix(Mix((ulong)(uint)_seed, (ulong)Tick), (ulong)(uint)a.Id), (ulong)(uint)b.Id);
            if (RoamingFaults.Is("nondeterministic")) seed ^= (ulong)++RoamingFaults.Noise; // planted: state shared across runs
            var o = RoamingEncounterRules.Resolve(sa, sb, a.Alive.Count, b.Alive.Count, seed);
            Kill(a, o.LossesA, seed ^ 0xA5A5UL, b.FactionId == FactionIds.ZombieHorde);
            Kill(b, o.LossesB, seed ^ 0x5A5AUL, a.FactionId == FactionIds.ZombieHorde);
            Fights++;
            Fought?.Invoke(a, b);
            return true;
        }

        void Kill(RoamingGroup g, int count, ulong seed, bool byHorde)
        {
            bool turned = byHorde && g.FactionId != FactionIds.ZombieHorde;
            var book = turned ? Turned : Dead;
            for (int k = 0; k < count && g.Alive.Count > 0; k++)
            {
                int at = (int)(RoamingEncounterRules.Next(ref seed) % (ulong)g.Alive.Count);
                int id = g.Alive[at];
                g.Alive.RemoveAt(at);
                book[g.FactionId] = book.GetValueOrDefault(g.FactionId) + 1;
                Died?.Invoke(g, id, turned);
                if (RoamingFaults.Is("resurrect") && k == 0) g.Alive.Add(id); // planted: a dead member comes back
            }
            if (g.Alive.Count == 0) g.State = GroupState.Destroyed;
        }

        ulong DayHash()
        {
            ulong h = (ulong)Fights;
            foreach (var g in Groups)
            {
                h = Mix(h, (ulong)(uint)g.Id ^ (ulong)g.State << 32);
                h = Mix(h, (ulong)BitConverter.SingleToInt32Bits(g.X) ^ (ulong)(uint)BitConverter.SingleToInt32Bits(g.Z) << 32);
                h = Mix(h, (ulong)(uint)g.Alive.Count ^ (ulong)(uint)BitConverter.SingleToInt32Bits(g.Progress) << 32);
            }
            return h;
        }

        static ulong Mix(ulong h, ulong v)
        {
            ulong s = h ^ v;
            return RoamingEncounterRules.Next(ref s);
        }

        public SimSave Save() => new SimSave
        {
            Tick = Tick,
            Fights = Fights,
            Fingerprint = Fingerprint,
            Dead = new Dictionary<string, int>(Dead),
            Turned = new Dictionary<string, int>(Turned),
            Groups = Groups.Select(g => new GroupSave
            {
                Id = g.Id, State = g.State, Progress = g.Progress, DwellLeft = g.DwellLeft, X = g.X, Z = g.Z,
                Shift = g.Shift, Dwelt = g.Dwelt, Alive = g.Alive.ToArray(),
                Clock = RoamingFaults.Is("save-drop") ? 0f : g.Clock, // planted: the duty clock is not saved
            }).ToArray(),
        };

        public void Load(SimSave save)
        {
            Tick = save.Tick;
            Fights = save.Fights;
            Fingerprint = save.Fingerprint;
            foreach (var kv in save.Dead) Dead[kv.Key] = kv.Value;
            foreach (var kv in save.Turned) Turned[kv.Key] = kv.Value;
            var byId = Groups.ToDictionary(g => g.Id);
            foreach (var s in save.Groups) Apply(byId[s.Id], s);
        }

        void Apply(RoamingGroup g, GroupSave s)
        {
            g.State = s.State;
            g.Progress = s.Progress;
            g.Clock = s.Clock;
            g.DwellLeft = s.DwellLeft;
            g.X = s.X;
            g.Z = s.Z;
            g.Shift = s.Shift;
            g.Dwelt = s.Dwelt;
            g.Alive.Clear();
            g.Alive.AddRange(s.Alive);
            g.Route = _routes.ForShift(g);
        }
    }
}

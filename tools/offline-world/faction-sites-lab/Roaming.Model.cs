// Scope: F5 roaming harness data: routes, group records and the save snapshot (roaming groups design §2). Lab-only.
using System;
using System.Collections.Generic;

namespace Zombera.OfflineFactionSites
{
    enum RouteShape { Loop, Shuttle, Wander }

    enum GroupState { AtHome, OutOnRoute, Returning, Destroyed }

    /// <summary>A closed path in data: point 0 and the last point are the group's home.</summary>
    sealed class RoamingRoute
    {
        public readonly List<float> X = new();
        public readonly List<float> Z = new();
        public int DwellPoint = -1;
        public float DwellSeconds;
        float[] _cum = Array.Empty<float>();

        public float Length => _cum.Length == 0 ? 0f : _cum[_cum.Length - 1];
        public float DwellMetres => DwellPoint < 0 ? -1f : _cum[DwellPoint];
        public int Count => X.Count;

        public void Add(float x, float z)
        {
            X.Add(x);
            Z.Add(z);
        }

        public RoamingRoute Close()
        {
            _cum = new float[X.Count];
            for (int i = 1; i < X.Count; i++)
                _cum[i] = _cum[i - 1] + Dist(X[i - 1], Z[i - 1], X[i], Z[i]);
            return this;
        }

        public void At(float metres, out float x, out float z)
        {
            int i = 1;
            while (i < _cum.Length - 1 && _cum[i] < metres) i++;
            float span = _cum[i] - _cum[i - 1];
            float t = span <= 0f ? 0f : Math.Clamp((metres - _cum[i - 1]) / span, 0f, 1f);
            x = X[i - 1] + t * (X[i] - X[i - 1]);
            z = Z[i - 1] + t * (Z[i] - Z[i - 1]);
        }

        public static float Dist(float ax, float az, float bx, float bz) =>
            MathF.Sqrt((ax - bx) * (ax - bx) + (az - bz) * (az - bz));
    }

    /// <summary>One roaming group (design §2 RoamingGroupRecord) plus its route spec. Hordes use the same shape.</summary>
    sealed class RoamingGroup
    {
        public int Id;
        public string Kind;
        public string FactionId;
        public ulong HomeSiteId;
        public float HomeX, HomeZ;
        public RouteShape Shape;
        public float Radius, Speed, DutyOnHours, DutyOffHours;
        public int Waypoints;
        public bool Roads;
        public readonly List<(float X, float Z)> Stops = new();
        public readonly List<int> Alive = new();
        public RoamingRoute Route;

        public GroupState State;
        public float Progress, Clock, DwellLeft, X, Z;
        public int Shift;
        public bool Dwelt;

        public bool Active => State == GroupState.OutOnRoute || State == GroupState.Returning;
    }

    sealed class GroupSave
    {
        public int Id;
        public GroupState State;
        public float Progress, Clock, DwellLeft, X, Z;
        public int Shift;
        public bool Dwelt;
        public int[] Alive;
    }

    sealed class SimSave
    {
        public long Tick;
        public int Fights;
        public ulong Fingerprint;
        public GroupSave[] Groups;
        public Dictionary<string, int> Dead;
        public Dictionary<string, int> Turned;
    }

    /// <summary>Planted faults for the negative controls (--fault name). Empty means none.</summary>
    static class RoamingFaults
    {
        public static string Name = "";
        public static long Noise;
        public static bool Is(string name) => string.Equals(Name, name, StringComparison.Ordinal);
    }
}

// HordeStubs.cs - the lab-only surface HordeManager needs to compile. Region and SurvivorManager
// pull in AI, Systems and runtime controllers, so only the members HordeManager touches are here.
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.Simulation;

namespace Zombera.World.Regions
{
    public sealed class Region
    {
        public string regionId;
        public Bounds bounds;
        public int zombiePopulation;
        public float dangerLevel;
        public List<ZombieHorde> zombieHordes = new();
        public Vector3 Center => bounds.center;
    }
}

namespace Zombera.World.Simulation
{
    public sealed class SurvivorManager
    {
        public bool TryResolveHordeEncounter(ZombieHorde horde, out string summary)
        {
            summary = null;
            return false;
        }
    }
}

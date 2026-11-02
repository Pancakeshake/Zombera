using System.Collections.Generic;
using UnityEngine;
using Zombera.World.Traffic;

namespace Zombera.World.Crowd
{
    // Read-only feed for the traffic simulation: active civilians as (position, horizontal velocity).
    // Nobody is excluded for being held or paused, so a civilian standing in a lane still stops cars;
    // detached civilians have already left CrowdSimulation.Civilians and seated ones are not civilians.
    public sealed partial class CivilianCrowdSystem
    {
        /// <summary>Appends every active civilian to <paramref name="people" />; false when none exist.</summary>
        public bool TryFillTrafficPeople(List<TrafficPerson> people)
        {
            if (people == null || _simulation == null) return false;

            var civilians = _simulation.Civilians;
            var added = 0;
            for (var i = 0; i < civilians.Count; i++)
            {
                var civilian = civilians[i];
                var radians = civilian.HeadingDegrees * Mathf.Deg2Rad;
                var speed = Mathf.Max(0f, civilian.SpeedMetersPerSecond);
                var velocity = new Vector3(Mathf.Sin(radians) * speed, 0f, Mathf.Cos(radians) * speed);
                people.Add(new TrafficPerson(civilian.Position, velocity));
                added++;
            }

            return added > 0;
        }
    }
}

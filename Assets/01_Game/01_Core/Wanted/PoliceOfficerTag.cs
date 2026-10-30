// Marker the police officer spawner (w3b) puts on an officer Unit. The wanted adapter asks for this tag to
// upgrade Assault/Murder to AssaultPolice/KillPolice; w3a spawns no officers, so nothing sets it yet.
using UnityEngine;
using Zombera.Characters;

namespace Zombera.Wanted.Host
{
    [DisallowMultipleComponent]
    public sealed class PoliceOfficerTag : MonoBehaviour
    {
        [Tooltip("Station house id this officer answers to; informational until the dispatch service lands.")]
        [SerializeField] private string stationHouseId;

        public string StationHouseId => stationHouseId;

        /// <summary>
        ///     The one officer test the squad, recruit, save and roster hosts share. TryGetComponent does not
        ///     allocate for a missing component in the Editor, which plain GetComponent does.
        /// </summary>
        public static bool IsOfficer(Unit unit)
        {
            return unit != null && unit.TryGetComponent<PoliceOfficerTag>(out _);
        }

        public void Bind(string houseId)
        {
            stationHouseId = houseId;
        }
    }
}

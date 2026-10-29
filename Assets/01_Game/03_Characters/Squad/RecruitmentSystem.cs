#region

using UnityEngine;
using Zombera.Characters;

#endregion

namespace Zombera.Systems
{
    /// <summary>
    ///     Handles survivor recruitment through rescue, settlement hire, random encounter, or prisoner conversion.
    /// </summary>
    public sealed class RecruitmentSystem : MonoBehaviour
    {
        [SerializeField] private SquadManager squadManager;
        [SerializeField] private bool addFollowControllerOnRecruit = true;

        private void Awake()
        {
            squadManager = ResolveSquadManager();
        }

        // ReSharper disable once UnusedMember.Local
        private SquadMember PrepareSquadMember(SurvivorController survivor)
        {
            return PrepareSquadMember(survivor, addFollowControllerOnRecruit);
        }

        /// <summary>
        ///     Static twin of the private conversion, for callers that have no <see cref="RecruitmentSystem" />
        ///     instance in the scene (the component is instantiated nowhere). Adds Unit -> FollowController ->
        ///     SquadMember, refreshes references and sets the squad role; it does NOT register with the roster.
        /// </summary>
        public static SquadMember PrepareSquadMember(SurvivorController survivor, bool addFollowController = true)
        {
            if (survivor == null) return null;

            var recruitObject = survivor.gameObject;
            var recruitUnit = recruitObject.GetComponent<Unit>();

            if (recruitUnit == null) recruitUnit = recruitObject.AddComponent<Unit>();

            if (addFollowController && recruitObject.GetComponent<FollowController>() == null)
                recruitObject.AddComponent<FollowController>();

            var squadMember = recruitObject.GetComponent<SquadMember>();

            if (squadMember == null) squadMember = recruitObject.AddComponent<SquadMember>();

            squadMember.RefreshReferences();
            recruitUnit.SetRole(UnitRole.SquadMember);
            return squadMember;
        }

        // ReSharper disable once UnusedMember.Local
        private SquadManager ResolveSquadManager()
        {
            if (squadManager == null) squadManager = SquadManager.Instance;

            if (squadManager == null) squadManager = FindFirstObjectByType<SquadManager>();

            return squadManager;
        }
    }

    public enum RecruitmentMethod
    {
        Rescue,
        HireFromSettlement,
        RandomWanderer,
        PrisonerRecruitment
    }
}
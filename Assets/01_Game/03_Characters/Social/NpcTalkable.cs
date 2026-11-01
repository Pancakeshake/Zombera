// Scope: identity + the layer-2 trigger for one talkable NPC. Holds no profile data (that lives in Zombera.World).
using System.Collections.Generic;
using UnityEngine;
using Zombera.Characters;

namespace Zombera.Social
{
    /// <summary>
    ///     Marks a unit as talkable and gives it the one collider the interaction raycast can hit.
    ///     The static registry is the only way interaction code finds talkables - no scene-wide Find calls.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class NpcTalkable : MonoBehaviour
    {
        public const int HoverLayer = 2;
        private const float TriggerRadius = 0.35f;
        private const float TriggerHeight = 1.8f;

        private static readonly List<NpcTalkable> ActiveTalkables = new List<NpcTalkable>(32);
        private static bool _loggedTriggerInstall;

        [SerializeField] private string npcKind = "s";
        [SerializeField] private string npcId = string.Empty;
        [SerializeField] private NpcAuthoredProfile authoredProfile;
        [SerializeField] private string role = "civilian";

        private Unit _unit;
        private NpcKey _key;
        private bool _hasKey;

        public static IReadOnlyList<NpcTalkable> Active => ActiveTalkables;

        public string NpcKind => npcKind;
        public string NpcId => npcId;
        public NpcAuthoredProfile AuthoredProfile => authoredProfile;
        public string Role => string.IsNullOrEmpty(role) ? "civilian" : role;

        public Unit Unit
        {
            get
            {
                if (_unit == null) _unit = GetComponent<Unit>();
                return _unit;
            }
        }

        /// <summary>The stable `prefix:id` key. Built once; a malformed kind/id yields an invalid key.</summary>
        public NpcKey Key
        {
            get
            {
                if (!_hasKey) EnsureKey();
                return _key;
            }
        }

        public void Configure(string kind, string id, string npcRole, NpcAuthoredProfile profile)
        {
            npcKind = kind;
            npcId = id;
            role = npcRole;
            authoredProfile = profile;
            _hasKey = false;
        }

        private void Awake()
        {
            EnsureKey();
            EnsureTrigger();
        }

        private void OnEnable()
        {
            if (!ActiveTalkables.Contains(this)) ActiveTalkables.Add(this);
        }

        private void OnDisable()
        {
            ActiveTalkables.Remove(this);
        }

        private void EnsureKey()
        {
            _hasKey = true;
            switch (npcKind)
            {
                case "p":
                    _key = NpcKey.Person(ParseId());
                    return;
                case "a":
                    _key = NpcKey.Authored(npcId);
                    return;
                case "c":
                    // The crowd civilian id is a per-session counter written in decimal; ParseId is int-only
                    // and stays the p: parser. A malformed c: id is invalid, never a shared ffffffffffffffff.
                    NpcKey crowdKey;
                    _key = NpcKey.TryCrowd(npcId, out crowdKey) ? crowdKey : NpcKey.Invalid;
                    return;
                default:
                    _key = string.IsNullOrEmpty(npcId) ? NpcKey.Invalid : NpcKey.Survivor(npcId);
                    return;
            }
        }

        private int ParseId()
        {
            return int.TryParse(npcId, out var parsed) ? parsed : -1;
        }

        /// <summary>Idempotent: reuses a trigger capsule already on the hover layer, else installs one and logs once.</summary>
        private void EnsureTrigger()
        {
            gameObject.layer = HoverLayer;
            var capsule = GetComponent<CapsuleCollider>();
            if (capsule == null) capsule = gameObject.AddComponent<CapsuleCollider>();

            capsule.isTrigger = true;
            capsule.radius = TriggerRadius;
            capsule.height = TriggerHeight;
            capsule.center = new Vector3(0f, TriggerHeight * 0.5f, 0f);
            capsule.direction = 1;

            if (_loggedTriggerInstall) return;
            _loggedTriggerInstall = true;
            Debug.Log("[NpcTalkable] Installed the layer-2 talk trigger (h 1.8, r 0.35). Logged once per session.", this);
        }

        /// <summary>Resolves the talkable owning a raycast hit, including colliders on child bones.</summary>
        public static NpcTalkable FromCollider(Collider collider)
        {
            return collider == null ? null : collider.GetComponentInParent<NpcTalkable>();
        }

        /// <summary>Nearest registered talkable to a point within <paramref name="radius" />, or null.</summary>
        public static NpcTalkable FindNearest(Vector3 point, float radius, out float distance)
        {
            distance = float.MaxValue;
            NpcTalkable best = null;
            var radiusSqr = radius * radius;
            for (var i = 0; i < ActiveTalkables.Count; i++)
            {
                var candidate = ActiveTalkables[i];
                if (candidate == null) continue;

                var offset = candidate.transform.position - point;
                offset.y = 0f;
                var sqr = offset.sqrMagnitude;
                if (sqr > radiusSqr || sqr >= distance * distance) continue;

                distance = Mathf.Sqrt(sqr);
                best = candidate;
            }

            return best;
        }
    }
}

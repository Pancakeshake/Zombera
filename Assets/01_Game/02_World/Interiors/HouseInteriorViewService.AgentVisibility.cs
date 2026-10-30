// Agent-visibility half of HouseInteriorViewService. It mirrors the interior-focus pair GameEnvironment publishes
// (the same edges that drive the cutaway): on a real Entered it builds the house's portal set and installs the
// gate, on Exited / OnDisable / ReleaseHouseView it clears the gate only when the registry still holds ours.
// Once per frame while inside it refreshes the eye from the focused unit, never from the cutaway camera, which
// looks over the walls and would see the whole street (research c36 §5/§6).

using UnityEngine;
using Zombera.Core.Environment;
using Zombera.Interiors;
using Zombera.Visibility;

namespace Zombera.World.Interiors
{
    public sealed partial class HouseInteriorViewService
    {
        private const float AgentEyeHeightMeters = 1.6f;

        private InteriorAgentVisibility _agentVisibility;
        private bool _agentVisibilitySubscribed;
        private bool _agentVisibilityOn;
        private int _agentVisibilityHouseId;

        /// <summary>The probe's A/B switch. Off means the partial never installs the gate, whatever the focus says.</summary>
        public static bool AgentVisibilityEnabled { get; set; } = true;

        /// <summary>True while this service has a house's agent gate installed.</summary>
        public bool AgentVisibilityOn => _agentVisibilityOn;

        /// <summary>House id the installed gate was built for, or 0 when off.</summary>
        public int AgentVisibilityHouseId => _agentVisibilityHouseId;

        /// <summary>Portals in the installed portal set; 0 while the gate is off.</summary>
        public int AgentVisibilityPortalCount => _agentVisibility != null ? _agentVisibility.PortalCount : 0;

        /// <summary>Windows in the installed portal set; 0 while the gate is off.</summary>
        public int AgentVisibilityWindowCount => _agentVisibility != null ? _agentVisibility.WindowCount : 0;

        /// <summary>Open, un-barricaded doors in the installed portal set; 0 while the gate is off.</summary>
        public int AgentVisibilityDoorCount => _agentVisibility != null ? _agentVisibility.DoorCount : 0;

        /// <summary>Domain-reload-off play mode keeps statics: restore the A/B switch for the next run.</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetAgentVisibilitySwitch() => AgentVisibilityEnabled = true;

        private void LateUpdate()
        {
            if (!AgentVisibilityEnabled || !IsWorldLive())
            {
                SetAgentVisibilityOff();
                return;
            }

            EnsureAgentVisibilitySubscription();
            SyncAgentVisibility();
            RefreshAgentEye();
        }

        private void OnDestroy()
        {
            if (_agentVisibilitySubscribed)
            {
                GameEnvironment.InteriorFocusChanged -= OnInteriorFocusChanged;
                _agentVisibilitySubscribed = false;
            }

            SetAgentVisibilityOff();
        }

        private void EnsureAgentVisibilitySubscription()
        {
            if (_agentVisibilitySubscribed) return;
            GameEnvironment.InteriorFocusChanged += OnInteriorFocusChanged;
            _agentVisibilitySubscribed = true;
        }

        private void OnInteriorFocusChanged(bool inside, int houseId)
        {
            if (inside && AgentVisibilityEnabled) SetAgentVisibilityOn(houseId);
            else SetAgentVisibilityOff();
        }

        /// <summary>Catches an edge raised before this partial subscribed; costs two property reads per frame.</summary>
        private void SyncAgentVisibility()
        {
            if (!AgentVisibilityEnabled || !GameEnvironment.InteriorFocusInside)
            {
                SetAgentVisibilityOff();
                return;
            }

            if (_agentVisibilityOn && _agentVisibilityHouseId == GameEnvironment.InteriorFocusHouseId) return;
            SetAgentVisibilityOn(GameEnvironment.InteriorFocusHouseId);
        }

        private void RefreshAgentEye()
        {
            if (!_agentVisibilityOn) return;

            var focus = ResolveFocus();
            if (focus == null) return;
            _agentVisibility.SetEye(focus.position + new Vector3(0f, AgentEyeHeightMeters, 0f), Time.time);
        }

        private void SetAgentVisibilityOn(int houseId)
        {
            if (!AgentVisibilityEnabled)
            {
                SetAgentVisibilityOff();
                return;
            }

            if (!HouseRegistry.TryGetHouse(houseId, out var handle) || handle.Instance == null)
            {
                SetAgentVisibilityOff();
                return;
            }

            if (_agentVisibilityOn && _agentVisibilityHouseId == houseId) return;
            if (_agentVisibility == null) _agentVisibility = new InteriorAgentVisibility();

            _agentVisibility.SetHouse(houseId, handle.Instance);
            _agentVisibilityOn = true;
            _agentVisibilityHouseId = houseId;
            AgentVisualGate.Current = _agentVisibility;

            Debug.Log("[HouseInteriorViewService] agent visibility on house=" + houseId +
                      " portals=" + _agentVisibility.PortalCount +
                      " (windows=" + _agentVisibility.WindowCount +
                      " doors=" + _agentVisibility.DoorCount + ")", this);
        }

        private void SetAgentVisibilityOff()
        {
            if (!_agentVisibilityOn) return;

            _agentVisibilityOn = false;
            _agentVisibilityHouseId = 0;
            if (_agentVisibility != null) _agentVisibility.Clear();
            if (ReferenceEquals(AgentVisualGate.Current, _agentVisibility)) AgentVisualGate.Current = null;
            Debug.Log("[HouseInteriorViewService] agent visibility off", this);
        }
    }
}

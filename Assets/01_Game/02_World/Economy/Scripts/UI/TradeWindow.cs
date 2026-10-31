// Code-built uGUI trade/loot window. It subscribes to the economy host, builds once on the first
// session, and refreshes only from TradeSession.Changed (never per frame).
using UnityEngine;
using Zombera.Characters;
using Zombera.Characters.DirectControl;
using Zombera.Economy.Host;

namespace Zombera.World.Economy.UI
{
    [DefaultExecutionOrder(-100)]
    public sealed partial class TradeWindow : MonoBehaviour
    {
        [SerializeField] private float _reach = 3.5f;
        [SerializeField] private float _proximityCheckSeconds = 0.25f;

        private EconomyService _service;
        private TradeSession _session;
        private bool _built;
        private bool _visible;
        private bool _warnedNoService;
        private bool _suspended;
        private float _nextProximityCheck;
        private int _selectedSide;
        private int _selectedIndex = -1;

        /// <summary>True only while a session is bound and the built window is visible.</summary>
        public bool IsOpen => _visible && _session != null;

        private void Awake()
        {
            TryBind();
        }

        private void Start()
        {
            TryBind();
            if (_service != null && _session == null && _service.CurrentSession != null)
            {
                OnSessionOpened(_service.CurrentSession);
            }
        }

        private void OnDisable()
        {
            ResumeSuspension();
        }

        private void OnDestroy()
        {
            ResumeSuspension();
            if (_service != null)
            {
                _service.SessionOpened -= OnSessionOpened;
                _service.SessionClosed -= OnSessionClosed;
            }

            UnbindSession();
            if (_canvas != null) Destroy(_canvas.gameObject);
        }

        private void TryBind()
        {
            if (_service != null) return;

            _service = GetComponent<EconomyService>();
            if (_service == null) _service = EconomyService.Instance;
            if (_service == null)
            {
                WarnNoServiceOnce();
                return;
            }

            _service.SessionOpened += OnSessionOpened;
            _service.SessionClosed += OnSessionClosed;
        }

        private void OnSessionOpened(TradeSession session)
        {
            if (session == null) return;

            ResumeSuspension();
            UnbindSession();
            _session = session;
            _session.Changed += OnSessionChanged;
            _selectedSide = session.Mode == TradeSessionMode.Loot ? 2 : 0;
            _selectedIndex = -1;
            _stockOffset = 0;
            SuspendForSession(session);
            EnsureBuilt();
            SetVisible(true);
            RefreshAll();
        }

        private void OnSessionClosed(TradeSession session)
        {
            if (session != _session) return;

            ResumeSuspension();
            UnbindSession();
            SetVisible(false);
        }

        private void OnSessionChanged()
        {
            if (_visible) RefreshAll();
        }

        /// <summary>
        ///     The dialogue conversation resumes direct control when it closes, so the window must suspend it again
        ///     while the trade is open; otherwise WASD walks the player out of reach and closes the trade.
        /// </summary>
        private void SuspendForSession(TradeSession session)
        {
            if (session.Talker == null || !DirectControlRegistry.IsDirectlyControlled(session.Talker)) return;

            Vector3? facePoint = session.Counterparty != null ? session.Counterparty.transform.position : (Vector3?)null;
            DirectControlRegistry.Suspend(this, facePoint);
            _suspended = true;
        }

        /// <summary>Idempotent: removes only this window's suspension.</summary>
        private void ResumeSuspension()
        {
            if (!_suspended) return;

            _suspended = false;
            DirectControlRegistry.Resume(this);
        }

        private void UnbindSession()
        {
            if (_session != null) _session.Changed -= OnSessionChanged;
            _session = null;
        }

        private void SetVisible(bool visible)
        {
            _visible = visible;
            _nextProximityCheck = 0f;
            if (_root != null) _root.gameObject.SetActive(visible);
        }

        private void Update()
        {
            if (!_visible || _session == null) return;

            if (EscapePressed())
            {
                // Same contract as NpcDialogueInputGuard: stamp before the HUD reads it, then close/Resume.
                DirectControlRegistry.EscConsumedFrame = Time.frameCount;
                _session.Close();
                return;
            }

            if (Time.unscaledTime < _nextProximityCheck) return;
            _nextProximityCheck = Time.unscaledTime + Mathf.Max(0.05f, _proximityCheckSeconds);
            CheckCounterparty();
        }

        private void CheckCounterparty()
        {
            var npc = _session.Counterparty;
            var player = _session.Talker;
            if (npc == null || player == null) return;

            if (_session.Mode == TradeSessionMode.Trade && npc.Health != null && npc.Health.IsDead)
            {
                _session.Close();
                return;
            }

            if (_session.Mode == TradeSessionMode.Loot && npc.Health != null && !npc.Health.IsDead &&
                !EconomyService.IsDowned(npc))
            {
                _session.Close();
                return;
            }

            var distance = Vector3.Distance(npc.transform.position, player.transform.position);
            if (distance > _reach) _session.Close();
        }

        private static bool EscapePressed()
        {
#if ENABLE_INPUT_SYSTEM
            var keyboard = UnityEngine.InputSystem.Keyboard.current;
            return keyboard != null && keyboard.escapeKey.wasPressedThisFrame;
#else
            return UnityEngine.Input.GetKeyDown(KeyCode.Escape);
#endif
        }

        private void WarnNoServiceOnce()
        {
            if (_warnedNoService) return;
            _warnedNoService = true;
            Debug.LogWarning("[Economy] TradeWindow found no EconomyService; the window stays hidden.");
        }
    }
}

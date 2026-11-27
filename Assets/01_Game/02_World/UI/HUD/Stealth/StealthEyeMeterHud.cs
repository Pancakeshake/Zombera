// StealthEyeMeterHud — world-space awareness meter over the crouching player / selected squad units, plus the
// F/G action prompt. Pool of 6; every Canvas, Image and TMP text is created in Awake, never in a field initializer.
// No input handling: Direct Control owns the keys, this only reports the chance.
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using Zombera.AI.Perception;
using Zombera.AI.Perception.Actions;
using Zombera.Characters;
using Zombera.Characters.DirectControl;
using Zombera.Core;
using Zombera.Perception;
using Zombera.Systems;

namespace Zombera.UI
{
    [AddComponentMenu("Zombera/UI/Stealth Eye Meter HUD")]
    public sealed partial class StealthEyeMeterHud : MonoBehaviour
    {
        private const int MeterCapacity = 6;

        [Header("Layout")]
        [SerializeField] private Vector3 _worldOffset = new(0f, 2.2f, 0f);
        [SerializeField] [Min(1)] private int _maxMeters = MeterCapacity;
        [SerializeField] [Min(0.001f)] private float _meterWorldScale = 0.01f;
        [SerializeField] private Camera _worldCamera;

        [Header("Colours")]
        [SerializeField] private Color _calmColor = new(0.55f, 0.55f, 0.55f, 0.9f);
        [SerializeField] private Color _suspiciousColor = new(0.95f, 0.84f, 0.25f, 0.95f);
        [SerializeField] private Color _searchingColor = new(0.95f, 0.55f, 0.15f, 0.95f);
        [SerializeField] private Color _alertedColor = new(0.90f, 0.15f, 0.12f, 0.98f);

        [Header("Icon (reserved for the icon sheet's Icon_Eye)")]
        [SerializeField] private Sprite _eyeIcon;

        [Header("Action prompt")]
        [SerializeField] [Min(0.05f)] private float _promptIntervalSeconds = 0.25f;

        private readonly List<Unit> _shown = new(MeterCapacity);
        private Meter[] _meters;
        private float _nextPromptAt;
        private float _lastPromptClock;
        private bool _promptAssassinate;
        private bool _promptKnockout;
        private bool _promptPickpocket;
        private bool _promptDirty;
        private float _promptAssassinate01;
        private float _promptKnockout01;
        private float _promptPickpocket01;
        private static bool _installed;

        private void Awake()
        {
            var count = _maxMeters < 1 ? 1 : _maxMeters > MeterCapacity ? MeterCapacity : _maxMeters;
            _meters = new Meter[count];
            for (var i = 0; i < count; i++) _meters[i] = CreateMeter(i);

            _worldCamera = _worldCamera != null ? _worldCamera : Camera.main;
            HideAll();
        }

        private void LateUpdate()
        {
            if (!IsWorldState())
            {
                HideAll();
                return;
            }

            if (_worldCamera == null) _worldCamera = Camera.main;

            var perception = PerceptionService.Instance;
            var controlled = ResolveControlledUnit(perception);
            CollectShownUnits(controlled);

            if (controlled != null && _shown.Count > 0) EvaluateActionPrompt(controlled);

            for (var i = 0; i < _meters.Length; i++)
            {
                if (i >= _shown.Count)
                {
                    _meters[i].Canvas.enabled = false;
                    continue;
                }

                RenderMeter(_meters[i], _shown[i], perception, controlled);
            }
        }

        /// <summary>Installs one host after scene load (idempotent, logged once), since no scene asset is edited.</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (_installed) return;

            var existing = FindFirstObjectByType<StealthEyeMeterHud>();
            if (existing != null)
            {
                _installed = true;
                return;
            }

            var host = new GameObject("[StealthEyeMeterHud]");
            DontDestroyOnLoad(host);
            host.AddComponent<StealthEyeMeterHud>();
            host.AddComponent<StealthCrowdAdapter>();
            _installed = true;
            Debug.Log("[StealthEyeMeterHud] installed one pooled world-space eye-meter host (max 6).");
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticsForDomainReload()
        {
            _installed = false;
        }

        private void RenderMeter(Meter meter, Unit unit, PerceptionService perception, Unit controlled)
        {
            meter.Canvas.enabled = true;

            var value = perception != null ? perception.MaxAwarenessOf(unit) : 0f;
            var state = perception != null ? perception.WorstStateFor(unit) : AwarenessState.Unaware;
            meter.Fill.fillAmount = Mathf.Clamp01(value);
            meter.Fill.color = ColorFor(state);
            meter.Alert.text = state == AwarenessState.Alerted ? "!" : string.Empty;

            ApplyPrompt(meter, unit == controlled);
            PositionMeter(meter, unit);
        }

        private void ApplyPrompt(Meter meter, bool isControlled)
        {
            if (!isControlled || (!_promptAssassinate && !_promptKnockout && !_promptPickpocket))
            {
                if (meter.Prompt.text.Length > 0) meter.Prompt.SetText(string.Empty);
                return;
            }

            if (!_promptDirty) return;
            WritePromptText(meter.Prompt);
            _promptDirty = false;
        }

        /// <summary>
        ///     Direct Control's bindings: tap F = Assassinate, hold F = Knockout, G = Pickpocket. Only an ALLOWED
        ///     mode is listed, so the prompt never promises a verb the rules would refuse; with no allowed mode at
        ///     all the caller has already cleared the text. Format strings are constants, so no per-frame garbage.
        /// </summary>
        private void WritePromptText(TMP_Text prompt)
        {
            var assassinate = Mathf.RoundToInt(_promptAssassinate01 * 100f);
            var knockout = Mathf.RoundToInt(_promptKnockout01 * 100f);
            var pickpocket = Mathf.RoundToInt(_promptPickpocket01 * 100f);

            if (_promptAssassinate && _promptKnockout && _promptPickpocket)
            {
                prompt.SetText("F Assassinate {0}%\nHold F Knockout {1}%\nG Pickpocket {2}%",
                    assassinate, knockout, pickpocket);
                return;
            }

            if (_promptAssassinate && _promptKnockout)
            {
                prompt.SetText("F Assassinate {0}%\nHold F Knockout {1}%", (float)assassinate, (float)knockout);
                return;
            }

            if (_promptAssassinate && _promptPickpocket)
            {
                prompt.SetText("F Assassinate {0}%\nG Pickpocket {1}%", (float)assassinate, (float)pickpocket);
                return;
            }

            if (_promptKnockout && _promptPickpocket)
            {
                prompt.SetText("Hold F Knockout {0}%\nG Pickpocket {1}%", (float)knockout, (float)pickpocket);
                return;
            }

            if (_promptAssassinate)
            {
                prompt.SetText("F Assassinate {0}%", assassinate);
                return;
            }

            if (_promptKnockout)
            {
                prompt.SetText("Hold F Knockout {0}%", knockout);
                return;
            }

            prompt.SetText("G Pickpocket {0}%", pickpocket);
        }

        private void CollectShownUnits(Unit controlled)
        {
            _shown.Clear();
            if (controlled != null && IsSneaking(controlled)) _shown.Add(controlled);

            var squad = SquadManager.Instance;
            if (squad == null) return;

            var members = squad.SelectedMembers;
            for (var i = 0; i < members.Count && _shown.Count < _meters.Length; i++)
            {
                var member = members[i];
                var unit = member != null ? member.Unit : null;
                if (unit == null || !IsSneaking(unit) || _shown.Contains(unit)) continue;
                _shown.Add(unit);
            }
        }

        private static bool IsSneaking(Unit unit)
        {
            if (unit == null || !unit.IsAlive) return false;
            return unit.Stats != null && unit.Stats.CurrentPosture != PostureState.Upright;
        }

        private static Unit ResolveControlledUnit(PerceptionService perception)
        {
            if (perception != null) return perception.PlayerOrControlledUnit;
            return DirectControlRegistry.Current;
        }

        /// <summary>
        ///     The perception host's scaled clock, so the prompt throttle stops with the game; without the host,
        ///     Time.time is the same kind of clock (scaled, frozen at Time.timeScale 0).
        /// </summary>
        private static float PromptClock()
        {
            var perception = PerceptionService.Instance;
            return perception != null ? perception.GameTime : Time.time;
        }

        /// <summary>
        ///     The prompt is a pure consumer of the shared picks (StealthActions.TryGetTakedownTarget /
        ///     TryGetPickpocketTarget), so the chance it shows is the chance the key press will act on.
        /// </summary>
        private void EvaluateActionPrompt(Unit controlled)
        {
            if (!IsSneaking(controlled)) return;

            var now = PromptClock();
            // A world exit restarts the shared clock; a stamp from the previous session must not starve the
            // prompt in the new one (a normal throttle sees the clock move forwards).
            if (now < _lastPromptClock) _nextPromptAt = 0f;
            _lastPromptClock = now;

            if (now < _nextPromptAt) return;
            _nextPromptAt = now + Mathf.Max(0.1f, _promptIntervalSeconds);

            _promptAssassinate = false;
            _promptKnockout = false;
            _promptPickpocket = false;

            EvaluateTakedownPrompt(controlled);
            EvaluatePickpocketPrompt(controlled);
            _promptDirty = true;
        }

        private void EvaluateTakedownPrompt(Unit controlled)
        {
            if (!StealthActions.TryGetTakedownTarget(controlled, out var target)) return;

            var assassinate = StealthActions.EvaluateTakedown(controlled, target, TakedownMode.Assassinate);
            if (assassinate.Allowed)
            {
                _promptAssassinate = true;
                _promptAssassinate01 = assassinate.Success01;
            }

            var knockout = StealthActions.EvaluateTakedown(controlled, target, TakedownMode.Knockout);
            if (!knockout.Allowed) return;

            _promptKnockout = true;
            _promptKnockout01 = knockout.Success01;
        }

        private void EvaluatePickpocketPrompt(Unit controlled)
        {
            if (!StealthActions.TryGetPickpocketTarget(controlled, out var victim, out var civilianId)) return;

            var chance = victim != null
                ? StealthActions.EvaluatePickpocket(controlled, victim)
                : StealthActions.EvaluatePickpocketCivilian(controlled, civilianId);
            if (chance <= 0f) return;

            _promptPickpocket = true;
            _promptPickpocket01 = chance;
        }

        private void HideAll()
        {
            if (_meters == null) return;
            for (var i = 0; i < _meters.Length; i++) _meters[i].Canvas.enabled = false;
        }

        private static bool IsWorldState()
        {
            var gateway = GameManagerGateway.Instance;
            if (gateway == null) return false;

            var state = gateway.CurrentState;
            return state == GameState.LoadingWorld || state == GameState.Playing || state == GameState.Paused;
        }
    }
}

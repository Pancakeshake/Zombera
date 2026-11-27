// WantedHudView — draws the wanted-stars row, law plate and witness bell from the pure WantedHudModel.
// It is placed on a parent of the Wanted group and never installs itself; nothing creates it yet.
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Zombera.AI.Perception;
using Zombera.Characters;
using Zombera.Core;
using Zombera.Systems;
using Zombera.Wanted;
using Zombera.Wanted.Host;

namespace Zombera.UI
{
    [AddComponentMenu("Zombera/UI/Wanted HUD View")]
    public sealed class WantedHudView : MonoBehaviour
    {
        private const int StarCount = 5;

        private static readonly string[] StarNames =
        {
            "Wanted_Star_1",
            "Wanted_Star_2",
            "Wanted_Star_3",
            "Wanted_Star_4",
            "Wanted_Star_5"
        };

        [Header("Sprites")]
        [SerializeField] private Sprite _star;
        [SerializeField] private Sprite _starRed;

        [Header("Colours")]
        [SerializeField] private Color _emptyStarColor = new(1f, 1f, 1f, 0.25f);
        [SerializeField] private Color _greyColor = new(0.5f, 0.5f, 0.5f, 1f);

        [Header("Refresh")]
        [SerializeField] [Min(0.05f)] private float _refreshSeconds = 0.1f;

        private Image[] _stars;
        private Image _bell;
        private Image _plate;
        private TMP_Text _timerText;
        private float _nextRefreshAt;
        private WantedHudPlate _lastPlate = WantedHudPlate.Hidden;
        private int _lastPlateMinutes;
        private int _lastPlateSeconds;

        private void Awake()
        {
            if (!ResolveGraphics()) return;
            HideAll();
        }

        private void LateUpdate()
        {
            if (!IsWorldState())
            {
                HideAll();
                return;
            }

            var now = Time.unscaledTime;
            if (now < _nextRefreshAt) return;
            _nextRefreshAt = now + Mathf.Max(0.05f, _refreshSeconds);

            var squad = SquadManager.Instance;
            var selectedUnit = ResolveSelectedUnit(squad);
            var status = default(WantedStatus);
            var hasStatus = selectedUnit != null && WantedStars.TryGetStatus(selectedUnit, out status);

            // No seam yet says whether a pending report's witness is in the player's sight.
            var frame = WantedHudModel.Build(hasStatus, status, SquadMaxStars(squad), false, now);
            Apply(frame);
        }

        private bool ResolveGraphics()
        {
            var images = GetComponentsInChildren<Image>(true);
            var texts = GetComponentsInChildren<TMP_Text>(true);

            _stars = new Image[StarCount];
            for (var i = 0; i < StarCount; i++)
            {
                _stars[i] = FindImage(images, StarNames[i]);
                if (_stars[i] == null) return Missing(StarNames[i]);
            }

            _bell = FindImage(images, "Wanted_Bell");
            if (_bell == null) return Missing("Wanted_Bell");

            _plate = FindImage(images, "Wanted_TimerPlate");
            if (_plate == null) return Missing("Wanted_TimerPlate");

            _timerText = FindText(texts, "Wanted_TimerText");
            if (_timerText == null) return Missing("Wanted_TimerText");
            return true;
        }

        private bool Missing(string name)
        {
            Debug.LogWarning("[WantedHudView] missing required graphic '" + name + "'; view disabled.", this);
            enabled = false;
            return false;
        }

        private static Image FindImage(Image[] images, string name)
        {
            for (var i = 0; i < images.Length; i++)
            {
                if (images[i] != null && images[i].name == name) return images[i];
            }
            return null;
        }

        private static TMP_Text FindText(TMP_Text[] texts, string name)
        {
            for (var i = 0; i < texts.Length; i++)
            {
                if (texts[i] != null && texts[i].name == name) return texts[i];
            }
            return null;
        }

        private static Unit ResolveSelectedUnit(SquadManager squad)
        {
            if (squad != null)
            {
                var members = squad.SelectedMembers;
                for (var i = 0; i < members.Count; i++)
                {
                    var member = members[i];
                    if (member != null && member.Unit != null) return member.Unit;
                }
            }

            var perception = PerceptionService.Instance;
            return perception != null ? perception.PlayerOrControlledUnit : null;
        }

        private static int SquadMaxStars(SquadManager squad)
        {
            if (squad == null) return 0;

            var max = 0;
            var members = squad.SelectedMembers;
            for (var i = 0; i < members.Count; i++)
            {
                var member = members[i];
                var stars = WantedStars.StarsFor(member != null ? member.Unit : null);
                if (stars > max) max = stars;
            }
            return max;
        }

        private void Apply(in WantedHudFrame frame)
        {
            ApplyStars(frame);

            _bell.enabled = frame.ShowWitnessBell;

            var plateVisible = frame.Plate != WantedHudPlate.Hidden;
            _plate.enabled = plateVisible;
            _timerText.enabled = plateVisible;
            if (!plateVisible) return;

            if (frame.Plate == _lastPlate
                && frame.PlateMinutes == _lastPlateMinutes
                && frame.PlateSeconds == _lastPlateSeconds) return;

            WritePlate(frame);
            _lastPlate = frame.Plate;
            _lastPlateMinutes = frame.PlateMinutes;
            _lastPlateSeconds = frame.PlateSeconds;
        }

        private void ApplyStars(in WantedHudFrame frame)
        {
            for (var i = 0; i < StarCount; i++)
            {
                var star = _stars[i];
                star.enabled = true;

                if (i >= frame.FilledStars)
                {
                    star.sprite = _star;
                    star.color = _emptyStarColor;
                    continue;
                }

                star.sprite = frame.RedPhase ? _starRed : _star;
                star.color = frame.Grey ? _greyColor : Color.white;
            }
        }

        private void WritePlate(in WantedHudFrame frame)
        {
            if (frame.Plate == WantedHudPlate.NoLaw)
            {
                _timerText.SetText("No law");
                return;
            }

            _timerText.SetText("Police {0}:{1:00}", (float)frame.PlateMinutes, (float)frame.PlateSeconds);
        }

        private void HideAll()
        {
            if (_stars == null) return;

            for (var i = 0; i < StarCount; i++) _stars[i].enabled = false;
            _bell.enabled = false;
            _plate.enabled = false;
            _timerText.enabled = false;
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

using UnityEngine;
using Zombera.Characters;
using Zombera.Core;

namespace Zombera.Systems
{
    public sealed partial class PlayerInputController
    {
        private string _regionalFerryStatus;
        private float _regionalFerryStatusUntil;

        private bool TryInteractRegionalFerry(Unit actor)
        {
            if (GameManager.Instance?.ActiveWorldManager is not { } world ||
                (!world.TryInteractRegionalTrain(actor, out var status) &&
                 !world.TryInteractRegionalBus(actor, out status) &&
                 !world.TryInteractRegionalBoat(actor, out status)))
                return false;
            _regionalFerryStatus = status;
            _regionalFerryStatusUntil = Time.unscaledTime + 5f;
            return true;
        }

        private void DrawRegionalFerryStatus()
        {
            if (string.IsNullOrEmpty(_regionalFerryStatus) || Time.unscaledTime > _regionalFerryStatusUntil)
                return;
            var width = Mathf.Min(Screen.width - 24f, 530f);
            GUI.Box(new Rect((Screen.width - width) * 0.5f, Screen.height * 0.16f, width, 38f), _regionalFerryStatus);
        }
    }
}

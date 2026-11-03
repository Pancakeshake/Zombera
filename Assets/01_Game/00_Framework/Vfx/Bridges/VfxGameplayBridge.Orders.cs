using UnityEngine;
using Zombera.Core;
using Zombera.Systems;

namespace Zombera.Vfx.Bridges
{
    public sealed partial class VfxGameplayBridge
    {
        private VfxKey _moveOrderKey;
        private VfxKey _attackOrderKey;
        private bool _orderKeysCached;

        /// <summary>Resolves both authored marker keys once, from the director created on world entry.</summary>
        private void CacheOrderKeys()
        {
            if (_orderKeysCached || _director == null) return;
            _moveOrderKey = _director.Key(VfxOrderMarkerRule.MoveKeyId);
            _attackOrderKey = _director.Key(VfxOrderMarkerRule.AttackKeyId);
            _orderKeysCached = true;
        }

        private void OnSquadCommand(SquadCommandIssuedEvent gameEvent)
        {
            if (!GameplayActive()) return;
            var keyId = VfxOrderMarkerRule.KeyFor(gameEvent.CommandType);
            if (keyId == null) return;

            if (!_orderKeysCached) CacheOrderKeys();
            if (!_orderKeysCached) return;
            var key = gameEvent.CommandType == SquadCommandType.Move ? _moveOrderKey : _attackOrderKey;
            if (!VfxService.PlayOneShot(key, gameEvent.TargetPosition, Quaternion.identity, VfxPriority.PlayerBase))
                return;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            _devOrdersPlayed++;
#endif
        }
    }
}

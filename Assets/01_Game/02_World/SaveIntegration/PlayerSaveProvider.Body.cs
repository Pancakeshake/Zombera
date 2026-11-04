// Scope: the additive body save fields (SquadMemberSaveData.body / PlayerSaveData.body) and the
// squad-wide ration policy. One method per direction, so the loader rule lives in one place: a
// loaded unit is overwritten from the save, never left with the state it spawned with.
using UnityEngine;
using Zombera.Characters;
using Zombera.Core;
using Zombera.Needs;

namespace Zombera.Systems
{
    public sealed partial class PlayerSaveProvider
    {
        private static void CaptureBodyState(Unit unit, PlayerSaveData data)
        {
            data.body = BuildBodySaveData(unit);
        }

        private static void CaptureBodyState(Unit unit, SquadMemberSaveData data)
        {
            data.body = BuildBodySaveData(unit);
        }

        private static BodySaveData BuildBodySaveData(Unit unit)
        {
            var service = SquadBodyService.Instance;
            return service != null && service.TryGetBody(unit, out var body)
                ? new BodySaveData().ToSave(body)
                : null;
        }

        private static void RestoreBodyState(Unit unit, BodySaveData body)
        {
            // A null body is an old save: FromSave then supplies the healthy default, which also
            // discards whatever the freshly spawned unit happened to have.
            SquadBodyService.EnsureInstalled().RestoreUnit(unit, body);
        }

        private static void CaptureRationPolicy(GameSaveData saveData)
        {
            var service = SquadBodyService.Instance;
            if (service != null) saveData.rationPolicy = (int)service.Ration;
        }

        private static void RestoreRationPolicy(GameSaveData saveData)
        {
            var service = SquadBodyService.EnsureInstalled();
            service.Ration = (RationPolicy)Mathf.Clamp(saveData.rationPolicy, 0, 2);
        }
    }
}

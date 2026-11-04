// Scope: a direct seat that does not depend on E, and a read-only line naming what the actor's move order and the
// input controller's door state are around an E press. A seat through here proves nothing about the E route.
using System;
using System.Text;
using UnityEngine;
using Zombera.Characters;
using Zombera.Characters.DirectControl;
using Zombera.Interiors;
using Zombera.Systems;
using Zombera.World.Interiors;
using Zombera.World.Riding;

namespace AgentScripts
{
    public static partial class RidingProbe
    {
        /// <summary>Seats the controlled unit on the probe horse through RidingService, skipping E. Not proof of E.</summary>
        public static string SeatDirect()
        {
            if (SeatedHorse() != null) return "already seated, by the E press";

            var service = RidingService.Instance;
            var actor = DirectControlRegistry.Current;
            var probeHorse = FindProbeHorse();
            var horse = probeHorse != null ? probeHorse.GetComponent<RideableHorse>() : null;
            if (service == null || actor == null || horse == null)
            {
                return "[FAIL] direct seat needs service=" + (service != null) + " actor=" + (actor != null) +
                       " horse=" + (horse != null);
            }

            return service.TryEnter(actor, horse) ? "seated directly, E not used" : "[FAIL] TryEnter refused";
        }

        /// <summary>Dismounts through RidingService, skipping E. Not proof of E.</summary>
        public static string ExitDirect()
        {
            var service = RidingService.Instance;
            if (service == null) return "[FAIL] no riding service";

            return "exit=" + service.TryExit(true);
        }

        /// <summary>
        ///     One line each: the actor's position and move order, then the input controller's hovered door and
        ///     pending door walk. Never throws, writes nothing.
        /// </summary>
        public static string DoorRead()
        {
            var sb = new StringBuilder(384);
            try
            {
                sb.AppendLine("[door-read] frame=" + Time.frameCount + " time=" + Time.time.ToString("F3"));
                AppendMoveOrder(sb);
                AppendDoorState(sb);
            }
            catch (Exception exception)
            {
                sb.AppendLine("[error] " + exception.GetType().Name + ": " + exception.Message);
            }

            return sb.ToString().TrimEnd();
        }

        private static void AppendMoveOrder(StringBuilder sb)
        {
            var actor = DirectControlRegistry.Current;
            var controller = actor != null ? actor.GetComponent<UnitController>() : null;
            if (controller == null)
            {
                sb.AppendLine("[order] <missing>");
                return;
            }

            sb.AppendLine("[order] " + actor.name + " pos=" + actor.transform.position.ToString("F2") + " moving=" +
                          controller.IsMoving + " target=" + controller.MoveTarget.ToString("F2"));
        }

        private static void AppendDoorState(StringBuilder sb)
        {
            var input = UnityEngine.Object.FindAnyObjectByType<PlayerInputController>();
            if (input == null)
            {
                sb.AppendLine("[door] no PlayerInputController");
                return;
            }

            var hovered = ReadField<HouseDoorHoverTarget>(input, "_hoveredDoor");
            var pending = ReadField<PendingDoorInteraction>(input, "_pendingDoor");
            var pendingUnit = ReadField<UnitController>(input, "_pendingDoorUnit");
            sb.AppendLine("[door] hovered=" + (hovered != null ? hovered.HouseId + "/" + hovered.DoorIndex : "none") +
                          " pendingArmed=" + pending.IsArmed + " pending=" + pending.HouseId + "/" + pending.DoorIndex +
                          " pendingUnit=" + (pendingUnit != null ? pendingUnit.name : "none"));
        }
    }
}

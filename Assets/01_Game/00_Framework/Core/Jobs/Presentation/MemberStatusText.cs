// Pure status-column text for one member row. The order is the contract:
// Direct control > On orders > Asleep > Blocked > working "<column> 42%" > idle.
using System;

namespace Zombera.Jobs.Presentation
{
    /// <summary>Ranked member states. The numeric value IS the precedence (higher wins).</summary>
    public enum MemberStatusKind
    {
        Idle = 0,
        Working = 1,
        Blocked = 2,
        Asleep = 3,
        OnOrders = 4,
        DirectControl = 5
    }

    public readonly struct MemberStatusInput
    {
        public readonly bool DirectControl;
        public readonly bool OnOrders;
        public readonly bool Asleep;
        public readonly bool Blocked;
        public readonly string ColumnLabel;
        public readonly float Progress01;

        public MemberStatusInput(
            bool directControl,
            bool onOrders,
            bool asleep,
            bool blocked,
            string columnLabel,
            float progress01)
        {
            DirectControl = directControl;
            OnOrders = onOrders;
            Asleep = asleep;
            Blocked = blocked;
            ColumnLabel = columnLabel;
            Progress01 = progress01;
        }
    }

    public static class MemberStatusText
    {
        public static MemberStatusKind Kind(in MemberStatusInput input)
        {
            if (input.DirectControl)
            {
                return MemberStatusKind.DirectControl;
            }

            if (input.OnOrders)
            {
                return MemberStatusKind.OnOrders;
            }

            if (input.Asleep)
            {
                return MemberStatusKind.Asleep;
            }

            if (input.Blocked)
            {
                return MemberStatusKind.Blocked;
            }

            return IsWorking(in input) ? MemberStatusKind.Working : MemberStatusKind.Idle;
        }

        public static string Resolve(in MemberStatusInput input) => TextFor(Kind(in input), in input);

        public static string Resolve(
            bool directControl,
            bool onOrders,
            bool asleep,
            bool blocked,
            string columnLabel,
            float progress01) =>
            Resolve(new MemberStatusInput(directControl, onOrders, asleep, blocked, columnLabel, progress01));

        public static string TextFor(MemberStatusKind kind, in MemberStatusInput input)
        {
            switch (kind)
            {
                case MemberStatusKind.DirectControl: return "Direct control";
                case MemberStatusKind.OnOrders: return "On orders";
                case MemberStatusKind.Asleep: return "Asleep";
                case MemberStatusKind.Blocked: return "Blocked";
                case MemberStatusKind.Working: return FormatWorking(input.ColumnLabel, input.Progress01);
                default: return "idle";
            }
        }

        public static string FormatWorking(string columnLabel, float progress01)
        {
            var percent = Percent(progress01);
            return string.IsNullOrEmpty(columnLabel)
                ? percent + "%"
                : columnLabel + " " + percent + "%";
        }

        public static int Percent(float progress01)
        {
            if (float.IsNaN(progress01) || progress01 <= 0f)
            {
                return 0;
            }

            if (progress01 >= 1f)
            {
                return 100;
            }

            return (int)Math.Round(progress01 * 100f, MidpointRounding.AwayFromZero);
        }

        /// <summary>Precedence of a state; exposed so callers can cap or compare states without a switch.</summary>
        public static int Order(MemberStatusKind kind) => (int)kind;

        private static bool IsWorking(in MemberStatusInput input) =>
            !string.IsNullOrEmpty(input.ColumnLabel) || input.Progress01 > 0f;
    }
}

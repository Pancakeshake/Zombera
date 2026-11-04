// Pure tag + toolTier -> ToolInfo mapping. Kept separate from EquipmentSystem so the rule that
// Landscaping never reads a defId is testable without Unity: "tool_dig" / "tool_break" select which
// rating applies, and ItemDef.ToolTier supplies the tier (0 improvised, 1 basic, 2 steel).
using Zombera.Inventory;
using Zombera.Landscaping;

namespace Zombera.World.Landscaping
{
    public static class ToolQueryMapping
    {
        public const string DigTag = "tool_dig";
        public const string BreakTag = "tool_break";

        public static ToolInfo FromDef(ItemDef def, int quality)
        {
            if (def == null)
            {
                return ToolInfo.Hands;
            }

            bool hasDig = def.HasTag(DigTag);
            bool hasBreak = def.HasTag(BreakTag);
            if (!hasDig && !hasBreak)
            {
                return ToolInfo.Hands;
            }

            return new ToolInfo(
                hasDig,
                hasDig ? def.ToolTier : -1,
                hasBreak,
                hasBreak ? def.ToolTier : -1,
                quality);
        }
    }
}

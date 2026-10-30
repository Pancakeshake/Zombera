// Socket id strings authored on piece prefabs (PLAN §5.1 naming convention).
namespace Zombera.Building
{
    /// <summary>
    /// Canonical socket transform names. The catalogue lists which of these a prefab must carry;
    /// socket mating itself is Placement's job (Data only owns the ids).
    /// </summary>
    public static class BuildSocketIds
    {
        public const string Left = "SnapSocket_Left";
        public const string Right = "SnapSocket_Right";
        public const string Back = "SnapSocket_Back";
        public const string FrontLeft = "SnapSocket_FrontLeft";
        public const string FrontRight = "SnapSocket_FrontRight";
        public const string WallLeft = "SnapSocket_WallLeft";
        public const string WallRight = "SnapSocket_WallRight";
        public const string Sink = "SnapSocket_Sink";
        public const string Top = "SnapSocket_Top";
        public const string Base = "SnapSocket_Base";
    }
}

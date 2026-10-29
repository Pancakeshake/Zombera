// 24 nicknames used for ~10% of generated NPCs; never a duplicate of the first name.
namespace Zombera.Social
{
    public static class NicknamePool
    {
        public static readonly string[] All =
        {
            "Ace", "Bev", "Brick", "Cass", "Chuck", "Dee", "Dot", "Duke",
            "Eddie", "Fran", "Gus", "Hank", "Jo", "Kit", "Lou", "Mack",
            "Mari", "Mo", "Nell", "Peg", "Ray", "Sal", "Tess", "Tobe"
        };

        public static int Count
        {
            get { return All.Length; }
        }
    }
}

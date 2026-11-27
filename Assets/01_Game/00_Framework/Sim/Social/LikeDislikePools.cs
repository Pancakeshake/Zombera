// 40 things an NPC likes and 40 they dislike. The two pools never overlap, so likes/dislikes stay disjoint.
namespace Zombera.Social
{
    public static class LikeDislikePools
    {
        public const int PickMin = 2;
        public const int PickMax = 4;

        public static readonly string[] Likes =
        {
            "a fair trade", "quiet customers", "a locked door", "steady hands", "black coffee",
            "people who keep their word", "a warm meal", "clean water", "a good story", "fresh batteries",
            "an honest price", "a working radio", "the smell of rain", "a straight answer", "spare parts",
            "a full pantry", "a quiet morning", "good company", "a sharp knife", "a reliable watch",
            "instant noodles", "cheap headphones", "company", "a stocked shelf", "a clean bandage",
            "a map that matches the road", "a bartered deal", "someone who listens", "a solid handshake", "a dry match",
            "a warm coat", "a working lock", "a patient teacher", "a fair argument", "a soft chair",
            "a full tank", "a repaired fence", "a careful driver", "a good dog", "a second chance"
        };

        public static readonly string[] Dislikes =
        {
            "haggling", "crowds", "people who touch the shelves", "panic", "wasted supplies",
            "being thanked", "silence", "the dark", "being alone in a room", "empty promises",
            "loud engines", "questions about family", "a broken lock", "warm beer", "sour milk",
            "someone reading over my shoulder", "a messy kitchen", "borrowed tools", "a leaking roof", "raised voices",
            "a crowded stairwell", "wasted daylight", "liars", "being hurried", "a dirty bandage",
            "strangers at the door", "a dead radio", "an open gate", "unpaid debts", "a shaky ladder",
            "wet socks", "a barking dog", "a bad trade", "the smell of smoke", "idle hands",
            "a locked door with no key", "someone else's orders", "a flat tire", "a leaking bottle", "goodbyes"
        };

        public static int LikeCount
        {
            get { return Likes.Length; }
        }

        public static int DislikeCount
        {
            get { return Dislikes.Length; }
        }
    }
}

// Crop stage enum; values are fixed and append-only because they are saved and shown by visuals.
namespace Zombera.Farming
{
    public enum CropStage
    {
        Empty = 0,
        Planted = 1,
        Sprouting = 2,
        Growing = 3,
        Mature = 4
    }
}

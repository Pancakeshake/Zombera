// Port for the material check: builder bag + nearby base storage, already merged (PLAN §5.3 #9).
namespace Zombera.Building
{
    /// <summary>
    /// Answers whether a cost can be paid from the ordered sources the host owns. The core never reaches
    /// into an inventory; it only asks this question.
    /// </summary>
    public interface IMaterialQuery
    {
        /// <summary>True when every line of <paramref name="cost"/> is available.</summary>
        bool Has(ItemCost[] cost);
    }
}

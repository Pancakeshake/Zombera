// Read-only pull source for witness records, mirroring Stealth's CopySince contract.
namespace Zombera.Wanted
{
    public interface IWitnessSource
    {
        int CopySince(uint afterSequence, WitnessView[] dest);
    }
}

// Generator seam: a house's pump either moves the litres now (spending what it needs) or refuses and spends nothing.
namespace Zombera.Needs
{
    public interface IWaterPumpPower
    {
        // True when this house's pump can move this many litres now. Spends what it needs.
        bool TryPump(string houseKey, float litres);
    }
}

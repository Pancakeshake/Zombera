// Where a wallet line came from. Player-sold lines survive a template reroll.
namespace Zombera.Economy
{
    public enum WalletLineSource
    {
        Template = 0,
        Pocket = 1,
        Player = 2
    }
}

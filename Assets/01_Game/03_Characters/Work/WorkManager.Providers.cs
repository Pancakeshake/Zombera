// Provider registration for the legacy poster. The list instance is created once and never replaced, so
// the poster's reference stays valid across a Configure/OnEnable cycle.
namespace Zombera.Characters.Work
{
    public sealed partial class WorkManager
    {
        private void EnsureProviders()
        {
            _craftingProvider ??= new CraftingWorkTaskProvider();

            _providers.Clear();
            _providers.Add(_craftingProvider);
        }
    }
}

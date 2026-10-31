// Stand-in for the real CoreEventBus (a MonoBehaviour service that drags the whole framework). The bus is
// not under test; it only has to accept the real FactionStandingChangedEvent / FactionDiscoveredEvent.
using System.Collections.Generic;

namespace Zombera.Core
{
    public interface IGameEvent
    {
    }

    public sealed class CoreEventBus
    {
        public static CoreEventBus Instance { get; set; }

        public List<IGameEvent> Published { get; } = new();

        public void Publish(IGameEvent gameEvent)
        {
            if (gameEvent != null) Published.Add(gameEvent);
        }

        public static void ResetForTests() => Instance = null;
    }
}

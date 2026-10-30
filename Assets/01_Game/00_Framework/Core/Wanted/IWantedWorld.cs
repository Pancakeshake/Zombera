// Read-only host world queries used by the wanted system; no Unity types cross this seam.
namespace Zombera.Wanted
{
    public interface IWantedWorld
    {
        /// <summary>
        /// Resolves an observer by its stable witness key.
        /// The host must answer for data-only (de-materialised) persons too, not just live units: a person
        /// whose body is not currently spawned still has a record until it is removed or dies.
        /// Returning <c>false</c> means the observer no longer exists (removed or dead), which cancels any
        /// pending report it owns. A live-but-downed observer must return <c>true</c> with
        /// <see cref="ObserverView.Alive"/> false or <see cref="ObserverView.Incapacitated"/> true so the
        /// core can distinguish "gone" from "silenced".
        /// </summary>
        bool TryGetObserver(long observerKey, out ObserverView view);
        bool TryGetPerpetrator(long targetKey, out PerpetratorView view);
        bool TryGetPoliceAwareness(long targetKey, out PoliceAwareness view);
        CityContext GetCity(float x, float z);
        float EstimateRouteMeters(float fromX, float fromZ, float toX, float toZ);
    }
}

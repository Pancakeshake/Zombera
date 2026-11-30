// GodotSubsystemBootstrap.Antigravity.cs — Antigravity Track B partial registration:
// wires G2 real actors/vehicles, Track B Combat, Track D Walkable Interiors, G5 Jolt/Nav/Playtest/UI,
// and G6 HTTP Control Bridge cleanly into GodotSubsystemBootstrap without editing ZomberaMain.cs.

namespace Zombera.GodotSpike
{
    public static partial class GodotSubsystemBootstrap
    {
        static partial void RegisterActorsAndGameplay(GodotSubsystemRegistry registry)
        {
            registry.ActorSystem = new GodotRealActorSystem();
            registry.CombatSystem = new GodotCombatVisualBridge();
            registry.InteriorSystem = new GodotInteriorDresser();
            registry.GameplaySystem = new GodotPlaytestController();
            registry.ControlBridge = new GodotHttpControlBridge();
        }
    }
}

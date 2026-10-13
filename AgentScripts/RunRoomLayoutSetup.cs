using UnityEngine;
using Zombera.Editor;

namespace AgentScripts
{
    /// <summary>Wires the layout prefabs into RoomSettings and prints the summary.</summary>
    public static class RunRoomLayoutSetup
    {
        public static void Run()
        {
            Debug.Log("[RunRoomLayoutSetup]\n" + RoomLayoutSetup.Wire());
        }
    }
}

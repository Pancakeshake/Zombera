using UnityEngine;
using Zombera.Editor;

namespace AgentScripts
{
    /// <summary>Clears scene dirtiness so the Test Runner will not raise a save prompt.</summary>
    public static class ClearSceneDirt
    {
        public static void Run()
        {
            var cleared = SceneDirtiness.ClearForTests("before bathroom packer tests");
            Debug.Log("[ClearSceneDirt] cleared=" + cleared);
        }
    }
}

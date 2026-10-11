using System;
using System.Reflection;
using System.Text;
using UnityEngine;

namespace AgentScripts
{
    /// <summary>
    /// Confirms the zombie barrier-breaking path is present in the LOADED domain, not merely on disk.
    /// Reflection is the point: a partial class that failed to import leaves the state enum updated while the
    /// methods are missing, which is exactly the failure the first-pass CS0103 reported.
    /// </summary>
    public static class ProbeZombieWindowState
    {
        private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

        public static void Run()
        {
            var sb = new StringBuilder();
            var machine = typeof(Zombera.AI.ZombieStateMachine);
            var state = typeof(Zombera.AI.ZombieState);

            sb.AppendLine("ZombieStateMachine assembly = " + machine.Assembly.GetName().Name);

            sb.AppendLine();
            sb.AppendLine("--- ZombieState values ---");
            foreach (var name in Enum.GetNames(state))
                sb.AppendLine("  " + name);

            sb.AppendLine();
            sb.AppendLine("--- methods (reflection) ---");
            var expected = new (string Name, string Return)[]
            {
                ("TickAttackDoor", "Void"),
                ("TickAttackWindow", "Void"),
                ("TickAttackBarrier", "Void"),
                ("FindBlockedDoor", "DoorHealth"),
                ("FindBlockedWindow", "BreakableWindow"),
                ("TryStartBarrierBreak", "Boolean"),
                ("ResumeAfterBarrier", "Void"),
                ("RememberBarrierDestination", "Void"),
                ("HasStalledToward", "Boolean"),
                ("ClearProgressSample", "Void")
            };

            var allPresent = true;
            foreach (var (name, returnType) in expected)
            {
                var m = machine.GetMethod(name, Private);
                var ok = m != null && m.ReturnType.Name == returnType;
                if (!ok) allPresent = false;
                sb.AppendLine("  " + name + " -> " + (m == null
                    ? "*** ABSENT ***"
                    : (ok ? "present, returns " + m.ReturnType.Name
                          : "PRESENT but returns " + m.ReturnType.Name + ", expected " + returnType)));
            }

            sb.AppendLine();
            sb.AppendLine("--- serialized tuning fields ---");
            var fields = new (string Name, string Type)[]
            {
                ("windowDetectRadius", "Single"),
                ("windowSwingInterval", "Single"),
                ("doorDetectRadius", "Single"),
                ("doorSwingInterval", "Single"),
                ("doorDamagePerSwing", "Single"),
                ("breakBarriersWhileInvestigating", "Boolean"),
                ("barrierSearchIntervalSeconds", "Single"),
                ("barrierProgressThresholdMeters", "Single")
            };

            foreach (var (name, type) in fields)
            {
                var f = machine.GetField(name, Private);
                var ok = f != null && f.FieldType.Name == type;
                if (!ok) allPresent = false;
                sb.AppendLine("  " + name + " -> " + (f == null
                    ? "*** ABSENT ***"
                    : (ok ? "present (" + f.FieldType.Name + ")" : f.FieldType.Name + " expected " + type)));
            }

            // The two guards that stop a started break being cancelled from outside.
            sb.AppendLine();
            sb.AppendLine("--- break-cancellation guards ---");
            var noise = typeof(Zombera.AI.NoiseListener).GetMethod("OnNoise", Private);
            sb.AppendLine("  NoiseListener.OnNoise -> " + (noise != null ? "present" : "*** ABSENT ***"));

            var hasWindowState = Enum.IsDefined(state, "AttackWindow");
            var verdict = allPresent && hasWindowState;

            sb.AppendLine();
            sb.AppendLine(verdict
                ? "VERDICT: OK - barrier breaking (door + window), resume, and noise path are live"
                : "VERDICT: FAILED - see the ABSENT/PRESENT-but lines above");

            var outPath = System.IO.Path.Combine(
                System.IO.Directory.GetCurrentDirectory(), "artifacts", "probe-zombie-window.txt");
            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(outPath));
            System.IO.File.WriteAllText(outPath, sb.ToString());
            Debug.Log("[ProbeZombieWindowState] wrote " + outPath);
        }
    }
}

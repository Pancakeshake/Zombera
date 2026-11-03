using System;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;
using Zombera.AI.Turning;
using Zombera.Characters;
using Zombera.Core;
using Zombera.Systems;
using Zombera.UI.SettingsV2;
using Zombera.Vfx;
using Zombera.Vfx.Bridges;
using Zombera.Vfx.Runtime;

namespace AgentScripts
{
    /// <summary>P4 probe: the gameplay bridge's bootstrap, gore push, order pulses and corpse flies.</summary>
    public static class VfxBridgeProbe
    {
        private const string ArtifactFolder = @"A:\Zombera\artifacts\vfx";
        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false);

        public static string Bridge() => Run("bridge", BridgeCore);

        private static string Run(string entry, Func<string> action)
        {
            try
            {
                var json = action();
                Write(entry, json);
                return json;
            }
            catch (Exception exception)
            {
                var json = "{\"ok\":false,\"error\":\"" + Escape(exception.GetType().Name + ": " + exception.Message) + "\"}";
                Write(entry, json);
                return json;
            }
        }

        private static string BridgeCore()
        {
            if (!Application.isPlaying) throw new InvalidOperationException("Bridge requires play mode");
            var camera = Camera.main;
            if (camera == null) throw new InvalidOperationException("Bridge found no Camera.main");

            var report = new BridgeReport();
            var bridges = UnityEngine.Object.FindObjectsByType<VfxGameplayBridge>(
                FindObjectsInactive.Include, FindObjectsSortMode.None);
            report.bridgeCount = bridges.Length;
            report.bridgeIsDevInstance = bridges.Length == 1
                                         && ReferenceEquals(bridges[0], VfxGameplayBridge.DevInstance);
            report.directorEnsured = VfxGameplayBridge.DevDirectorEnsuredCount >= 1;
            report.busSubscribed = VfxGameplayBridge.DevBusSubscribed;

            var settings = GameSettings.Current;
            report.settingsPresent = settings != null;
            report.bloodAndGore = settings != null ? settings.BloodAndGore : -1;
            report.expectedGore = VfxGoreSettingsRule.LevelFor(
                settings != null, report.bloodAndGore, GameSettings.DefaultBloodAndGore);
            report.actualGore = VfxQualityState.GoreLevel;
            report.gorePushes = VfxGameplayBridge.DevGorePushes;

            var clock = Time.unscaledTime;
            var orderPoint = camera.transform.position + camera.transform.forward * 8f;
            Step(ref clock);
            report.ordersBefore = VfxGameplayBridge.DevOrdersPlayed;
            VfxGameplayBridge.DevHandleSquadCommand(new SquadCommandIssuedEvent
            {
                CommandType = SquadCommandType.Move, TargetPosition = orderPoint, MemberCount = 1
            });
            Step(ref clock);
            VfxGameplayBridge.DevHandleSquadCommand(new SquadCommandIssuedEvent
            {
                CommandType = SquadCommandType.Attack, TargetPosition = orderPoint, MemberCount = 1
            });
            Step(ref clock);
            report.ordersAfter = VfxGameplayBridge.DevOrdersPlayed;
            report.ordersDelta = report.ordersAfter - report.ordersBefore;

            report.longLivedBefore = LiveLongLived();
            var now = Time.time;
            var corpsePoint = camera.transform.position + camera.transform.forward * 10f;
            VfxGameplayBridge.DevHandleUnitDeath(new UnitDeathEvent
            {
                UnitId = "bridge-probe", PersonId = -1, Role = UnitRole.Enemy,
                Position = corpsePoint, UnitObject = null, DamageSource = null
            });
            VfxGameplayBridge.DevTick(now);
            report.fliesAtNow = VfxGameplayBridge.DevFliesLive;
            VfxGameplayBridge.DevTick(now + 21f);
            report.fliesAt21 = VfxGameplayBridge.DevFliesLive;

            for (var i = 0; i < 3; i++) Step(ref clock);
            report.handleValid = VfxGameplayBridge.DevTryGetFliesHandle(out var handle);
            report.visible = report.handleValid && VfxService.IsVisible(handle);

            VfxGameplayBridge.DevHandleUnitTurned(new UnitTurnedEvent
            {
                DeadUnitId = "bridge-probe", ZombieUnitId = "bridge-probe-zombie",
                BodyId = string.Empty, PersonId = -1, Position = corpsePoint
            });
            VfxGameplayBridge.DevTick(now + 21f);
            report.fliesAfterTurned = VfxGameplayBridge.DevFliesLive;

            VfxGameplayBridge.DevClear();
            report.fliesAfterClear = VfxGameplayBridge.DevFliesLive;
            report.longLivedAfter = LiveLongLived();
            report.footstepListenerIsDirector =
                ReferenceEquals(VfxService.FootstepListener, VfxDirector.EnsureCreated());

            report.ok = report.bridgeCount == 1
                        && report.bridgeIsDevInstance
                        && report.directorEnsured
                        && report.footstepListenerIsDirector
                        && report.busSubscribed
                        && report.actualGore == report.expectedGore
                        && report.ordersDelta == 2
                        && report.fliesAtNow == 0
                        && report.fliesAt21 == 1
                        && report.visible
                        && report.fliesAfterTurned == 0
                        && report.fliesAfterClear == 0
                        && report.longLivedAfter == report.longLivedBefore;
            return WriteJson(report);
        }

        private static void Step(ref float clock)
        {
            clock += 1f / 60f;
            VfxDirector.DevStep(clock);
        }

        private static int LiveLongLived() =>
            VfxDirector.TryGetDiagnostics(out var diagnostics) ? diagnostics.LiveLongLived : -1;

        private static string WriteJson(BridgeReport report)
        {
            var sb = new StringBuilder(512);
            sb.Append("{\"ok\":").Append(Bool(report.ok));
            sb.Append(",\"bridgeCount\":").Append(report.bridgeCount);
            sb.Append(",\"bridgeIsDevInstance\":").Append(Bool(report.bridgeIsDevInstance));
            sb.Append(",\"directorEnsured\":").Append(Bool(report.directorEnsured));
            sb.Append(",\"footstepListenerIsDirector\":").Append(Bool(report.footstepListenerIsDirector));
            sb.Append(",\"busSubscribed\":").Append(Bool(report.busSubscribed));
            sb.Append(",\"settingsPresent\":").Append(Bool(report.settingsPresent));
            sb.Append(",\"bloodAndGore\":").Append(report.bloodAndGore);
            sb.Append(",\"expectedGore\":").Append(report.expectedGore);
            sb.Append(",\"actualGore\":").Append(report.actualGore);
            sb.Append(",\"gorePushes\":").Append(report.gorePushes);
            sb.Append(",\"ordersBefore\":").Append(report.ordersBefore);
            sb.Append(",\"ordersAfter\":").Append(report.ordersAfter);
            sb.Append(",\"ordersDelta\":").Append(report.ordersDelta);
            sb.Append(",\"fliesAtNow\":").Append(report.fliesAtNow);
            sb.Append(",\"fliesAt21\":").Append(report.fliesAt21);
            sb.Append(",\"handleValid\":").Append(Bool(report.handleValid));
            sb.Append(",\"visible\":").Append(Bool(report.visible));
            sb.Append(",\"fliesAfterTurned\":").Append(report.fliesAfterTurned);
            sb.Append(",\"fliesAfterClear\":").Append(report.fliesAfterClear);
            sb.Append(",\"longLivedBefore\":").Append(report.longLivedBefore);
            sb.Append(",\"longLivedAfter\":").Append(report.longLivedAfter);
            sb.Append('}');
            return sb.ToString();
        }

        private static string Bool(bool value) => value ? "true" : "false";

        private static string Escape(string value)
        {
            if (value == null) return string.Empty;
            var sb = new StringBuilder(value.Length + 8);
            for (var i = 0; i < value.Length; i++)
            {
                var c = value[i];
                if (c == '"' || c == '\\') sb.Append('\\').Append(c);
                else if (c == '\n') sb.Append("\\n");
                else if (c == '\r') sb.Append("\\r");
                else if (c == '\t') sb.Append("\\t");
                else if (c >= ' ') sb.Append(c);
                else sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
            }

            return sb.ToString();
        }

        private static void Write(string entry, string json)
        {
            Directory.CreateDirectory(ArtifactFolder);
            File.WriteAllText(Path.Combine(ArtifactFolder, "probe-" + entry + ".json"), json, Utf8);
        }

        private sealed class BridgeReport
        {
            public bool ok;
            public int bridgeCount;
            public bool bridgeIsDevInstance;
            public bool directorEnsured;
            public bool footstepListenerIsDirector;
            public bool busSubscribed;
            public bool settingsPresent;
            public int bloodAndGore;
            public int expectedGore;
            public int actualGore;
            public int gorePushes;
            public int ordersBefore;
            public int ordersAfter;
            public int ordersDelta;
            public int fliesAtNow;
            public int fliesAt21;
            public bool handleValid;
            public bool visible;
            public int fliesAfterTurned;
            public int fliesAfterClear;
            public int longLivedBefore;
            public int longLivedAfter;
        }
    }
}

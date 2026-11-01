// Narrow tab bridge for the Jobs tab authoring mode. Zombera.UI cannot reference Zombera.World (World
// already references UI), so the HUD controller is resolved by name and only two public methods are used:
// CloseTab() and OpenTab(TabId.Jobs). This is the seam that lets authoring close the tab so time runs.
using System;
using System.Reflection;
using UnityEngine;

namespace Zombera.UI.SquadManagement
{
    internal static class HudTabBridge
    {
        private const string HudTypeName = "Zombera.UI.WorldHUDController";

        private static bool _resolved;
        private static bool _warned;
        private static Type _hudType;
        private static MethodInfo _openTab;
        private static MethodInfo _closeTab;
        private static object _jobsTabValue;

        // Resolve first: the fields are read as arguments, so on the first call they would still be null.
        public static bool CloseTab() => Resolve() && Invoke(_closeTab, null);

        public static bool OpenJobsTab()
        {
            // Never hand a null argument array to OpenTab: it would be read as a missing parameter.
            return Resolve() && _jobsTabValue != null && Invoke(_openTab, new[] { _jobsTabValue });
        }

        private static bool Invoke(MethodInfo method, object[] arguments)
        {
            if (!Resolve() || method == null)
            {
                return false;
            }

            var hud = UnityEngine.Object.FindFirstObjectByType(_hudType);
            if (hud == null)
            {
                return false;
            }

            try
            {
                method.Invoke(hud, arguments);
                return true;
            }
            catch (Exception exception)
            {
                WarnOnce(exception);
                return false;
            }
        }

        private static bool Resolve()
        {
            if (_resolved)
            {
                return _hudType != null && _openTab != null && _closeTab != null;
            }

            _resolved = true;
            _hudType = ResolveHudType();
            if (_hudType == null)
            {
                WarnOnce(null);
                return false;
            }

            _closeTab = _hudType.GetMethod("CloseTab", Type.EmptyTypes);
            _openTab = _hudType.GetMethod("OpenTab");
            ResolveJobsEnum();
            if (_openTab == null || _closeTab == null)
            {
                WarnOnce(null);
                return false;
            }

            return true;
        }

        private static void ResolveJobsEnum()
        {
            var parameters = _openTab != null ? _openTab.GetParameters() : null;
            if (parameters == null || parameters.Length != 1 || !parameters[0].ParameterType.IsEnum)
            {
                _openTab = null;
                return;
            }

            try
            {
                _jobsTabValue = Enum.Parse(parameters[0].ParameterType, "Jobs");
            }
            catch (ArgumentException)
            {
                _openTab = null;
                _jobsTabValue = null;
                WarnOnce(null);
            }
        }

        private static Type ResolveHudType()
        {
            var assemblies = AppDomain.CurrentDomain.GetAssemblies();
            for (var i = 0; i < assemblies.Length; i++)
            {
                var type = assemblies[i].GetType(HudTypeName, false);
                if (type != null)
                {
                    return type;
                }
            }

            return null;
        }

        private static void WarnOnce(Exception exception)
        {
            if (_warned)
            {
                return;
            }

            _warned = true;
            Debug.LogWarning(
                "[Jobs] Cannot reach WorldHUDController.CloseTab/OpenTab(TabId.Jobs); the guard-post authoring " +
                "mode will not leave or return to the Jobs tab. " +
                (exception != null ? exception.Message : string.Empty));
        }
    }
}

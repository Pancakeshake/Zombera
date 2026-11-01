// Edit-mode probe: FindNearestDoor / Toggle against far, inactive and near leaves, each at its own far position.
using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.BuildingSystem;

namespace AgentScripts
{
    public static class DoorInteractProbe
    {
        private const string CoroutineStartError = "Coroutine couldn't be started";

        private static int _coroutineErrors;

        public static string Run()
        {
            if (EditorApplication.isPlaying) return "REFUSED: playing";

            var created = new List<GameObject>();
            var log = new StringBuilder();
            _coroutineErrors = 0;

            Application.LogCallback onLog = (condition, stackTrace, type) =>
            {
                if (condition != null && condition.Contains(CoroutineStartError)) _coroutineErrors++;
            };
            Application.logMessageReceived += onLog;

            try
            {
                RunInteractCase(log, created, "A inactive-door", 50000f, false, 1f);
                RunInteractCase(log, created, "B far-door", 50100f, true, 30f);
                RunInteractCase(log, created, "C near-door", 50200f, true, 1f);
                RunToggleCase(log, created, "D toggle-inactive", 50300f);
                return log.ToString();
            }
            finally
            {
                for (var i = 0; i < created.Count; i++)
                {
                    if (created[i] != null) Object.DestroyImmediate(created[i]);
                }

                Application.logMessageReceived -= onLog;
            }
        }

        private static void RunInteractCase(StringBuilder log, List<GameObject> created, string label,
            float x, bool doorActive, float doorOffsetX)
        {
            var door = BuildDoor(created, x, doorActive, doorOffsetX);
            var actor = AddActor(created, x);
            _coroutineErrors = 0;
            Physics.SyncTransforms();
            var interact = actor.Interact();
            log.AppendLine(label + ": interact=" + interact + " door.IsOpen=" + door.IsOpen +
                           " coroutineErrors=" + _coroutineErrors);
        }

        private static void RunToggleCase(StringBuilder log, List<GameObject> created, string label, float x)
        {
            var door = BuildDoor(created, x, false, 1f);
            _coroutineErrors = 0;
            door.Toggle();
            var rotated = Quaternion.Angle(door.transform.localRotation, Quaternion.identity) > 0.01f;
            log.AppendLine(label + ": interact=not-called door.IsOpen=" + door.IsOpen +
                           " coroutineErrors=" + _coroutineErrors + " rotationDiffersFromIdentity=" + rotated);
        }

        private static DoorController BuildDoor(List<GameObject> created, float x, bool doorActive, float offsetX)
        {
            var p = new Vector3(x, 5000f, 50000f);
            var root = NewRoot("~DoorProbeRoot", p, created);

            var wall = NewChild(root, "Wall", Vector3.zero, created);
            wall.AddComponent<BoxCollider>();

            var doorGo = NewChild(root, "Door", new Vector3(offsetX, 0f, 0f), created);
            doorGo.SetActive(doorActive);
            return doorGo.AddComponent<DoorController>();
        }

        private static DoorInteractor AddActor(List<GameObject> created, float x)
        {
            var actorGo = NewRoot("~DoorProbeActor", new Vector3(x, 5000f, 50000f), created);
            return actorGo.AddComponent<DoorInteractor>();
        }

        private static GameObject NewRoot(string name, Vector3 position, List<GameObject> created)
        {
            var go = new GameObject(name) { hideFlags = HideFlags.HideAndDontSave };
            go.transform.position = position;
            created.Add(go);
            return go;
        }

        private static GameObject NewChild(GameObject parent, string name, Vector3 localPosition,
            List<GameObject> created)
        {
            var go = new GameObject(name) { hideFlags = HideFlags.HideAndDontSave };
            go.transform.SetParent(parent.transform, false);
            go.transform.localPosition = localPosition;
            created.Add(go);
            return go;
        }
    }
}

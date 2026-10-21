#if UNITY_EDITOR
// CivilianRenderCheck.Scene.cs
// WHAT ELSE IS ON THE ISOLATED LAYER. The rig scene is SHARED with CivilianLineupTool, and that tool now
// SAVES one Slot_* root per pipeline step into it - each carrying a persistently ACTIVE label with a
// MeshRenderer, on the same isolation layer this tool masks its camera to.
//
// WHY THAT BROKE THIS TOOL, AND WHY THE FIX IS HERE. The control frame asserts the isolated layer is EMPTY.
// Objecting to real content is the control doing its job, but the honest reading of the failure is not
// "the layer is contaminated, refuse to run" - it is "a known neighbour is in the frame". Measured after the
// lineup tool began persisting its rig: the control frame went from 0 to 9023 non-background pixels and this
// tool failed every run with "something outside this tool is on layer 31", which was true but unhelpful.
// So the neighbour is switched OFF for the duration of the run and switched back ON afterwards.
//
// NOTHING IS DELETED AND NOTHING IS SAVED. This tool never writes the rig scene on a run that opens an
// existing one, so the switch-off would be discarded with the scene anyway; the restore exists for the run
// that CREATES the scene and saves it, where a deactivated neighbour would otherwise persist to disk.
//
// THE COUPLING IS BY NAME, AND THAT IS DELIBERATE. "Slot_* under the rig root" is the naming contract the
// lineup tool writes (CivilianLineupTool.Subject.cs builds "Slot_" + index + "_" + label). Matching anything
// broader - every renderer on the layer, say - would mean guessing which object belongs to whom, and hiding
// something that is not ours.

using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace Zombera.Editor
{
    public static partial class CivilianRenderCheck
    {
        /// <summary>The prefix CivilianLineupTool gives each step's rig root under PreviewRig.</summary>
        private const string LineupSlotPrefix = "Slot_";

        /// <summary>
        ///     Switches off the lineup tool's slot roots - this tool's neighbours on the shared isolation layer -
        ///     and returns exactly what it switched off, so the run can put them back.
        /// </summary>
        private static List<GameObject> HideLineupSlots(Transform rig, StringBuilder log)
        {
            var hidden = new List<GameObject>(4);
            if (rig == null) return hidden;

            for (var i = 0; i < rig.childCount; i++)
            {
                var child = rig.GetChild(i);
                if (!child.name.StartsWith(LineupSlotPrefix, StringComparison.Ordinal)) continue;
                if (!child.gameObject.activeSelf) continue;

                child.gameObject.SetActive(false);
                hidden.Add(child.gameObject);
            }

            if (hidden.Count > 0)
                log.AppendLine("  switched off " + hidden.Count + " " + LineupSlotPrefix + "* rig root(s) from " +
                               "CivilianLineupTool: their labels sit on the same isolation layer and would " +
                               "otherwise be measured as content the control frame exists to rule out");

            return hidden;
        }

        /// <summary>Puts the neighbours back exactly as they were found. Null and destroyed entries are skipped.</summary>
        private static void RestoreLineupSlots(List<GameObject> hidden)
        {
            if (hidden == null) return;

            for (var i = 0; i < hidden.Count; i++)
                if (hidden[i] != null)
                    hidden[i].SetActive(true);
        }
    }
}
#endif

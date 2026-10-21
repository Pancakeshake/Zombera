// ProbeRepaintItemPipeline.cs
// Forces the Item Pipeline window to repaint so its OnGUI runs once, then reports how many windows were found.
//
// Unity has no CLI screenshot of an EditorWindow, so this is the available check on the drawing code: if a layout call is
// unbalanced or a rect is wrong, OnGUI throws and the exception lands in Editor.log on the next repaint.
using UnityEditor;
using UnityEngine;
using Zombera.Editor;

public static class ProbeRepaintItemPipeline
{
    public static string Run()
    {
        var windows = Resources.FindObjectsOfTypeAll<ItemPipelineWindow>();
        for (var i = 0; i < windows.Length; i++)
        {
            windows[i].Repaint();
            windows[i].Focus();
        }

        return windows.Length + " ItemPipelineWindow(s) repainted";
    }
}

#if UNITY_EDITOR
// WorldHudV3Skin.Layout.cs
//
// RectTransform, LayoutElement and HorizontalLayoutGroup writes. Every helper compares first, so a second
// run records nothing. The design frame is converted per axis because the live CanvasScaler stays 1920x1080.

using System;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace Zombera.Editor.HudPreview
{
    public static partial class WorldHudV3Skin
    {
        private const float DesignWidth = 1672f;
        private const float DesignHeight = 940f;

        private static void SetDesignRect(PatchContext context, string path, WorldHudV3Element element)
        {
            if (element == null) return;
            var anchor = WorldHudV3Layout.AnchorOf(element);
            var sx = context.ScaleX;
            var sy = context.ScaleY;

            switch (anchor)
            {
                case "TL":
                    SetCornerRect(context, path, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f),
                        new Vector2(element.x * sx, -element.y * sy),
                        new Vector2(element.w * sx, element.h * sy), element.rot);
                    return;
                case "TR":
                    SetCornerRect(context, path, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(1f, 1f),
                        new Vector2(-(DesignWidth - element.x - element.w) * sx, -element.y * sy),
                        new Vector2(element.w * sx, element.h * sy), element.rot);
                    return;
                case "BL":
                    SetCornerRect(context, path, new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(0f, 0f),
                        new Vector2(element.x * sx, (DesignHeight - element.y - element.h) * sy),
                        new Vector2(element.w * sx, element.h * sy), element.rot);
                    return;
                case "BR":
                    SetCornerRect(context, path, new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(1f, 0f),
                        new Vector2(-(DesignWidth - element.x - element.w) * sx,
                            (DesignHeight - element.y - element.h) * sy),
                        new Vector2(element.w * sx, element.h * sy), element.rot);
                    return;
                case "T":
                    SetCornerRect(context, path, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
                        new Vector2(0.5f, 1f),
                        new Vector2((element.x + element.w * 0.5f - DesignWidth * 0.5f) * sx, -element.y * sy),
                        new Vector2(element.w * sx, element.h * sy), element.rot);
                    return;
                case "B":
                    SetCornerRect(context, path, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f),
                        new Vector2(0.5f, 0f),
                        new Vector2((element.x + element.w * 0.5f - DesignWidth * 0.5f) * sx,
                            (DesignHeight - element.y - element.h) * sy),
                        new Vector2(element.w * sx, element.h * sy), element.rot);
                    return;
                case "TS":
                    SetStretchRect(context, path, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f),
                        new Vector2(element.x * sx, -(element.y + element.h) * sy),
                        new Vector2(-(DesignWidth - element.x - element.w) * sx, -element.y * sy), element.rot);
                    return;
                case "BS":
                    SetStretchRect(context, path, new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0.5f, 0f),
                        new Vector2(element.x * sx, (DesignHeight - element.y - element.h) * sy),
                        new Vector2(-(DesignWidth - element.x - element.w) * sx,
                            (DesignHeight - element.y) * sy), element.rot);
                    return;
                case "FILL":
                    SetStretchRect(context, path, Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f),
                        new Vector2(element.x * sx, (DesignHeight - element.y - element.h) * sy),
                        new Vector2(-(DesignWidth - element.x - element.w) * sx, -element.y * sy), element.rot);
                    return;
                default:
                    context.Error("unknown anchor '" + anchor + "' for " + element.name);
                    return;
            }
        }

        private static void SetCornerRect(PatchContext context, string path, Vector2 min, Vector2 max,
            Vector2 pivot, Vector2 position, Vector2 size, float rotation)
        {
            var rect = FindRect(context, path);
            if (rect == null) return;

            var angle = Mathf.DeltaAngle(rect.localEulerAngles.z, rotation);
            if (Vector2.Distance(rect.anchorMin, min) < 0.00001f
                && Vector2.Distance(rect.anchorMax, max) < 0.00001f
                && Vector2.Distance(rect.pivot, pivot) < 0.00001f
                && Vector2.Distance(rect.anchoredPosition, position) < 0.01f
                && Vector2.Distance(rect.sizeDelta, size) < 0.01f
                && Mathf.Abs(angle) < 0.01f) return;

            var before = RectText(rect);
            rect.anchorMin = min;
            rect.anchorMax = max;
            rect.pivot = pivot;
            rect.anchoredPosition = position;
            rect.sizeDelta = size;
            rect.localEulerAngles = new Vector3(0f, 0f, rotation);
            context.Change(path, "RectTransform", before, RectText(rect));
        }

        private static void SetStretchRect(PatchContext context, string path, Vector2 min, Vector2 max,
            Vector2 pivot, Vector2 offsetMin, Vector2 offsetMax, float rotation)
        {
            var rect = FindRect(context, path);
            if (rect == null) return;

            var angle = Mathf.DeltaAngle(rect.localEulerAngles.z, rotation);
            if (Vector2.Distance(rect.anchorMin, min) < 0.00001f
                && Vector2.Distance(rect.anchorMax, max) < 0.00001f
                && Vector2.Distance(rect.pivot, pivot) < 0.00001f
                && Vector2.Distance(rect.offsetMin, offsetMin) < 0.01f
                && Vector2.Distance(rect.offsetMax, offsetMax) < 0.01f
                && Mathf.Abs(angle) < 0.01f) return;

            var before = RectText(rect);
            rect.anchorMin = min;
            rect.anchorMax = max;
            rect.pivot = pivot;
            rect.offsetMin = offsetMin;
            rect.offsetMax = offsetMax;
            rect.localEulerAngles = new Vector3(0f, 0f, rotation);
            context.Change(path, "RectTransform", before, RectText(rect));
        }

        private static void SetCardRect(PatchContext context, string path, WorldHudV3Element card, WorldHudV3Element element)
        {
            if (card == null || element == null) return;
            SetCornerRect(context, path, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2((element.x - card.x) * context.ScaleX, -(element.y - card.y) * context.ScaleY),
                new Vector2(element.w * context.ScaleX, element.h * context.ScaleY), element.rot);
        }

        private static void SetRegion(PatchContext context, string path, Vector2 min, Vector2 max)
        {
            var rect = FindRect(context, path);
            if (rect == null) return;

            if (Vector2.Distance(rect.anchorMin, min) < 0.00001f
                && Vector2.Distance(rect.anchorMax, max) < 0.00001f
                && Vector2.Distance(rect.offsetMin, Vector2.zero) < 0.01f
                && Vector2.Distance(rect.offsetMax, Vector2.zero) < 0.01f) return;

            var before = RectText(rect);
            rect.anchorMin = min;
            rect.anchorMax = max;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
            context.Change(path, "RectTransform", before, RectText(rect));
        }

        private static void SetBottomStripRect(PatchContext context, WorldHudV3Element first, WorldHudV3Element last)
        {
            if (first == null || last == null) return;
            var left = first.x * context.ScaleX;
            var bottom = (DesignHeight - last.y - last.h) * context.ScaleY;
            var width = (last.x + last.w - first.x) * context.ScaleX;
            var height = first.h * context.ScaleY;
            SetCornerRect(context, "BottomBar/PortraitStrip", Vector2.zero, Vector2.zero, Vector2.zero,
                new Vector2(left, bottom), new Vector2(width, height), 0f);
        }

        private static void SetLayoutElement(PatchContext context, string path, float width, float height)
        {
            var rect = FindRect(context, path);
            if (rect == null) return;

            var element = rect.GetComponent<LayoutElement>();
            if (element == null)
            {
                element = rect.gameObject.AddComponent<LayoutElement>();
                context.Create(path, "LayoutElement", "added for the v3 size");
            }

            if (Mathf.Approximately(element.minWidth, width)
                && Mathf.Approximately(element.preferredWidth, width)
                && Mathf.Approximately(element.flexibleWidth, 0f)
                && Mathf.Approximately(element.minHeight, height)
                && Mathf.Approximately(element.preferredHeight, height)
                && Mathf.Approximately(element.flexibleHeight, 0f)) return;

            var before = "min=(" + element.minWidth.ToString("0.00") + "," + element.minHeight.ToString("0.00")
                         + ") preferred=(" + element.preferredWidth.ToString("0.00") + ","
                         + element.preferredHeight.ToString("0.00") + ")";
            element.minWidth = width;
            element.preferredWidth = width;
            element.flexibleWidth = 0f;
            element.minHeight = height;
            element.preferredHeight = height;
            element.flexibleHeight = 0f;
            context.Change(path, "LayoutElement", before,
                "min=(" + width.ToString("0.00") + "," + height.ToString("0.00") + ") preferred=("
                + width.ToString("0.00") + "," + height.ToString("0.00") + ")");
        }

        private static void SetGroup(PatchContext context, string path, float spacing, int left, int right,
            int top, int bottom, TextAnchor alignment)
        {
            var rect = FindRect(context, path);
            if (rect == null) return;

            var group = rect.GetComponent<HorizontalLayoutGroup>();
            if (group == null)
            {
                context.Error("missing HorizontalLayoutGroup on " + path);
                return;
            }

            if (Mathf.Approximately(group.spacing, spacing)
                && group.padding.left == left && group.padding.right == right
                && group.padding.top == top && group.padding.bottom == bottom
                && group.childAlignment == alignment
                && group.childControlWidth && group.childControlHeight
                && !group.childForceExpandWidth && !group.childForceExpandHeight) return;

            var before = "spacing=" + group.spacing.ToString("0.00") + " padding=(" + group.padding.left + ","
                         + group.padding.right + "," + group.padding.top + "," + group.padding.bottom
                         + ") align=" + group.childAlignment;
            group.spacing = spacing;
            group.padding = new RectOffset(left, right, top, bottom);
            group.childAlignment = alignment;
            group.childControlWidth = true;
            group.childControlHeight = true;
            group.childForceExpandWidth = false;
            group.childForceExpandHeight = false;
            context.Change(path, "HorizontalLayoutGroup", before,
                "spacing=" + spacing.ToString("0.00") + " padding=(" + left + "," + right + "," + top + ","
                + bottom + ") align=" + alignment);
        }

        private static void SetRotation(PatchContext context, string path, float rotation)
        {
            var rect = FindRect(context, path);
            if (rect == null) return;
            var angle = Mathf.DeltaAngle(rect.localEulerAngles.z, rotation);
            if (Mathf.Abs(angle) < 0.01f) return;

            var before = rect.localEulerAngles.z.ToString("0.0");
            rect.localEulerAngles = new Vector3(0f, 0f, rotation);
            context.Change(path, "RectTransform.localEulerAngles.z", before, rotation.ToString("0.0"));
        }

        private static RectTransform FindRect(PatchContext context, string path)
        {
            var found = context.Find(path) as RectTransform;
            if (found != null) return found;
            context.Error("missing node: " + path);
            return null;
        }

        internal static string RectText(RectTransform rect)
        {
            return "anchors=(" + rect.anchorMin.x.ToString("0.0000") + "," + rect.anchorMin.y.ToString("0.0000")
                   + ")-(" + rect.anchorMax.x.ToString("0.0000") + "," + rect.anchorMax.y.ToString("0.0000")
                   + ") size=(" + rect.sizeDelta.x.ToString("0.00") + "," + rect.sizeDelta.y.ToString("0.00")
                   + ") pos=(" + rect.anchoredPosition.x.ToString("0.00") + ","
                   + rect.anchoredPosition.y.ToString("0.00") + ") rot="
                   + rect.localEulerAngles.z.ToString("0.0");
        }
    }
}
#endif

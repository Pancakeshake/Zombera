using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Text;
namespace AgentScripts
{
    public sealed class MaterialJsonTexture
    {
        public string Name; public bool Null; public int Width, Height;
        public string GraphicsFormat; public bool IsDataSRGB;
    }
    public sealed class MaterialJsonProperty
    {
        public string Name, Type, Kind;
        public float Number; public int Integer; public float[] Vector;
        public MaterialJsonTexture Texture;
    }
    public sealed class MaterialJsonState
    {
        public string ShaderName; public int RenderQueue;
        public string[] Keywords = new string[0], EnabledKeywords = new string[0];
        public int GlobalIlluminationFlags; public bool EnableInstancing, DoubleSidedGI;
    }
    public sealed class MaterialJsonMaterial
    {
        public int RendererIndex, MaterialIndex; public string Side, MaterialName;
        public MaterialJsonState State; public MaterialJsonProperty[] Properties = new MaterialJsonProperty[0];
    }
    public sealed class MaterialJsonDifference
    {
        public string Kind, Name, Type, Before, After;
    }
    public sealed class MaterialJsonDiff
    {
        public int RendererIndex, MaterialIndex; public string Before, After;
        public MaterialJsonDifference[] Differences = new MaterialJsonDifference[0];
    }
    public sealed class MaterialJsonTwin
    {
        public string TwinId; public bool BeforeFound, AfterFound;
        public MaterialJsonMaterial[] Before = new MaterialJsonMaterial[0], After = new MaterialJsonMaterial[0];
        public MaterialJsonDiff[] Diffs = new MaterialJsonDiff[0];
    }
    public sealed class MaterialJsonReport
    {
        public bool Ok; public string Error, OutputPath; public bool DiffEmpty;
        public int MaterialCount, DifferenceCount;
        public string[] Twins = new string[0]; public MaterialJsonTwin[] Results = new MaterialJsonTwin[0];
    }
    /// <summary>Pure before/after material diff; infected-only names and the shader name are ignored.</summary>
    public static class MaterialDiff
    {
        public static bool IsIgnored(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            if (name == "_InfectedMask" || name == "_InfectedSeed" || name == "_HueJitter" || name == "_WetSheen" || name == "_PulseStrength") return true;
            return name.StartsWith("_Vein", StringComparison.Ordinal) || name.StartsWith("_Bruise", StringComparison.Ordinal) || name.StartsWith("_Wound", StringComparison.Ordinal);
        }
        public static MaterialJsonDiff Compare(MaterialJsonMaterial before, MaterialJsonMaterial after)
        {
            var first = before ?? after; var diff = new MaterialJsonDiff {
                RendererIndex = first == null ? -1 : first.RendererIndex, MaterialIndex = first == null ? -1 : first.MaterialIndex,
                Before = before == null ? null : before.MaterialName, After = after == null ? null : after.MaterialName, Differences = new MaterialJsonDifference[0] };
            var list = new List<MaterialJsonDifference>();
            if (before == null || after == null) Add(list, "material", "missing", string.Empty, before == null ? "<missing>" : "present", after == null ? "<missing>" : "present");
            else { CompareState(list, before.State, after.State); CompareProperties(list, before.Properties, after.Properties); }
            diff.Differences = list.ToArray(); return diff;
        }
        private static void CompareState(List<MaterialJsonDifference> list, MaterialJsonState before, MaterialJsonState after)
        {
            if (before == null || after == null) { if (before != after) Add(list, "state", "state", string.Empty, before == null ? "<missing>" : "present", after == null ? "<missing>" : "present"); return; }
            if (before.RenderQueue != after.RenderQueue) Add(list, "state", "renderQueue", "int", Int(before.RenderQueue), Int(after.RenderQueue));
            CompareSet(list, "shaderKeywords", before.Keywords, after.Keywords); CompareSet(list, "enabledKeywords", before.EnabledKeywords, after.EnabledKeywords);
            if (before.GlobalIlluminationFlags != after.GlobalIlluminationFlags) Add(list, "state", "globalIlluminationFlags", "int", Int(before.GlobalIlluminationFlags), Int(after.GlobalIlluminationFlags));
            if (before.EnableInstancing != after.EnableInstancing) Add(list, "state", "enableInstancing", "bool", Bool(before.EnableInstancing), Bool(after.EnableInstancing));
            if (before.DoubleSidedGI != after.DoubleSidedGI) Add(list, "state", "doubleSidedGI", "bool", Bool(before.DoubleSidedGI), Bool(after.DoubleSidedGI));
        }
        private static void CompareSet(List<MaterialJsonDifference> list, string name, string[] before, string[] after)
        {
            var first = SetText(before); var second = SetText(after);
            if (!string.Equals(first, second, StringComparison.Ordinal)) Add(list, "state", name, "keywords", first, second);
        }
        private static void CompareProperties(List<MaterialJsonDifference> list, MaterialJsonProperty[] before, MaterialJsonProperty[] after)
        {
            if (before == null) before = new MaterialJsonProperty[0]; if (after == null) after = new MaterialJsonProperty[0];
            var matched = new bool[after.Length];
            for (var i = 0; i < before.Length; i++)
            {
                var property = before[i]; if (property == null || IsIgnored(property.Name)) continue;
                var index = IndexOf(after, property.Name);
                if (index < 0) { Add(list, "property", property.Name, property.Type, ValueText(property), "<missing>"); continue; }
                matched[index] = true; var other = ValueText(after[index]); var mine = ValueText(property);
                if (!string.Equals(mine, other, StringComparison.Ordinal)) Add(list, "property", property.Name, property.Type, mine, other);
            }
            for (var i = 0; i < after.Length; i++)
            { var property = after[i]; if (property == null || matched[i] || IsIgnored(property.Name)) continue; Add(list, "property", property.Name, property.Type, "<missing>", ValueText(property)); }
        }
        private static int IndexOf(MaterialJsonProperty[] values, string name)
        {
            for (var i = 0; i < values.Length; i++) if (values[i] != null && string.Equals(values[i].Name, name, StringComparison.Ordinal)) return i;
            return -1;
        }
        private static string ValueText(MaterialJsonProperty property)
        {
            if (property == null) return "null";
            if (property.Kind == "float" || property.Kind == "range") return Number(property.Number);
            if (property.Kind == "int") return Int(property.Integer);
            if (property.Kind == "color" || property.Kind == "vector") return Vector(property.Vector);
            if (property.Kind == "texture") return Texture(property.Texture);
            return property.Kind ?? "unknown";
        }
        private static string Texture(MaterialJsonTexture texture)
        {
            if (texture == null || texture.Null) return "null";
            return (texture.Name ?? string.Empty) + "|" + texture.Width + "x" + texture.Height + "|" + (texture.GraphicsFormat ?? string.Empty) + "|" + (texture.IsDataSRGB ? "srgb" : "linear");
        }
        private static string Vector(float[] values)
        {
            if (values == null) return "null"; var sb = new StringBuilder(); sb.Append('[');
            for (var i = 0; i < values.Length; i++) { if (i > 0) sb.Append(','); sb.Append(Number(values[i])); }
            return sb.Append(']').ToString();
        }
        private static string SetText(string[] values)
        {
            if (values == null) return string.Empty; var copy = (string[])values.Clone(); Array.Sort(copy, StringComparer.Ordinal); return string.Join(",", copy);
        }
        private static string Int(int value) => value.ToString(CultureInfo.InvariantCulture);
        private static string Bool(bool value) => value ? "true" : "false";
        private static string Number(float value) => float.IsNaN(value) || float.IsInfinity(value) ? "0" : value.ToString("R", CultureInfo.InvariantCulture);
        private static void Add(List<MaterialJsonDifference> list, string kind, string name, string type, string before, string after)
        { list.Add(new MaterialJsonDifference { Kind = kind, Name = name, Type = type ?? string.Empty, Before = before ?? string.Empty, After = after ?? string.Empty }); }
    }
    /// <summary>StringBuilder JSON writer for the material dump; no Unity types.</summary>
    public static class MaterialJsonWriter
    {
        public static string Build(MaterialJsonReport report)
        {
            if (report == null) report = new MaterialJsonReport(); report.Error = report.Error ?? string.Empty;
            report.Ok = string.IsNullOrEmpty(report.Error); var sb = new StringBuilder(4096); WriteObject(sb, report); return sb.ToString();
        }
        private static void WriteValue(StringBuilder sb, object value)
        {
            if (value == null) { sb.Append("null"); return; }
            if (value is string text) { WriteString(sb, text); return; }
            if (value is bool flag) { sb.Append(flag ? "true" : "false"); return; }
            if (value is float number) { sb.Append(Number(number)); return; }
            if (value is int integer) { sb.Append(integer.ToString(CultureInfo.InvariantCulture)); return; }
            if (value is Array array) { WriteArray(sb, array); return; }
            WriteObject(sb, value);
        }
        private static void WriteArray(StringBuilder sb, Array values)
        {
            sb.Append('['); for (var i = 0; i < values.Length; i++)
            { if (i > 0) sb.Append(','); WriteValue(sb, values.GetValue(i)); } sb.Append(']');
        }
        private static void WriteObject(StringBuilder sb, object value)
        {
            sb.Append('{'); var fields = value.GetType().GetFields(BindingFlags.Public | BindingFlags.Instance);
            for (var i = 0; i < fields.Length; i++)
            { if (i > 0) sb.Append(','); WriteString(sb, Camel(fields[i].Name)); sb.Append(':'); WriteValue(sb, fields[i].GetValue(value)); } sb.Append('}');
        }
        private static void WriteString(StringBuilder sb, string value)
        {
            if (value == null) { sb.Append("null"); return; }
            sb.Append('"'); for (var i = 0; i < value.Length; i++) sb.Append(Escape(value[i])); sb.Append('"');
        }
        private static string Escape(char c)
        {
            switch (c)
            {
                case '"': return "\\\""; case '\\': return "\\\\"; case '\b': return "\\b"; case '\f': return "\\f";
                case '\n': return "\\n"; case '\r': return "\\r"; case '\t': return "\\t";
                default: return c < ' ' ? "\\u" + ((int)c).ToString("x4", CultureInfo.InvariantCulture) : c.ToString();
            }
        }
        private static string Camel(string name) => string.IsNullOrEmpty(name) ? name : char.ToLowerInvariant(name[0]) + name.Substring(1);
        private static string Number(float value) => float.IsNaN(value) || float.IsInfinity(value) ? "0" : value.ToString("R", CultureInfo.InvariantCulture);
    }
}
#if !VFXP6_PURE_TEST
namespace AgentScripts
{
    using System.IO;
    using UnityEditor;
    using UnityEngine;
    using UnityEngine.Rendering;
    using UnityEngine.SceneManagement;
    /// <summary>P6i read-only material dump: every before/after material plus an ignored-name diff.</summary>
    public static class VfxSkinMaterialDump
    {
        private const string PreviewRoot = "~InfectedPreview";
        private const string ArtifactFolder = @"A:\Zombera\artifacts\vfx\p6";
        private const string OutputPath = ArtifactFolder + @"\materials.json";
        private static readonly string[] Twins = {
            "Zombie_HumanMale_20261027", "Zombie_HumanMale_20261028", "Zombie_HumanMale_20261029",
            "Zombie_HumanFemale_20262027", "Zombie_HumanFemale_20262028", "Zombie_HumanFemale_20262029"
        };
        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false);
        public static string Dump()
        {
            var report = new MaterialJsonReport { Error = string.Empty, OutputPath = OutputPath, Twins = Twins, Results = new MaterialJsonTwin[Twins.Length] };
            var guard = Guard(); if (guard != null) return Fail(report, guard);
            var root = FindRoot(PreviewRoot); if (root == null) return Fail(report, "missing root " + PreviewRoot);
            try
            {
                Directory.CreateDirectory(ArtifactFolder);
                for (var i = 0; i < Twins.Length; i++)
                { var before = Child(root, Twins[i] + "_before"); var after = Child(root, Twins[i] + "_after"); report.Results[i] = DumpTwin(before, after, Twins[i]); }
                Count(report); var json = MaterialJsonWriter.Build(report); File.WriteAllText(OutputPath, json, Utf8); return json;
            }
            catch (Exception exception) { return Fail(report, Describe(exception)); }
        }
        private static MaterialJsonTwin DumpTwin(GameObject before, GameObject after, string twinId)
        {
            var twin = new MaterialJsonTwin { TwinId = twinId, BeforeFound = before != null, AfterFound = after != null };
            if (before == null || after == null) return twin;
            twin.Before = MaterialsOf(before, "before"); twin.After = MaterialsOf(after, "after"); var diffs = new List<MaterialJsonDiff>();
            for (var i = 0; i < twin.Before.Length; i++)
            { var match = Find(twin.After, twin.Before[i].RendererIndex, twin.Before[i].MaterialIndex); Add(diffs, MaterialDiff.Compare(twin.Before[i], match)); }
            for (var i = 0; i < twin.After.Length; i++)
                if (Find(twin.Before, twin.After[i].RendererIndex, twin.After[i].MaterialIndex) == null) Add(diffs, MaterialDiff.Compare(null, twin.After[i]));
            twin.Diffs = diffs.ToArray(); return twin;
        }
        private static void Add(List<MaterialJsonDiff> diffs, MaterialJsonDiff diff)
        { if (diff != null && diff.Differences.Length > 0) diffs.Add(diff); }
        private static MaterialJsonMaterial Find(MaterialJsonMaterial[] values, int renderer, int material)
        {
            for (var i = 0; i < values.Length; i++)
                if (values[i].RendererIndex == renderer && values[i].MaterialIndex == material) return values[i];
            return null;
        }
        private static MaterialJsonMaterial[] MaterialsOf(GameObject target, string side)
        {
            var renderers = target.GetComponentsInChildren<Renderer>(true); var list = new List<MaterialJsonMaterial>();
            for (var r = 0; r < renderers.Length; r++)
            { var materials = renderers[r].sharedMaterials;
                for (var m = 0; m < materials.Length; m++) list.Add(ReadMaterial(r, m, materials[m], side)); }
            return list.ToArray();
        }
        private static MaterialJsonMaterial ReadMaterial(int renderer, int index, Material material, string side)
        {
            var entry = new MaterialJsonMaterial { RendererIndex = renderer, MaterialIndex = index, Side = side,
                MaterialName = material == null ? string.Empty : material.name, State = null, Properties = new MaterialJsonProperty[0] };
            if (material == null || material.shader == null) return entry;
            var shader = material.shader;
            entry.State = new MaterialJsonState { ShaderName = shader.name, RenderQueue = material.renderQueue,
                Keywords = material.shaderKeywords ?? new string[0], EnabledKeywords = EnabledKeywords(material),
                GlobalIlluminationFlags = (int)material.globalIlluminationFlags, EnableInstancing = material.enableInstancing, DoubleSidedGI = material.doubleSidedGI };
            var properties = new List<MaterialJsonProperty>(shader.GetPropertyCount());
            for (var i = 0; i < shader.GetPropertyCount(); i++) properties.Add(ReadProperty(material, shader, i));
            entry.Properties = properties.ToArray(); return entry;
        }
        private static string[] EnabledKeywords(Material material)
        {
            var keywords = material.enabledKeywords; var list = new List<string>();
            if (keywords == null) return list.ToArray();
            for (var i = 0; i < keywords.Length; i++) list.Add(keywords[i].name);
            return list.ToArray();
        }
        private static MaterialJsonProperty ReadProperty(Material material, Shader shader, int index)
        {
            var name = shader.GetPropertyName(index); var type = shader.GetPropertyType(index);
            var property = new MaterialJsonProperty { Name = name, Type = type.ToString(), Kind = KindOf(type) };
            switch (type)
            {
                case ShaderPropertyType.Float: property.Number = material.GetFloat(name); break;
                case ShaderPropertyType.Range: property.Number = material.GetFloat(name); break;
                case ShaderPropertyType.Int: property.Integer = material.GetInt(name); break;
                case ShaderPropertyType.Color: property.Vector = ToArray(material.GetColor(name)); break;
                case ShaderPropertyType.Vector: property.Vector = ToArray(material.GetVector(name)); break;
                case ShaderPropertyType.Texture: property.Texture = ReadTexture(material.GetTexture(name)); break;
            }
            return property;
        }
        private static string KindOf(ShaderPropertyType type)
        {
            if (type == ShaderPropertyType.Float) return "float";
            if (type == ShaderPropertyType.Range) return "range";
            if (type == ShaderPropertyType.Int) return "int";
            if (type == ShaderPropertyType.Color) return "color";
            if (type == ShaderPropertyType.Vector) return "vector";
            if (type == ShaderPropertyType.Texture) return "texture";
            return type.ToString();
        }
        private static MaterialJsonTexture ReadTexture(Texture texture)
        {
            if (texture == null) return new MaterialJsonTexture { Name = string.Empty, Null = true, GraphicsFormat = "None" };
            return new MaterialJsonTexture { Name = texture.name, Null = false, Width = texture.width, Height = texture.height,
                GraphicsFormat = texture.graphicsFormat.ToString(), IsDataSRGB = texture.isDataSRGB };
        }
        private static float[] ToArray(Color value) => new[] {value.r, value.g, value.b, value.a};
        private static float[] ToArray(Vector4 value) => new[] {value.x, value.y, value.z, value.w};
        private static void Count(MaterialJsonReport report)
        {
            var materials = 0; var differences = 0;
            for (var i = 0; i < report.Results.Length; i++)
            { var twin = report.Results[i]; if (twin == null) continue; materials += twin.Before.Length + twin.After.Length;
                for (var d = 0; d < twin.Diffs.Length; d++) differences += twin.Diffs[d].Differences.Length; }
            report.MaterialCount = materials; report.DifferenceCount = differences; report.DiffEmpty = differences == 0;
        }
        private static string Guard()
        {
            if (Application.isPlaying || EditorApplication.isPlayingOrWillChangePlaymode) return "dump requires edit mode (not playing)";
            if (EditorApplication.isCompiling || EditorApplication.isUpdating) return "dump requires a ready editor (not compiling)";
            return null;
        }
        private static string Fail(MaterialJsonReport report, string message)
        {
            report.Error = message; var json = MaterialJsonWriter.Build(report);
            Directory.CreateDirectory(ArtifactFolder); File.WriteAllText(OutputPath, json, Utf8); return json;
        }
        private static GameObject Child(GameObject root, string name)
        { var child = root.transform.Find(name); return child == null ? null : child.gameObject; }
        private static GameObject FindRoot(string name)
        {
            var roots = RootObjects();
            for (var i = 0; i < roots.Length; i++) if (string.Equals(roots[i].name, name, StringComparison.Ordinal)) return roots[i];
            return null;
        }
        private static GameObject[] RootObjects()
        {
            var roots = new List<GameObject>(16);
            for (var s = 0; s < SceneManager.sceneCount; s++)
            { var scene = SceneManager.GetSceneAt(s); if (scene.isLoaded) roots.AddRange(scene.GetRootGameObjects()); }
            return roots.ToArray();
        }
        private static string Describe(Exception exception) => exception.GetType().Name + ": " + exception.Message;
    }
}
#endif

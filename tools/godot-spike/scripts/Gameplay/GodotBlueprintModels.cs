// GodotBlueprintModels.cs — P7 RimWorld-style base-building data contracts:
// buildable piece recipes (ingredients, work time, min skill), quality tiers (Awful..Masterwork)
// with HP multipliers & color badges, skill-driven failure/quality rolls, and live blueprint state.

using System;
using System.Collections.Generic;
using System.Text;
using Godot;

namespace Zombera.GodotSpike
{
    public readonly record struct BlueprintIngredient(string MaterialId, string DisplayName, int RequiredCount);

    public sealed class BlueprintRecipe
    {
        public string PieceId { get; init; } = "wall";
        public string DisplayName { get; init; } = "Wood Wall";
        public Vector3 Size { get; init; } = new(3.2f, 2.4f, 0.45f);
        public float WorkSeconds { get; init; } = 4.5f;
        public int MinSkillLevel { get; init; }
        public float BaseHp { get; init; } = 220f;
        public bool UsesMetal { get; init; }
        public BlueprintIngredient[] Ingredients { get; init; } = Array.Empty<BlueprintIngredient>();
    }

    public enum BuildQuality
    {
        Awful = 0,
        Poor = 1,
        Normal = 2,
        Good = 3,
        Excellent = 4,
        Masterwork = 5
    }

    public enum BlueprintState
    {
        AwaitingMaterials = 0,
        Hauling = 1,
        Constructing = 2,
        Completed = 3,
        Failed = 4
    }

    public static class BuildQualityInfo
    {
        public static float HpMultiplier(BuildQuality quality) => quality switch
        {
            BuildQuality.Awful => 0.65f,
            BuildQuality.Poor => 0.82f,
            BuildQuality.Normal => 1.00f,
            BuildQuality.Good => 1.25f,
            BuildQuality.Excellent => 1.45f,
            BuildQuality.Masterwork => 1.65f,
            _ => 1.00f
        };

        public static string BadgeLabel(BuildQuality quality) => quality switch
        {
            BuildQuality.Awful => "AWFUL",
            BuildQuality.Poor => "POOR",
            BuildQuality.Normal => "NORMAL",
            BuildQuality.Good => "GOOD",
            BuildQuality.Excellent => "EXCELLENT",
            BuildQuality.Masterwork => "MASTERWORK",
            _ => "NORMAL"
        };

        public static Color BadgeColor(BuildQuality quality) => quality switch
        {
            BuildQuality.Awful => new Color(0.88f, 0.24f, 0.24f),
            BuildQuality.Poor => new Color(0.86f, 0.56f, 0.24f),
            BuildQuality.Normal => new Color(0.86f, 0.85f, 0.80f),
            BuildQuality.Good => new Color(0.26f, 0.82f, 0.46f),
            BuildQuality.Excellent => new Color(0.28f, 0.72f, 0.96f),
            BuildQuality.Masterwork => new Color(0.96f, 0.78f, 0.22f),
            _ => Colors.White
        };

        public static Color StructureTint(BuildQuality quality, bool usesMetal)
        {
            var baseCol = usesMetal ? new Color(0.40f, 0.45f, 0.50f) : new Color(0.54f, 0.37f, 0.23f);
            return quality switch
            {
                BuildQuality.Awful => baseCol.Darkened(0.26f),
                BuildQuality.Poor => baseCol.Darkened(0.12f),
                BuildQuality.Good => baseCol.Lightened(0.08f),
                BuildQuality.Excellent => baseCol.Lerp(new Color(0.42f, 0.56f, 0.64f), 0.16f),
                BuildQuality.Masterwork => baseCol.Lerp(new Color(0.82f, 0.66f, 0.30f), 0.22f),
                _ => baseCol
            };
        }

        public static float ComputeFailureChance(int constructionSkill) =>
            Math.Clamp(0.32f - Math.Max(0, constructionSkill) * 0.025f, 0.02f, 0.32f);

        // Weighted quality roll driven by Construction skill level (0..20) and a uniform [0, 1) roll.
        public static BuildQuality RollQuality(int constructionSkill, double unitRoll)
        {
            var lv = Math.Clamp(constructionSkill, 0, 20);
            var r = Math.Clamp(unitRoll, 0.0, 0.999999);
            var mean = 1.35 + lv * 0.28; // Lv0 -> Poor/Normal, Lv4 -> Normal/Good, Lv10+ -> Good/Excellent/Masterwork
            var shift = (r - 0.50) * 2.80;
            var score = mean + shift;
            if (score < 0.75) return BuildQuality.Awful;
            if (score < 1.55) return BuildQuality.Poor;
            if (score < 2.55) return BuildQuality.Normal;
            if (score < 3.45) return BuildQuality.Good;
            if (score < 4.30) return BuildQuality.Excellent;
            return BuildQuality.Masterwork;
        }
    }

    public static class GodotBlueprintCatalog
    {
        public const string MatWoodPlanks = "wood_planks";
        public const string MatNails = "nails";
        public const string MatScrapMetal = "scrap_metal";

        private static readonly Dictionary<string, BlueprintRecipe> Recipes = BuildDefaultRecipes();

        public static IReadOnlyCollection<BlueprintRecipe> AllRecipes => Recipes.Values;

        public static void RegisterRecipe(BlueprintRecipe recipe)
        {
            if (recipe == null || string.IsNullOrWhiteSpace(recipe.PieceId)) return;
            Recipes[recipe.PieceId.Trim()] = recipe;
        }

        public static BlueprintRecipe GetRecipe(string pieceId)
        {
            if (!string.IsNullOrWhiteSpace(pieceId) && Recipes.TryGetValue(pieceId.Trim(), out var found))
                return found;
            return Recipes["wall"];
        }

        public static string FormatIngredients(string pieceId)
        {
            var r = GetRecipe(pieceId);
            var sb = new StringBuilder(96);
            sb.Append(r.DisplayName).Append(": ");
            for (var i = 0; i < r.Ingredients.Length; i++)
            {
                if (i > 0) sb.Append(", ");
                var ing = r.Ingredients[i];
                sb.Append(ing.RequiredCount).Append("x ").Append(ing.DisplayName);
            }
            if (r.MinSkillLevel > 0) sb.Append(" (Lv ").Append(r.MinSkillLevel).Append("+)");
            return sb.ToString();
        }

        public static string NormalizeMaterialId(string rawKey)
        {
            if (string.IsNullOrWhiteSpace(rawKey)) return "";
            var k = rawKey.Trim().ToLowerInvariant();
            if (k.Contains("wood") || k.Contains("plank") || k.Contains("timber") || k.Contains("log")) return MatWoodPlanks;
            if (k.Contains("nail") || k.Contains("screw") || k.Contains("fastener")) return MatNails;
            if (k.Contains("scrap") || k.Contains("metal") || k.Contains("steel") || k.Contains("iron")) return MatScrapMetal;
            return k;
        }

        public static ArrayMesh BuildBoxWireframeMesh(Vector3 size)
        {
            var hx = size.X * 0.5f; var hy = size.Y * 0.5f; var hz = size.Z * 0.5f;
            Vector3[] c =
            {
                new(-hx, -hy, -hz), new(hx, -hy, -hz), new(hx, -hy, hz), new(-hx, -hy, hz),
                new(-hx, hy, -hz), new(hx, hy, -hz), new(hx, hy, hz), new(-hx, hy, hz)
            };
            int[] edges = { 0,1, 1,2, 2,3, 3,0, 4,5, 5,6, 6,7, 7,4, 0,4, 1,5, 2,6, 3,7 };
            var verts = new Vector3[edges.Length];
            for (var i = 0; i < edges.Length; i++) verts[i] = c[edges[i]];
            var arrays = new Godot.Collections.Array();
            arrays.Resize((int)Mesh.ArrayType.Max);
            arrays[(int)Mesh.ArrayType.Vertex] = verts;
            var mesh = new ArrayMesh();
            mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Lines, arrays);
            return mesh;
        }

        public static StandardMaterial3D MakeBlueprintFillMat(Color col) => new()
        {
            AlbedoColor = col, Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            EmissionEnabled = true, Emission = new Color(col.R, col.G, col.B), EmissionEnergyMultiplier = 1.15f
        };

        public static StandardMaterial3D MakeBlueprintWireMat(Color col) => new()
        {
            AlbedoColor = col, ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            EmissionEnabled = true, Emission = col, EmissionEnergyMultiplier = 1.45f
        };

        private static Dictionary<string, BlueprintRecipe> BuildDefaultRecipes() => new(StringComparer.OrdinalIgnoreCase)
        {
            ["wall"] = new BlueprintRecipe
            {
                PieceId = "wall", DisplayName = "Wood Wall", Size = new Vector3(3.2f, 2.4f, 0.45f),
                WorkSeconds = 4.5f, MinSkillLevel = 0, BaseHp = 220f, UsesMetal = false,
                Ingredients = new[]
                {
                    new BlueprintIngredient(MatWoodPlanks, "Wood Planks", 4),
                    new BlueprintIngredient(MatNails, "Nails", 4)
                }
            },
            ["barricade"] = new BlueprintRecipe
            {
                PieceId = "barricade", DisplayName = "Timber Barricade", Size = new Vector3(2.6f, 1.35f, 0.65f),
                WorkSeconds = 3.2f, MinSkillLevel = 0, BaseHp = 180f, UsesMetal = true,
                Ingredients = new[]
                {
                    new BlueprintIngredient(MatWoodPlanks, "Wood Planks", 3),
                    new BlueprintIngredient(MatScrapMetal, "Scrap Metal", 2)
                }
            },
            ["floor"] = new BlueprintRecipe
            {
                PieceId = "floor", DisplayName = "Floor Deck", Size = new Vector3(3.2f, 0.25f, 3.2f),
                WorkSeconds = 3.6f, MinSkillLevel = 0, BaseHp = 160f, UsesMetal = false,
                Ingredients = new[]
                {
                    new BlueprintIngredient(MatWoodPlanks, "Wood Planks", 4),
                    new BlueprintIngredient(MatNails, "Nails", 2)
                }
            },
            ["watchtower"] = new BlueprintRecipe
            {
                PieceId = "watchtower", DisplayName = "Watchtower", Size = new Vector3(2.8f, 3.6f, 2.8f),
                WorkSeconds = 8.5f, MinSkillLevel = 2, BaseHp = 360f, UsesMetal = true,
                Ingredients = new[]
                {
                    new BlueprintIngredient(MatWoodPlanks, "Wood Planks", 10),
                    new BlueprintIngredient(MatNails, "Nails", 8),
                    new BlueprintIngredient(MatScrapMetal, "Scrap Metal", 4)
                }
            }
        };
    }

    public sealed class ActiveBuildBlueprint
    {
        public int Id { get; init; }
        public string PieceId { get; init; } = "wall";
        public BlueprintRecipe Recipe { get; init; } = GodotBlueprintCatalog.GetRecipe("wall");
        public Vector3 Position { get; set; }
        public float YawDeg { get; set; }
        public BlueprintState State { get; set; } = BlueprintState.AwaitingMaterials;
        public Dictionary<string, int> Delivered { get; } = new(StringComparer.OrdinalIgnoreCase);
        public float WorkProgress { get; set; }
        public string AssignedWorkerName { get; set; } = "";
        public int AssignedWorkerSkill { get; set; }
        public BuildQuality ResultQuality { get; set; } = BuildQuality.Normal;
        public float EffectiveHp { get; set; }

        public bool AreMaterialsComplete()
        {
            for (var i = 0; i < Recipe.Ingredients.Length; i++)
            {
                var ing = Recipe.Ingredients[i];
                if (!Delivered.TryGetValue(ing.MaterialId, out var have) || have < ing.RequiredCount) return false;
            }
            return true;
        }

        public string FormatChecklistText()
        {
            var title = Recipe.DisplayName.ToUpperInvariant();
            if (State == BlueprintState.Constructing)
            {
                var pct = Math.Clamp((int)MathF.Round(WorkProgress * 100f), 0, 100);
                var who = string.IsNullOrEmpty(AssignedWorkerName) ? "Builder" : AssignedWorkerName;
                return $"{title}\nBUILDING {pct}% ({who})";
            }
            if (State == BlueprintState.Completed)
            {
                var hpPct = (int)MathF.Round(BuildQualityInfo.HpMultiplier(ResultQuality) * 100f);
                return $"{title}\n[{BuildQualityInfo.BadgeLabel(ResultQuality)} · {hpPct}% HP]";
            }
            if (State == BlueprintState.Failed)
                return $"{title}\n[CONSTRUCTION FAILED]";

            var sb = new StringBuilder(96);
            sb.Append(title).Append(State == BlueprintState.Hauling ? " [HAULING]\n" : " [BLUEPRINT]\n");
            for (var i = 0; i < Recipe.Ingredients.Length; i++)
            {
                if (i > 0) sb.Append(" · ");
                var ing = Recipe.Ingredients[i];
                Delivered.TryGetValue(ing.MaterialId, out var have);
                sb.Append(ShortMaterialLabel(ing.DisplayName)).Append(' ').Append(have).Append('/').Append(ing.RequiredCount);
            }
            return sb.ToString();
        }

        private static string ShortMaterialLabel(string displayName) => displayName switch
        {
            "Wood Planks" => "Wood",
            "Scrap Metal" => "Scrap",
            _ => displayName
        };
    }

    public readonly record struct BlueprintBuildSelfTest(
        bool Ok, int PlacedCount, bool HaulOk, bool ConstructOk,
        bool QualityRollOk, bool FailureRollOk, bool CancelOk, string Detail)
    {
        public string FormatSmokeLine() =>
            $"[BlueprintBuild] SelfTest={(Ok ? "PASS" : "FAIL")} Placed={PlacedCount} Haul={HaulOk} " +
            $"Construct={ConstructOk} Quality={QualityRollOk} FailRoll={FailureRollOk} Cancel={CancelOk}" +
            (string.IsNullOrEmpty(Detail) ? "" : $" ({Detail})");
    }
}

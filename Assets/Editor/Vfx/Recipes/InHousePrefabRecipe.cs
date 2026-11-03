using System;
using UnityEditor;
using UnityEngine;

namespace Zombera.Vfx.Editor
{
    /// <summary>Builds the Near/Mid/Far prefabs for each catalog entry. Explosions are flash + ring + chunks.</summary>
    public static class InHousePrefabRecipe
    {
        public const string MidSuffix = "_Mid";
        public const string FarSuffix = "_Far";

        public static GameObject Create(
            InHouseEffect effect,
            int burst,
            string suffix,
            Material[] materials)
        {
            var farOnly = suffix == FarSuffix;
            var objectName = "VFX_" + effect.Name + suffix;
            var root = new GameObject(objectName);
            if (IsExplosion(effect) && !farOnly)
            {
                AddExplosionSystems(root, effect, burst, materials);
            }
            else
            {
                AddSystem(
                    root,
                    objectName,
                    materials[(int)effect.Texture],
                    effect,
                    burst,
                    farOnly ? 0f : effect.StartSpeed,
                    effect.StartSize);
                if (!farOnly && effect.KeyId == "rts.levelup") AddLevelUpColumn(root, effect, materials);
            }

            var prefab = PrefabUtility.SaveAsPrefabAsset(root, PrefabPath(effect, suffix));
            UnityEngine.Object.DestroyImmediate(root);
            return prefab;
        }

        public static string PrefabPath(InHouseEffect effect, string suffix)
        {
            return VfxRecipeUtility.PrefabRoot + "/VFX_" + effect.Name + suffix + ".prefab";
        }

        private static void AddExplosionSystems(GameObject root, InHouseEffect effect, int burst, Material[] materials)
        {
            var flash = AddSystem(
                root, "Flash", materials[(int)InHouseTexture.Flash], effect, Mathf.Max(1, burst / 8),
                0f, effect.StartSize);
            var flashMain = flash.main;
            flashMain.startLifetime = 0.28f;
            flashMain.startColor = ToColor(effect.Color);

            var ringEffect = new InHouseEffect(
                effect.KeyId, effect.Name, effect.Category, effect.Overdraw, effect.Prewarm, effect.Max,
                InHouseTexture.Ring, new InHouseColor(0.72f, 0.65f, 0.55f, 0.55f),
                0.65f, effect.StartSpeed * 0.6f, effect.StartSize * 1.35f, 1, 0.02f,
                InHouseShape.Ring, false, false);
            AddSystem(root, "DustRing", materials[(int)InHouseTexture.Ring], ringEffect, 1,
                ringEffect.StartSpeed, ringEffect.StartSize);

            var chunkEffect = new InHouseEffect(
                effect.KeyId, effect.Name, effect.Category, effect.Overdraw, effect.Prewarm, effect.Max,
                InHouseTexture.Chunk, new InHouseColor(0.4f, 0.33f, 0.24f, 1f),
                1.2f, 3.5f, 0.2f, burst, 0.9f, InHouseShape.Sphere, false, false);
            AddSystem(root, "Chunks", materials[(int)InHouseTexture.Chunk], chunkEffect, burst,
                chunkEffect.StartSpeed, chunkEffect.StartSize);
        }

        private static ParticleSystem AddSystem(
            GameObject parent,
            string name,
            Material material,
            InHouseEffect effect,
            int burst,
            float speed,
            float size)
        {
            var child = new GameObject(name);
            child.transform.SetParent(parent.transform, false);
            var system = child.AddComponent<ParticleSystem>();
            var main = system.main;
            main.duration = Mathf.Max(0.1f, effect.Lifetime);
            main.loop = effect.LongLived;
            main.startLifetime = Mathf.Max(0.1f, effect.Lifetime);
            main.startSpeed = Mathf.Max(0f, speed);
            main.startSize = Mathf.Max(0.01f, size);
            main.startColor = ToColor(effect.Color);
            main.maxParticles = effect.LongLived ? Mathf.Max(8, effect.Max) : Mathf.Max(8, burst * 2);
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.gravityModifier = effect.Gravity;
            main.playOnAwake = false;

            var emission = system.emission;
            if (effect.LongLived)
            {
                emission.rateOverTime = Mathf.Clamp(burst, 1, 64);
                emission.rateOverTimeMultiplier = 1f;
                emission.SetBursts(new ParticleSystem.Burst[0]);
            }
            else
            {
                emission.rateOverTime = 0f;
                emission.SetBursts(new[] { new ParticleSystem.Burst(0f, (short)Mathf.Clamp(burst, 1, 64)) });
            }

            if (effect.Noise) EnableNoise(system);

            var shape = system.shape;
            ConfigureShape(shape, effect.Shape);

            var renderer = child.GetComponent<ParticleSystemRenderer>();
            renderer.renderMode = ParticleSystemRenderMode.Billboard;
            renderer.sharedMaterial = material;
            return system;
        }

        private static void EnableNoise(ParticleSystem system)
        {
            var noise = system.noise;
            noise.enabled = true;
            noise.strength = 0.35f;
            noise.frequency = 0.55f;
            noise.scrollSpeed = 0.15f;
            noise.quality = ParticleSystemNoiseQuality.Medium;
        }

        private static void AddLevelUpColumn(GameObject root, InHouseEffect effect, Material[] materials)
        {
            var column = new InHouseEffect(
                effect.KeyId, effect.Name, effect.Category, effect.Overdraw, effect.Prewarm, effect.Max,
                InHouseTexture.Wisp, new InHouseColor(1f, 0.85f, 0.35f, 0.7f),
                0.6f, 2.6f, 0.5f, 1, -0.05f, InHouseShape.Cone, false, false);
            AddSystem(root, "LevelUpColumn", materials[(int)InHouseTexture.Wisp], column, 1,
                column.StartSpeed, column.StartSize);
        }

        private static void ConfigureShape(ParticleSystem.ShapeModule shape, InHouseShape kind)
        {
            switch (kind)
            {
                case InHouseShape.Cone:
                    shape.shapeType = ParticleSystemShapeType.Cone;
                    shape.angle = 22f;
                    shape.radius = 0.06f;
                    break;
                case InHouseShape.Sphere:
                    shape.shapeType = ParticleSystemShapeType.Sphere;
                    shape.radius = 0.22f;
                    break;
                case InHouseShape.Ring:
                    shape.shapeType = ParticleSystemShapeType.Donut;
                    shape.radius = 0.55f;
                    shape.donutRadius = 0.06f;
                    shape.rotation = new Vector3(90f, 0f, 0f);
                    break;
                default:
                    shape.shapeType = ParticleSystemShapeType.Hemisphere;
                    shape.radius = 0.35f;
                    break;
            }
        }

        private static bool IsExplosion(InHouseEffect effect)
        {
            return effect.KeyId.StartsWith("explosion.", StringComparison.Ordinal);
        }

        private static Color ToColor(InHouseColor color)
        {
            return new Color(color.R, color.G, color.B, color.A);
        }
    }
}

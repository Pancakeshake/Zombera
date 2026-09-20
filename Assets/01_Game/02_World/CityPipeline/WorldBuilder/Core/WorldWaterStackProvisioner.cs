using System;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    /// The water components <see cref="WorldBuilderStackBootstrap"/> should attach, and the authored-course source
    /// alongside them.
    /// </summary>
    /// <remarks>
    ///     Returned as <see cref="MonoBehaviour"/> rather than as the water types, because this type lives in the City
    ///     assembly and the water assembly is downstream of it - a City-side signature naming a water type would be a
    ///     circular assembly reference. The bootstrap then resolves each slot through the interfaces it already has.
    /// </remarks>
    public readonly struct WorldWaterStackBinding
    {
        /// <summary>Component implementing <see cref="IOceanWaterRenderer"/>, or null when unavailable.</summary>
        public readonly MonoBehaviour OceanRenderer;

        /// <summary>Component implementing <see cref="IWorldWaterRenderer"/>, or null when unavailable.</summary>
        public readonly MonoBehaviour WaterRenderer;

        /// <summary>Component implementing <see cref="IWorldWaterSourceProvider"/>, or null when unauthored.</summary>
        public readonly MonoBehaviour AuthoringSource;

        /// <summary>Component implementing <see cref="IWorldWeatherConsumer"/>, or null when unavailable.</summary>
        public readonly MonoBehaviour WeatherConsumer;

        public WorldWaterStackBinding(
            MonoBehaviour oceanRenderer,
            MonoBehaviour waterRenderer,
            MonoBehaviour authoringSource,
            MonoBehaviour weatherConsumer)
        {
            OceanRenderer = oceanRenderer;
            WaterRenderer = waterRenderer;
            AuthoringSource = authoringSource;
            WeatherConsumer = weatherConsumer;
        }

        public bool HasRenderer => OceanRenderer != null && WaterRenderer != null;
    }

    /// <summary>
    /// Registration point for the owned water stack, so the World Builder bootstrap can provision it without the City
    /// assembly referencing the water assembly.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     The bootstrap used to find its water backend by TYPE NAME through <c>Type.GetType</c> and
    ///     <c>AppDomain.GetAssemblies</c>, which meant a renamed or moved water type silently degraded to "no water" at
    ///     runtime with nothing failing to build. This replaces that with an explicit registration: the water assembly
    ///     installs one delegate on load, and the bootstrap calls it.
    ///     </para>
    ///     <para>
    ///     NOT reflection-based discovery. The delegate is installed by a <c>[RuntimeInitializeOnLoadMethod]</c> in the
    ///     water assembly, so if the assembly is present the hook exists, and if the delegate is null that is a fact the
    ///     bootstrap can report instead of a lookup that quietly returned nothing.
    ///     </para>
    /// </remarks>
    public static class WorldWaterStackProvisioner
    {
        /// <summary>
        ///     Attaches (or finds) the water components on <paramref name="host"/>.
        /// </summary>
        /// <remarks>
        ///     Must be idempotent and must not move an existing component: the bootstrap calls provisioning on every build
        ///     session, and the serialized renderer slots on <c>WorldBuilderService</c> are what actually bind, so
        ///     re-adding a component would orphan those references.
        /// </remarks>
        public delegate WorldWaterStackBinding ProvisionHandler(GameObject host);

        private static ProvisionHandler _handler;

        /// <summary>True once a water implementation has registered, i.e. the water assembly is loaded.</summary>
        public static bool IsRegistered => _handler != null;

        /// <summary>Installs the handler. Called once, from the water assembly's own load initializer.</summary>
        public static void Register(ProvisionHandler handler) => _handler = handler;

        /// <summary>
        ///     Provisions the water stack through the registered handler, or returns a default binding when none is
        ///     installed.
        /// </summary>
        public static WorldWaterStackBinding Provision(GameObject host)
        {
            if (_handler == null || host == null)
                return default;
            return _handler(host);
        }
    }
}

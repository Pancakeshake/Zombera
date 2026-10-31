// C3 empty-book regression: a new game measured worldRecipes=0 even though a fresh CraftingWorld
// learns the Starter rows. Unity's domain-reload serializer keeps private fields of the Boot host
// across entering play (EnterPlayModeOptions.DisableSceneReload), and it restores a null field of a
// [Serializable] class as an empty instance. CraftingService then loads that empty state over the
// fresh world, and RecipeBook.LoadState clears every Starter it had just learned.
using System;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using Zombera.Crafting;
using Zombera.Core;
using Zombera.Jobs;
#if UNITY_EDITOR
using UnityEngine;
using Zombera.Inventory.Crafting;
#endif

namespace Zombera.Tests.EditMode.Crafting
{
    public sealed class CraftingServiceReloadStateTests
    {
#if UNITY_EDITOR
        /// <summary>
        ///     Any private field the reload serializer would restore must be opted out unless it is real
        ///     serialized data. A bool is kept as-is, and a [Serializable] class is restored (a null one
        ///     as an empty instance), so both survive a domain reload while the runtime object they
        ///     describe does not.
        /// </summary>
        [Test]
        public void CraftingService_PrivateRuntimeState_MustBeNonSerializedForTheReloadSerializer()
        {
            var fields = typeof(CraftingService).GetFields(
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);

            var offenders = new List<string>();
            for (var i = 0; i < fields.Length; i++)
            {
                var field = fields[i];
                if (field.IsPublic)
                {
                    continue;
                }

                if (field.IsDefined(typeof(SerializeField), false))
                {
                    continue;
                }

                if (field.IsDefined(typeof(NonSerializedAttribute), false))
                {
                    continue;
                }

                if (ReloadSerializerKeeps(field.FieldType))
                {
                    offenders.Add(field.Name + " : " + field.FieldType.FullName);
                }
            }

            Assert.That(offenders, Is.Empty,
                "CraftingService fields the domain-reload serializer keeps but the service does not persist " +
                "(mark each with [System.NonSerialized]): " + string.Join(", ", offenders));
        }

        private static bool ReloadSerializerKeeps(Type type)
        {
            if (type == null)
            {
                return false;
            }

            if (type.IsPrimitive || type == typeof(string) || type.IsEnum)
            {
                return true;
            }

            // Collection caches are rebuilt by their field initializers on the reloaded instance; this
            // guard is about plain state, where a restored null becomes an empty object that Load()
            // then applies over a fresh world.
            if (!type.IsClass || typeof(System.Collections.IEnumerable).IsAssignableFrom(type))
            {
                return false;
            }

            return type.IsDefined(typeof(SerializableAttribute), false);
        }
#endif

        /// <summary>
        ///     The behaviour the field guard protects: Load(empty) clears the book. So an empty pending
        ///     state reached through a restored null is destructive, not a no-op.
        /// </summary>
        [Test]
        public void LoadingAnEmptyWorldState_EmptiesTheBook_SoARestoredEmptyPendingWorldIsDestructive()
        {
            var catalog = RecipeCatalog.Parse(
                CatalogTestData.Catalog(CatalogTestData.Recipe(id: "med_bandage")), out var errors);
            Assert.That(errors, Is.Empty, "the fixture catalog must parse");

            var world = new CraftingWorld(
                new JobBoard(), catalog, _ => null, _ => null, new FixedRandomSource(0.5f));
            Assert.That(world.Recipes.Count, Is.EqualTo(1),
                "a fresh CraftingWorld must have learned the one Starter row");

            world.Load(new CraftingWorldState());

            Assert.That(world.Recipes.Count, Is.EqualTo(0),
                "Load(new CraftingWorldState()) empties the book: an empty pending world restored by the " +
                "domain-reload serializer wipes the Starters a fresh CraftingWorld just learned");
        }
    }
}

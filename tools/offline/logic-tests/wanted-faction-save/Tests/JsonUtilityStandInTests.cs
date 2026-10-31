// Self-tests for the JsonUtility stand-in: it must apply Unity's field rules (public + [SerializeField],
// not static/readonly/[NonSerialized]) and must throw instead of silently dropping data JsonUtility drops.
using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

namespace Zombera.Logic.WantedFactionSave
{
    [TestFixture]
    public sealed class JsonUtilityStandInTests
    {
        [Serializable]
        private sealed class FieldRules
        {
            public int publicField;
            [SerializeField] private int _serializedPrivate;
            [NonSerialized] public int notSerialized;
            public static int StaticField;
            public readonly int readOnlyField = 7;

            public int SerializedPrivate => _serializedPrivate;

            public void SetSerializedPrivate(int value) => _serializedPrivate = value;
        }

        [Serializable]
        private sealed class SettablePropertyHolder
        {
            public int Value { get; set; }
        }

        [Serializable]
        private sealed class GetOnlyPropertyHolder
        {
            public int Field;

            public int Value { get; private set; }
        }

        [Serializable]
        private sealed class DictionaryHolder
        {
            public Dictionary<string, int> map = new();
        }

        private sealed class PlainNested
        {
            public int Value;
        }

        [Serializable]
        private sealed class HoldsPlainNested
        {
            public PlainNested nested = new();
        }

        [Serializable]
        private sealed class DefaultsHolder
        {
            public int Version = 3;
            public List<int> Items = new();
        }

        [Test]
        public void Serialize_WritesPublicAndSerializeFieldInstanceFieldsOnly()
        {
            var value = new FieldRules { publicField = 3, notSerialized = 5 };
            value.SetSerializedPrivate(4);
            FieldRules.StaticField = 99;

            var node = JsonUtilityStandIn.Serialize(value);

            CollectionAssert.AreEquivalent(new[] { "publicField", "_serializedPrivate" }, node.Names);
        }

        [Test]
        public void RoundTrip_KeepsSerializedFieldsAndDropsTheRest()
        {
            var value = new FieldRules { publicField = 3, notSerialized = 5 };
            value.SetSerializedPrivate(4);
            FieldRules.StaticField = 99;

            var copy = JsonUtilityStandIn.RoundTrip(value);

            Assert.AreEqual(3, copy.publicField);
            Assert.AreEqual(4, copy.SerializedPrivate);
            Assert.AreEqual(0, copy.notSerialized);
            Assert.AreEqual(7, copy.readOnlyField);
            Assert.AreEqual(99, FieldRules.StaticField);
        }

        [Test]
        public void Serialize_SettableProperty_ThrowsInsteadOfDroppingIt()
        {
            Assert.Throws<UnsupportedSerializedFieldException>(
                () => JsonUtilityStandIn.Serialize(new SettablePropertyHolder { Value = 5 }));
        }

        [Test]
        public void Serialize_GetOnlyProperty_IsIgnoredLikeJsonUtilityDoes()
        {
            var node = JsonUtilityStandIn.Serialize(new GetOnlyPropertyHolder { Field = 5 });

            CollectionAssert.AreEqual(new[] { "Field" }, node.Names);
            Assert.AreEqual(5, JsonUtilityStandIn.RoundTrip(new GetOnlyPropertyHolder { Field = 5 }).Field);
        }

        [Test]
        public void Serialize_DictionaryField_Throws()
        {
            var value = new DictionaryHolder();
            value.map["a"] = 1;

            var error = Assert.Throws<UnsupportedSerializedFieldException>(
                () => JsonUtilityStandIn.Serialize(value));
            StringAssert.Contains("Dictionary", error.Message);
        }

        [Test]
        public void Serialize_NestedTypeWithoutSerializable_Throws()
        {
            var error = Assert.Throws<UnsupportedSerializedFieldException>(
                () => JsonUtilityStandIn.Serialize(new HoldsPlainNested()));
            StringAssert.Contains("Serializable", error.Message);
        }

        [Test]
        public void Deserialize_MissingKeys_KeepTheFieldInitializers()
        {
            var copy = JsonUtilityStandIn.Deserialize<DefaultsHolder>(new JsonObject());

            Assert.AreEqual(3, copy.Version);
            Assert.IsNotNull(copy.Items);
            Assert.AreEqual(0, copy.Items.Count);
        }
    }
}

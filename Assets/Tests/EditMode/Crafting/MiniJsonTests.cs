// MiniJson reader: nested values, numbers, escapes, literals and offset-bearing errors.
using System.Collections.Generic;
using NUnit.Framework;
using Zombera.Crafting;

namespace Zombera.Tests.EditMode.Crafting
{
    [TestFixture]
    public sealed class MiniJsonTests
    {
        [Test]
        public void ParsesNestedObjectAndArray()
        {
            var root = (Dictionary<string, object>)MiniJson.Parse(
                "{\"a\":{\"b\":[1,2,\"three\"]},\"ok\":true}");

            var a = (Dictionary<string, object>)root["a"];
            var b = (List<object>)a["b"];
            Assert.That(b.Count, Is.EqualTo(3));
            Assert.That((double)b[0], Is.EqualTo(1d));
            Assert.That(b[2], Is.EqualTo("three"));
            Assert.That((bool)root["ok"], Is.True);
        }

        [TestCase("0", 0d)]
        [TestCase("-12", -12d)]
        [TestCase("3.5", 3.5d)]
        [TestCase("1e3", 1000d)]
        [TestCase("-2.5E-2", -0.025d)]
        public void ParsesNumbers(string json, double expected)
        {
            var value = (double)MiniJson.Parse(json);
            Assert.That(value, Is.EqualTo(expected).Within(1e-9));
        }

        [Test]
        public void ParsesEscapedStrings()
        {
            var value = (string)MiniJson.Parse("\"a\\\"b\\\\c\\n\\t\\/\"");
            Assert.That(value, Is.EqualTo("a\"b\\c\n\t/"));
        }

        [Test]
        public void ParsesUnicodeEscapes()
        {
            Assert.That((string)MiniJson.Parse("\"\\u0041\\u0042\""), Is.EqualTo("AB"));
        }

        [Test]
        public void ParsesLiterals()
        {
            Assert.That((bool)MiniJson.Parse("true"), Is.True);
            Assert.That((bool)MiniJson.Parse("false"), Is.False);
            Assert.That(MiniJson.Parse("null"), Is.Null);
        }

        [Test]
        public void EmptyInputThrows()
        {
            Assert.Throws<MiniJsonException>(() => MiniJson.Parse(""));
        }

        [Test]
        public void UnterminatedStringReportsOffset()
        {
            var error = Assert.Throws<MiniJsonException>(() => MiniJson.Parse("\"abc"));
            Assert.That(error.Message, Does.Contain("unterminated string"));
            Assert.That(error.Message, Does.Contain("character"));
            Assert.That(error.Offset, Is.GreaterThan(0));
        }

        [Test]
        public void TrailingContentThrows()
        {
            var error = Assert.Throws<MiniJsonException>(() => MiniJson.Parse("{} {}"));
            Assert.That(error.Message, Does.Contain("trailing"));
        }

        [Test]
        public void MissingColonThrows()
        {
            Assert.Throws<MiniJsonException>(() => MiniJson.Parse("{\"a\" 1}"));
        }

        [Test]
        public void InvalidLiteralThrows()
        {
            Assert.Throws<MiniJsonException>(() => MiniJson.Parse("tru"));
        }

        [Test]
        public void TrailingCommaThrows()
        {
            Assert.Throws<MiniJsonException>(() => MiniJson.Parse("[1,]"));
        }

        [Test]
        public void EscapeProducesValidQuotedJson()
        {
            var escaped = MiniJson.Escape("a\"b\nc");
            var parsed = (string)MiniJson.Parse("\"" + escaped + "\"");
            Assert.That(parsed, Is.EqualTo("a\"b\nc"));
        }
    }
}

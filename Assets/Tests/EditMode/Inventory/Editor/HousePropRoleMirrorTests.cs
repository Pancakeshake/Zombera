using System;
using NUnit.Framework;
using Zombera.Editor;
using Zombera.Props;

namespace Zombera.Tests.Inventory
{
    /// <summary>
    ///     The runtime mirror must match the editor enum exactly: palette assets store role integers, and a
    ///     baked <c>HousePropTag</c> stores the mirror value. A drift would silently change every prop's role.
    /// </summary>
    public sealed class HousePropRoleMirrorTests
    {
        [Test]
        public void HousePropRole_HasTheSameNamesAndValuesAsRoomPropRole()
        {
            var editorValues = Enum.GetValues(typeof(RoomPropRole));
            var coreValues = Enum.GetValues(typeof(HousePropRole));

            Assert.That(coreValues.Length, Is.EqualTo(editorValues.Length),
                "mirror and editor role counts differ");

            foreach (RoomPropRole editor in editorValues)
            {
                var value = (int)editor;
                Assert.That(Enum.IsDefined(typeof(HousePropRole), value), Is.True,
                    $"HousePropRole has no value {value} for {editor}");
                Assert.That(((HousePropRole)value).ToString(), Is.EqualTo(editor.ToString()),
                    $"name drift at value {value}");
            }
        }
    }
}

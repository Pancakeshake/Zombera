using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.Core;

namespace Zombera.UI.Menus.CharacterCreation
{
    // DNA VALUE ACCESS - reading and writing a single named body value on the current profile.
    //
    // Split out of CharacterCreatorCustomizationController.Profile.cs, which is otherwise at the repo's 500-line
    // ceiling. These two methods are the hot path for slider dragging, so the lookup avoids LINQ deliberately: the
    // lambda form allocates a closure plus a delegate on every call, which is per-event garbage while dragging.
    public sealed partial class CharacterCreatorCustomizationController
    {
        private void SetDnaValue(string dnaName, float value)
        {
            var entry = FindDnaEntry(dnaName);
            if (entry == null)
            {
                _currentProfile.bodyValues.Add(new CharacterDnaEntry(dnaName, value));
                return;
            }

            entry.dnaValue = Mathf.Clamp01(value);
        }

        private CharacterDnaEntry FindDnaEntry(string dnaName)
        {
            _currentProfile.bodyValues ??= new List<CharacterDnaEntry>();

            var values = _currentProfile.bodyValues;
            for (var i = 0; i < values.Count; i++)
            {
                var entry = values[i];
                if (entry != null && string.Equals(entry.dnaName, dnaName, StringComparison.OrdinalIgnoreCase))
                {
                    return entry;
                }
            }

            return null;
        }
    }
}

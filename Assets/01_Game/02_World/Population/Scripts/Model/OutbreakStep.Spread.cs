// OutbreakStep.Spread.cs
// Scope: the household-level helpers used by the sliced stage machine — overrunning a barricaded household
// and removing it from the barricade list. The per-frame stage scheduling lives in OutbreakStep.Slice.cs.
//
// Unity-free on purpose: no UnityEngine usings, so the offline simulator keeps compiling this file.

using System;

namespace Zombera.World.Population
{
    public sealed partial class OutbreakStep
    {
        private void OverrunHousehold(int household, float nowSeconds)
        {
            Store.Barricaded[household] = false;
            var start = Store.MemberStart[household];
            var count = Store.MemberCount[household];
            for (var m = 0; m < count; m++)
                if (InfectSealed(start + m, nowSeconds)) HouseholdInfections++;
            OverrunHouseholds++;
            MarkDirty(household);
        }

        private void RemoveBarricadeAt(int index)
        {
            var last = --_barricadeCount;
            if (index != last) _barricades[index] = _barricades[last];
        }
    }
}

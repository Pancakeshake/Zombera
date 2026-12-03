// Replay the active records in reverse and verify that streaming order cannot move a floor, facade or door identity.
using System;
using System.Collections.Generic;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotKitBuildingStreamer
    {
        private void VerifyReverseEntryPlacement()
        {
            var records = new List<int>();
            foreach (var pool in _perKit) records.AddRange(pool);
            if (_cutIndex >= 0) records.Add(_cutIndex);
            var baseline = new KitAssignment[records.Count];
            for (int j=0;j<records.Count;j++)
            {
                int i=records[j];
                baseline[j]=_assign[i];
                _assign[i]=_entrySource[i];
                _entryFit[i]=false;
                _entryFootprintsFit[i]=false;
            }
            for (int j=records.Count-1;j>=0;j--) FitEntryPlot(records[j]);
            for (int j=records.Count-1;j>=0;j--) FitEntryFoundation(records[j]);
            int inset=0,raised=0;
            for (int j=0;j<records.Count;j++)
            {
                int i=records[j];
                if (!_assign[i].Equals(baseline[j])) throw new InvalidOperationException($"Building {i} changes placement with stream order.");
                if (_assign[i].OffsetX!=_entrySource[i].OffsetX || _assign[i].OffsetZ!=_entrySource[i].OffsetZ) inset++;
                if (_assign[i].FloorY!=_entrySource[i].FloorY) raised++;
            }
            GD.Print($"[HouseEntryAccess] ReverseOrder=PASS Records={records.Count} InsetPlots={inset} RaisedFoundations={raised}");
        }
    }
}

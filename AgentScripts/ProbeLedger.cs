using System.IO;
using UnityEngine;

/// <summary>Prints the house-plan ledger verbatim, plus which diagnostic blocks it contains.</summary>
public static class ProbeLedger
{
    public static void Run()
    {
        const string path = "artifacts/house-plan-ledger.txt";
        if (!File.Exists(path))
        {
            Debug.Log("ProbeLedger: no ledger at " + path);
            return;
        }

        var text = File.ReadAllText(path);
        Debug.Log("ProbeLedger: len=" + text.Length
                  + " roomGrid=" + text.Contains("roomGrid")
                  + " edgeAccounting=" + text.Contains("edgeAccounting")
                  + " unplannedEdge=" + text.Contains("unplannedEdge")
                  + " wallSegment=" + text.Contains("wallSegment"));
        Debug.Log(text);
    }
}

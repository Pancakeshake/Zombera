// QueueOutfitSet.cs
// Queue the whole M/F clothing set through the pipeline without putting a path through `unity command eval`.
//
// AGENTS.md §9: a string literal cannot survive `powershell -File` or a `--code` fence - the quotes are
// stripped before the script sees them. The first attempt at this was inline and the pipeline server
// answered HTTP 400. A file outside Assets/ costs one in-memory compile (~300 ms) and has no quoting at all.
//
// Run:
//   unity command run_script --file AgentScripts/QueueOutfitSet.cs --entry QueueOutfitSet.Run --project-path A:\Zombera
//   unity command run_script --file AgentScripts/QueueOutfitSet.cs --entry QueueOutfitSet.Report --project-path A:\Zombera

using Zombera.Editor;

public static class QueueOutfitSet
{
    private const string ManifestPath = @"A:\Zombera\AgentScripts\outfits.txt";

    public static string Run() => UmaOutfitSetRunner.Queue(ManifestPath);

    public static string Report() => UmaOutfitSetRunner.LastReport();
}

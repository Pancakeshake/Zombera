using Zombera.Editor;

/// <summary>
///     Queues the real content pipeline (Reset → GenerateParkedCars) so the fix can be checked through the
///     actual stage path, not just through a direct call on the builder. Its job status file lists every
///     console problem the run produced, which is where "Action caused undo stack overflow" would appear.
/// </summary>
public static class QueueContentRunVerify
{
    public static string Run() => WorldPipelineFullRun.QueueContentRun();
}

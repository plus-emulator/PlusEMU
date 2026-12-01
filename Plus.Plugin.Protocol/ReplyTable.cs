namespace Plus.Plugin.Protocol;

internal enum WaitOutcome
{
    Answered,
    TimedOut,
    Closed,
}

internal readonly record struct Reply(byte Status, string Error, byte[] Body);

/// <summary>Matches answers to the requests that wait for them, by number.</summary>
internal sealed class ReplyTable
{
    public int Waiting => throw new NotImplementedException();

    /// <summary>Starts a wait for a thread that blocks until the answer or the time limit.</summary>
    public BlockingReply BeginBlocking() => throw new NotImplementedException();

    /// <summary>Starts a wait for async code. The task ends with null when the limit passes or the table closes.</summary>
    public uint BeginAsync(TimeSpan limit, out Task<Reply?> reply) => throw new NotImplementedException();

    /// <summary>Returns false when nobody waits for this number any more.</summary>
    public bool Complete(uint correlation, in Reply reply) => throw new NotImplementedException();

    /// <summary>Ends every wait at once. Later waits end at once too.</summary>
    public void Close() => throw new NotImplementedException();
}

internal sealed class BlockingReply
{
    public uint Correlation => throw new NotImplementedException();

    public WaitOutcome Wait(TimeSpan limit, out Reply reply) => throw new NotImplementedException();
}

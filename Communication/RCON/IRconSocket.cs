namespace Plus.Communication.RCON;

public interface IRconSocket
{
    void Init(RconConfiguration configuration);

    /// <summary>Takes no new callers any more. A command that runs still gets its answer.</summary>
    void Close();
}

namespace Plus.Plugin;

/// <summary>
/// Makes a record a named message between the plugin and its client part.
/// The name starts with the plugin id and a dot, such as <c>battlepass.state</c>.
/// </summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class MessageAttribute(string name) : Attribute
{
    public string Name { get; } = name;
}

/// <summary>Handles a message from the client part of a player. Runs on the plugin's queue.</summary>
public interface IMessageHandler<in TMessage> where TMessage : class
{
    ValueTask HandleAsync(TMessage message, MessageContext context);
}

public abstract class MessageContext
{
    public abstract IPlayer Player { get; }
    public abstract CancellationToken Cancellation { get; }

    /// <summary>True when the client waits for an answer.</summary>
    public abstract bool IsRequest { get; }

    /// <summary>Answers a request of the client. The answer is a message record.</summary>
    public abstract void Reply(object message);
}

public interface IClientMessages
{
    /// <summary>True when the client part of this plugin is ready for the player.</summary>
    bool IsReady(IPlayer player);

    /// <summary>Sends a message record. It is dropped when the client part of the player is not ready.</summary>
    ValueTask SendAsync(IPlayer player, object message);
}

/// <summary>Declares a permission key that the owner gives to ranks, such as <c>levels.use</c>.</summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = false)]
public sealed class PermissionKeyAttribute(string key) : Attribute
{
    public string Key { get; } = key;
    public string Description { get; init; } = "";

    /// <summary>True for a key that carries a number per rank, such as <c>wardrobe.max_looks</c>.</summary>
    public bool HasNumber { get; init; }
}

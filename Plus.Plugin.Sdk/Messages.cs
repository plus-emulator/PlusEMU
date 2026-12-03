namespace Plus.Plugin;

/// <summary>
/// Makes a record a named message between the plugin and its client part.
/// The name starts with the plugin id and a dot, such as <c>battlepass.state</c>.
/// A message property may be a <c>bool</c>, <c>int</c>, <c>long</c>, <c>double</c>, <c>string</c>, <see cref="DateTime"/> (in UTC),
/// an enum, a typed id such as <see cref="PlayerId"/>, a list of these or another record of these.
/// </summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class MessageAttribute(string name) : Attribute
{
    public string Name { get; } = name;
}

/// <summary>
/// Handles a message from the client part of a player. Runs on the plugin's queue.
/// One class may implement several handler, hook and command interfaces.
/// </summary>
public interface IMessageHandler<in TMessage> where TMessage : class
{
    ValueTask HandleAsync(TMessage message, MessageContext context);
}

/// <summary>
/// Marks a <see cref="MessageAttribute"/> record as a request from the client part, and names the type of its answer.
/// The answer record needs no <see cref="MessageAttribute"/>: it goes back with the request.
/// </summary>
public interface IRequest<TAnswer> where TAnswer : class;

/// <summary>
/// Answers a request from the client part of a player. Runs on the plugin's queue.
/// The request implements <see cref="IRequest{TAnswer}"/> with the same answer type, so the two cannot disagree.
/// </summary>
public interface IRequestHandler<in TRequest, TAnswer> where TRequest : class, IRequest<TAnswer> where TAnswer : class
{
    ValueTask<TAnswer> HandleAsync(TRequest request, MessageContext context);
}

public abstract class MessageContext
{
    public abstract IPlayer Player { get; }
    public abstract CancellationToken Cancellation { get; }
}

public interface IClientMessages
{
    /// <summary>True when the client part of this plugin is ready for the player.</summary>
    bool IsReady(IPlayer player);

    /// <summary>Sends a message record. It is dropped when the client part of the player is not ready.</summary>
    ValueTask SendAsync(IPlayer player, object message);
}

/// <summary>
/// Declares a permission key that the owner gives to ranks, such as <c>walklimit.ignore</c>.
/// Use it only for a key that no <see cref="CommandAttribute.Permission"/> names. A command declares its own key.
/// </summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = false)]
public sealed class PermissionKeyAttribute(string key) : Attribute
{
    public string Key { get; } = key;
    public string Description { get; init; } = "";

    /// <summary>True for a key that carries a number per rank, such as <c>wardrobe.max_looks</c>.</summary>
    public bool HasNumber { get; init; }
}

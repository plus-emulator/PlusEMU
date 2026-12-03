namespace Plus.Plugin.Contract;

/// <summary>Writes <c>messages.json</c>: the message records of a plugin, so the build of its client part can make types from them.</summary>
public static class MessageContract
{
    /// <summary>The text of <c>messages.json</c>, or null when the plugin has no messages and no <c>messages</c> number.</summary>
    /// <exception cref="MessageContractException">A record breaks a rule of the contract.</exception>
    public static string? Write(IReadOnlyCollection<Type> types, string pluginId, int messagesNumber) => throw new NotImplementedException();
}

/// <summary>The records of the plugin break rules of the contract. <see cref="Errors"/> has one text per mistake.</summary>
public sealed class MessageContractException(IReadOnlyList<string> errors) : Exception(string.Join(Environment.NewLine, errors))
{
    public IReadOnlyList<string> Errors { get; } = errors;
}

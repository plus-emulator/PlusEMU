using Plus.Plugin;

namespace MyPlugin;

[Command("hello", Description = "Says hello to you")]
public sealed class HelloCommand(ITexts<MyPluginTexts> texts) : ICommand
{
    public ValueTask ExecuteAsync(CommandContext context)
    {
        context.Reply(texts.Value.Hello.Format(new { player = context.Player.Name }));

        return ValueTask.CompletedTask;
    }
}

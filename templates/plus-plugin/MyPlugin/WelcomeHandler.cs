using Plus.Plugin;

namespace MyPlugin;

public sealed class WelcomeHandler(ISettings<MyPluginSettings> settings, ITexts<MyPluginTexts> texts) : IEventHandler<PlayerLoggedIn>
{
    public async ValueTask HandleAsync(PlayerLoggedIn e, EventContext context)
    {
        if (settings.Value.WelcomeOnLogin) {
            await e.Player.WhisperAsync(string.Format(texts.Value.Welcome, e.Player.Name));
        }
    }
}

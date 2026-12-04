using Plus.Plugin;

namespace MyPlugin;

public sealed class MyPluginPlugin : PluginBase;

[Settings]
public sealed class MyPluginSettings
{
    public bool WelcomeOnLogin { get; set; } = true;
}

[Texts]
public sealed class MyPluginTexts
{
    public string Welcome { get; set; } = "Welcome to the hotel, {player}!";
    public string Hello { get; set; } = "Hello, {player}!";
}

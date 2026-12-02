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
    public string Welcome { get; set; } = "Welcome to the hotel, {0}!";
    public string Hello { get; set; } = "Hello, {0}!";
}

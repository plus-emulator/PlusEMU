using System.Reflection;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Plus.Communication.RCON;
using Plus.Plugins;
using Xunit;

namespace Plus.Tests.Plugins;

/// <summary>An owner has to find every setting of the plugins in the configuration file of a new hotel or on the page about limits.</summary>
public sealed class PluginOptionsTests
{
    private static readonly string ConfigFile = HabbiconPacketTests.Repo("Config/config.json");

    private static readonly IReadOnlyDictionary<string, string> Defaults = typeof(PluginOptions).GetProperties(BindingFlags.Public | BindingFlags.Instance)
        .ToDictionary(option => option.Name, option => Text(option.GetValue(new PluginOptions())!));

    private static string Text(object value) => value is bool flag ? flag ? "true" : "false" : FormattableString.Invariant($"{value}");

    private static JsonElement Shipped(string section) => JsonDocument.Parse(File.ReadAllText(ConfigFile)).RootElement.GetProperty(section);

    [Fact]
    public void ThePageAboutLimitsNamesEverySettingWithItsDefaultAndWhetherTheFileHasIt()
    {
        var page = File.ReadLines(HabbiconPacketTests.Repo("docs/plugins/authors/limits.md")).SkipWhile(line => line != "## Settings of the owner").Skip(1)
            .TakeWhile(line => !line.StartsWith('#')).Where(line => line.StartsWith("| `"))
            .Select(line => line.Split('|', StringSplitOptions.TrimEntries)).Select(cells => (Name: cells[1].Trim('`'), Default: cells[2].Trim('`'), InTheFile: cells[3]));
        var shipped = Shipped("Plugins").EnumerateObject().Select(option => option.Name).ToHashSet();

        Assert.Equal(Defaults.Select(option => (option.Key, option.Value, shipped.Contains(option.Key) ? "yes" : "no")).Order(), page.Order());
    }

    [Fact]
    public void TheFileOfANewHotelHasOnlySettingsThatExistAndGivesThemTheirDefaults()
    {
        var shipped = Shipped("Plugins").EnumerateObject().ToDictionary(option => option.Name, option => option.Value.ToString().Replace("True", "true").Replace("False", "false"));

        Assert.All(shipped, option => Assert.Equal(Defaults.GetValueOrDefault(option.Key), option.Value));
        Assert.Equal("../marketplace/managed.json", shipped.GetValueOrDefault(nameof(PluginOptions.StartList)));
    }

    [Fact]
    public void TheFileOfANewHotelSaysHowLongTheSecretOfRconHasToBe()
    {
        var rcon = Shipped("Rcon").EnumerateObject().ToList();
        var secret = rcon.FindIndex(setting => setting.Name == "Secret");

        Assert.Contains($"{RconSocket.MinimumSecretLength} characters", rcon.ElementAtOrDefault(secret - 1).Value.ToString());

        var services = new ServiceCollection();
        Program.AddConfiguration<RconConfiguration>(services, new ConfigurationBuilder().AddJsonFile(ConfigFile).Build().GetSection("Rcon"));
        Assert.Equal("", services.BuildServiceProvider().GetRequiredService<IOptions<RconConfiguration>>().Value.Secret);
    }
}

using Plus.Plugin;
using Xunit;

namespace Plus.Tests.PluginTesting;

public sealed class TextFormatTests
{
    [Fact]
    public void ANamedPlaceholderTakesTheValueOfItsProperty() =>
        Assert.Equal("Anna gave you 3 kudos!", "{player} gave you {kudos} kudos!".Format(new { player = "Anna", kudos = 3 }));

    [Fact]
    public void APlaceholderMayRepeatAndIgnoresCase() =>
        Assert.Equal("Anna, Anna, Anna", "{player}, {Player}, {PLAYER}".Format(new { player = "Anna" }));

    [Fact]
    public void APlaceholderWithoutAValueStays() =>
        Assert.Equal("Hello {name}, {0} and { spaced }", "Hello {name}, {0} and { spaced }".Format(new { other = 1 }));

    [Fact]
    public void NumbersAndDatesUseTheInvariantCulture()
    {
        var culture = Thread.CurrentThread.CurrentCulture;
        Thread.CurrentThread.CurrentCulture = new("de-DE");

        try {
            Assert.Equal("1234.5 at 2026-12-07 12:00:00", "{price} at {when}".Format(new { price = 1234.5, when = new DateTime(2026, 12, 7, 12, 0, 0) }));
        }
        finally {
            Thread.CurrentThread.CurrentCulture = culture;
        }
    }

    [Fact]
    public void ANullValueBecomesEmpty() => Assert.Equal("[]", "[{note}]".Format(new { note = (string?)null }));

    [Fact]
    public void ADictionaryGivesValuesToo() =>
        Assert.Equal("Anna has 5", "{name} has {points}".Format(new Dictionary<string, object?> { ["name"] = "Anna", ["points"] = 5 }));
}

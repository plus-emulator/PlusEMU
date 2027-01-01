using Plus.HabboHotel.Rooms;
using Xunit;

namespace Plus.Tests;

public sealed class WaitingLineTests
{
    private readonly WaitingLine<string> _line = new();

    [Fact]
    public void TheFirstToComeIsTheFirstToGo()
    {
        Join("first", "second", "third");

        Assert.Equal(["first", "second", "third"], _line.Waiting);
        Assert.Equal((0, 2), (_line.CountBefore("first", false), _line.CountBefore("third", false)));
    }

    [Fact]
    public void ClubMembersStandBeforeEverybodyElse()
    {
        Join("first", "second");
        _line.Add("member", true);
        _line.Add("later member", true);

        Assert.Equal(["member", "later member", "first", "second"], _line.Waiting);
        Assert.Equal(2, _line.CountBefore("first", false));
        Assert.Equal(1, _line.CountBefore("later member", true));
    }

    [Fact]
    public void LeavingMovesTheOthersUp()
    {
        Join("first", "second");

        Assert.True(_line.Remove("first"));
        Assert.False(_line.Remove("first"));
        Assert.Equal(0, _line.CountBefore("second", false));
        Assert.Equal(1, _line.Count);
    }

    [Fact]
    public void ANewcomerSeesThePlaceTheyWouldGet()
    {
        Join("first");
        _line.Add("member", true);

        Assert.Equal((1, 2), (_line.CountBefore("new", true), _line.CountBefore("new", false)));
        Assert.Equal((true, false), (_line.HasRoomFor(3), _line.HasRoomFor(2)));
    }

    private void Join(params string[] names)
    {
        foreach (var name in names) {
            _line.Add(name, false);
        }
    }
}

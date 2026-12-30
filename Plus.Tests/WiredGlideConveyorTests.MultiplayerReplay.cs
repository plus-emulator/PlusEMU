using Xunit;

namespace Plus.Tests;

public sealed partial class WiredGlideConveyorTests
{
    [Fact]
    public void TwoRidersAndBothSpectatorsSeeTheSameQueueReplayRegardlessOfJoinOrder()
    {
        var ridersFirst = ReplayQueue(spectatorsFirst: false);
        var spectatorsFirst = ReplayQueue(spectatorsFirst: true);

        Assert.Equal(ridersFirst.Count, spectatorsFirst.Count);

        for (var index = 0; index < ridersFirst.Count; index++) {
            Assert.Equal(ridersFirst[index], spectatorsFirst[index]);
        }
    }

    private static List<byte[]> ReplayQueue(bool spectatorsFirst)
    {
        var f = new Fixture(FastQueueLayout(2), live: true);
        f.SetEngineCallback("_effectOrderRandom", new Random(17));
        (int Id, int X, int Y)[] places = [(1, 4, 11), (2, 7, 11), (3, 6, 10), (4, 9, 10)];
        var players = (spectatorsFirst ? places.Reverse() : places)
            .ToDictionary(place => place.Id, place => f.Walker(place.Id, place.X, place.Y));
        var clients = players.Values.Select(CapturePublication).ToArray();
        var frames = new List<byte[]>();

        for (var step = 0; step < 4; step++) {
            foreach (var packets in clients) {
                packets.Clear();
            }

            f.Advance(step == 0 ? 250 : 200);

            var frame = Assert.Single(clients[0], IsMovementBody);
            Assert.All(clients.Skip(1), packets => Assert.Equal(frame, Assert.Single(packets, IsMovementBody)));
            frames.Add(frame);

            // A tile cannot slide into a rider. The others return home before the move is sent.
            var expected = new List<PublishedMove>();

            for (var id = 1; id <= 7; id++) {
                if (id != step && id != step + 3) {
                    expected.Add(new(1, id, id + 3, id + 3, 11, 500, "0.0", "0.0"));
                }
            }

            expected.Add(new(0, 1, 4 + step, 5 + step, 11, 200, "1.0", "1.0"));
            expected.Add(new(0, 2, 7 + step, 8 + step, 11, 200, "1.0", "1.0"));
            Assert.Equal(expected, ReadPublication([frame]));
            Assert.Equal((5 + step, 11, 1.0), (players[1].X, players[1].Y, players[1].Z));
            Assert.Equal((8 + step, 11, 1.0), (players[2].X, players[2].Y, players[2].Z));
            Assert.Equal((6, 10), (players[3].X, players[3].Y));
            Assert.Equal((9, 10), (players[4].X, players[4].Y));
            Assert.All(Enumerable.Range(1, 8), id =>
            {
                var tile = f.Items[(uint)id];
                Assert.Equal((id + 3, 11, 0.0), (tile.GetX, tile.GetY, tile.GetZ));
            });
            Assert.Equal(0, f.Engine.ReadStats().Pending);
        }

        return frames;
    }
}

using System.Diagnostics;
using System.Globalization;
using Plus.HabboHotel.Items.Wired.Modern.Actions;
using Xunit;

namespace Plus.Tests;

public sealed partial class WiredGlideConveyorTests
{
    [Fact]
    public void MeasureConcurrentConveyorRooms()
    {
        var output = Environment.GetEnvironmentVariable("PLUSEMU_WIRED_ROOM_BENCHMARK");

        if (string.IsNullOrWhiteSpace(output)) {
            return;
        }

        const int roomCount = 16, warmup = 35, samples = 210;
        var rooms = Enumerable.Range(1, roomCount).Select(id =>
        {
            var fixture = new Fixture(FastQueueLayout(2), live: true);
            fixture.SetEngineCallback("_effectOrderRandom", new Random(id));
            var rider = fixture.Walker(id, 4, 11);
            var movement = new WiredRoomMovement(fixture.Room.GetWired().DispatchWalkTransition);

            return (fixture, rider, movement, packets: CapturePublication(rider));
        }).ToArray();
        var elapsed = new double[roomCount];
        var results = new List<string>
        {
            "round,all_rooms_ms,slowest_room,slowest_ms," + string.Join(",", Enumerable.Range(1, roomCount).Select(id => $"room_{id}_ms"))
        };

        for (var round = 0; round < warmup + samples; round++) {
            var fromX = 4 + round % 7;

            foreach (var (fixture, rider, movement, packets) in rooms) {
                if (fromX == 4 && round > 0) {
                    fixture.Owned(() => Assert.True(movement.MoveAvatar(fixture.MovementContext(), rider, 4, 11, animate: false)));
                }

                packets.Clear();
            }

            var start = Stopwatch.GetTimestamp();
            Parallel.For(0, rooms.Length, index =>
            {
                var since = Stopwatch.GetTimestamp();
                rooms[index].fixture.Advance(round == 0 ? 250 : 200);
                elapsed[index] = Stopwatch.GetElapsedTime(since).TotalMilliseconds;
            });
            var total = Stopwatch.GetElapsedTime(start).TotalMilliseconds;

            foreach (var (fixture, rider, _, packets) in rooms) {
                var frame = Assert.Single(packets, IsMovementBody);
                var carry = Assert.Single(ReadPublication([frame]), move => move.Type == 0);
                Assert.Equal((rider.VirtualId, fromX, fromX + 1, 11), (carry.Id, carry.FromX, carry.ToX, carry.ToY));
                Assert.Equal((fromX + 1, 11, 1.0), (rider.X, rider.Y, rider.Z));
                Assert.Equal(0, fixture.Engine.ReadStats().Pending);

                for (uint id = 1; id <= 8; id++) {
                    var tile = fixture.Items[id];
                    Assert.Equal(((int)id + 3, 11, 0.0), (tile.GetX, tile.GetY, tile.GetZ));
                }
            }

            if (round >= warmup) {
                var peak = elapsed.Max();
                var slowest = Array.IndexOf(elapsed, peak) + 1;
                var times = string.Join(",", elapsed.Select(ms => ms.ToString("F4", CultureInfo.InvariantCulture)));
                results.Add(FormattableString.Invariant($"{round - warmup + 1},{total:F4},{slowest},{peak:F4},{times}"));
            }
        }

        File.WriteAllLines(output, results);
    }
}

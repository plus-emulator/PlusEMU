using Plus.Plugin.Protocol;
using Xunit;

namespace Plus.Tests.Plugins;

public sealed class WireFormatTests
{
    private readonly record struct NestedBody(int Value) : IWireBody<NestedBody>
    {
        public void Write(WireWriter writer)
        {
            writer.WriteInt32(Value);
            writer.WriteBytes(WireCodec.Encode(new Ping(17)));
        }

        public static NestedBody Read(ref WireReader reader)
        {
            var value = reader.ReadInt32();
            Assert.Equal(new Ping(17), WireCodec.Decode<Ping>(reader.ReadBytes()));

            return new(value);
        }
    }

    [Fact]
    public void NestedEncodingKeepsEarlierAndOuterMessagesIntact()
    {
        var first = WireCodec.Encode(new Ping(23));
        var nested = WireCodec.Encode(new NestedBody(42));
        WireCodec.Encode(new Ping(29));

        Assert.Equal(new Ping(23), WireCodec.Decode<Ping>(first));
        Assert.Equal(new NestedBody(42), WireCodec.Decode<NestedBody>(nested));
    }

    [Fact]
    public void EveryValueTypeReadsBackWhatWasWritten()
    {
        var writer = new WireWriter(4);
        writer.WriteByte(200);
        writer.WriteBool(true);
        writer.WriteUInt16(65_000);
        writer.WriteInt32(-123_456);
        writer.WriteUInt32(4_000_000_000);
        writer.WriteInt64(-9_000_000_000);
        writer.WriteUInt64(18_000_000_000_000_000_000);
        writer.WriteDouble(1.5);
        writer.WriteString("héllo wörld");
        writer.WriteBytes([1, 2, 3]);
        writer.WriteStrings(["a", "", "ccc"]);

        var reader = new WireReader(writer.Written);

        Assert.Equal(200, reader.ReadByte());
        Assert.True(reader.ReadBool());
        Assert.Equal(65_000, reader.ReadUInt16());
        Assert.Equal(-123_456, reader.ReadInt32());
        Assert.Equal(4_000_000_000, reader.ReadUInt32());
        Assert.Equal(-9_000_000_000, reader.ReadInt64());
        Assert.Equal(18_000_000_000_000_000_000, reader.ReadUInt64());
        Assert.Equal(1.5, reader.ReadDouble());
        Assert.Equal("héllo wörld", reader.ReadString());
        Assert.Equal(new byte[] { 1, 2, 3 }, reader.ReadBytes().ToArray());
        Assert.Equal(new[] { "a", "", "ccc" }, reader.ReadStrings());
        Assert.Equal(0, reader.Remaining);
        reader.ExpectEnd();
    }

    [Fact]
    public void AStringLongerThanTheBodyIsRefused()
    {
        var writer = new WireWriter();
        writer.WriteInt32(1_000_000);
        writer.WriteByte(1);

        Assert.Throws<WireFormatException>(() => new WireReader(writer.Written.ToArray()).ReadString());
    }

    [Fact]
    public void ANegativeLengthIsRefused()
    {
        var writer = new WireWriter();
        writer.WriteInt32(-1);

        Assert.Throws<WireFormatException>(() => new WireReader(writer.Written.ToArray()).ReadBytes());
    }

    [Fact]
    public void AnItemCountThatCannotFitIsRefused()
    {
        var writer = new WireWriter();
        writer.WriteInt32(int.MaxValue);

        Assert.Throws<WireFormatException>(() => new WireReader(writer.Written.ToArray()).ReadCount(smallestItemSize: 4));
        Assert.Throws<WireFormatException>(() => new WireReader(writer.Written.ToArray()).ReadStrings());
    }

    [Fact]
    public void ReadingPastTheEndIsRefused()
    {
        Assert.Throws<WireFormatException>(() => new WireReader([1, 2]).ReadInt32());
        Assert.Throws<WireFormatException>(() => new WireReader([]).ReadByte());
    }

    [Fact]
    public void BytesLeftOverAfterAMessageAreRefused()
    {
        var body = WireCodec.Encode(new Ping(7)).Concat(new byte[] { 9 }).ToArray();

        Assert.Throws<WireFormatException>(() => WireCodec.Decode<Ping>(body));
    }

    [Fact]
    public void AFurniInteractionWithSeveralStepsReadsBack()
    {
        var spec = new FurniInteractionSpec("guide_lamp", 3, 0, FurniHookStep.Use | FurniHookStep.WalkOn | FurniHookStep.WalkOff);

        Assert.Equal(spec, WireCodec.Decode<FurniInteractionSpec>(WireCodec.Encode(spec)));
    }

    [Fact]
    public void ABoolThatIsNotZeroOrOneIsRefused()
    {
        Assert.Throws<WireFormatException>(() => new WireReader([2]).ReadBool());
    }

    [Fact]
    public void EveryMessageReadsBackWhatWasWritten()
    {
        var player = new PlayerSnapshot(42, "Frank", "hr-100-61", "M", "hello", 15);

        AssertRoundTrip(new Hello(ProtocolVersion.Current, "11.0.0", 4242), m => Assert.Equal(4242, m.ProcessId));
        AssertRoundTrip(
            new Welcome(1, new(30, 600, 30, true, 5000, 262_144), [new(0, "levels", "1.2.0", "/stage/levels.dll", "/data/levels"), new(1, "wardrobe", "0.1.0", "/stage/w/wardrobe.dll", "/data/wardrobe")]),
            m =>
            {
                Assert.Equal(2, m.Plugins.Length);
                Assert.Equal("wardrobe", m.Plugins[1].Id);
                Assert.Equal("/data/levels", m.Plugins[0].DataDirectory);
                Assert.True(m.Limits.Debug);
                Assert.Equal(600, m.Limits.LogLinesPerMinute);
                Assert.Equal(262_144, m.Limits.LargestCallBytes);
            });
        AssertRoundTrip(new PluginLoaded(3, false, "no plugin class"), m => Assert.Equal("no plugin class", m.Error));
        AssertRoundTrip(
            new Register(9, 1, [new(RegistrationKind.Command, "level", "Shows your level", "[name]", "levels.use"), new(RegistrationKind.Setting, "xp_per_chat", "5", "", "")]),
            m =>
            {
                Assert.Equal(RegistrationKind.Setting, m.Items[1].Kind);
                Assert.Equal("levels.use", m.Items[0].Permission);
                Assert.Equal("[name]", m.Items[0].Usage);
            });
        AssertRoundTrip(new RegisterResult(9, [new(true, "", "5"), new(false, "taken", "")]), m => Assert.Equal("taken", m.Outcomes[1].Error));
        AssertRoundTrip(
            new Invoke(11, 2, InvokeKind.Command, WireCodec.Encode(new CommandInvocation(player, "level", ["a", "b"]))),
            m =>
            {
                var command = WireCodec.Decode<CommandInvocation>(m.Body);
                Assert.Equal(player, command.Player);
                Assert.Equal(new[] { "a", "b" }, command.Arguments);
            });
        AssertRoundTrip(new InvokeResult(11, false, "boom"), m => Assert.False(m.Ok));
        AssertRoundTrip(new Hook(12, 0, 77, 0, [1, 2, 3]), m => Assert.Equal(77, m.Type));
        AssertRoundTrip(new HookResult(12, HookStatus.Failed, [4]), m => Assert.Equal(HookStatus.Failed, m.Status));
        AssertRoundTrip(new Call(13, 4, CallKind.PlayerAlert, 3, WireCodec.Encode(new PlayerText(42, "hi"))), m => Assert.Equal("hi", WireCodec.Decode<PlayerText>(m.Body).Text));
        AssertRoundTrip(new CallResult(13, CallStatus.RateLimited, "slow down", []), m => Assert.Equal(CallStatus.RateLimited, m.Status));
        AssertRoundTrip(new Ping(5), m => Assert.Equal(5u, m.Correlation));
        AssertRoundTrip(new Pong(5), m => Assert.Equal(5u, m.Correlation));
        AssertRoundTrip(new Running(6, true), m => Assert.True(m.Active));
        AssertRoundTrip(new LogBatch([new(1, PluginLogLevel.Warning, "careful"), new(2, PluginLogLevel.Error, "bad")]), m => Assert.Equal(PluginLogLevel.Error, m.Lines[1].Level));
        AssertRoundTrip(new Fatal(-1, "stack"), m => Assert.Equal(-1, m.Plugin));
        AssertRoundTrip(new Stuck(2, 31, "command level"), m => Assert.Equal(31, m.Seconds));
        AssertRoundTrip(new Shutdown(true), m => Assert.True(m.Restarting));
        AssertRoundTrip(new ValueChanged("levels.xp", "9"), m => Assert.Equal("9", m.Value));
    }

    [Fact]
    public void ACataloguePageReadsBackThePermissionThatItNeeds()
    {
        var sent = new CatalogPart(4, true, [new(3, -1, "Staff", ["header"], "catalog.staff"), new(5, 3, "Furni", [], "")]);

        var read = WireCodec.Decode<CatalogPart>(WireCodec.Encode(sent));

        Assert.Equal([(3, "catalog.staff"), (5, "")], read.Pages.Select(page => (page.Id, page.RequiredPermission)));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(200)]
    public void AChatLineReadsBackThePlayersWhoHeardItInTheirOrder(int hearers)
    {
        var heardBy = Enumerable.Range(1, hearers).Reverse().ToArray();

        var line = WireCodec.Decode<ChatLine>(WireCodec.Encode(new ChatLine(42, 15, "hi", 1, 43, heardBy)));

        Assert.Equal((42, 15, "hi", (byte)1, 43), (line.PlayerId, line.RoomId, line.Text, line.Kind, line.TargetId));
        Assert.Equal(heardBy, line.HeardBy);
    }

    [Fact]
    public void TheMessagesForEventsQuestionsAndStorageReadBackWhatWasWritten()
    {
        var player = new PlayerSnapshot(42, "Frank", "hr-100-61", "M", "hello", 15);
        var cells = new Cell[] { new(42, ""), new(BitConverter.DoubleToInt64Bits(1.5), ""), new(0, "text") };

        AssertRoundTrip(new Event(5, 2, 77, 9, WireCodec.Encode(new ChatLine(42, 15, "hi", 1, 0, []))), m =>
        {
            Assert.Equal((77UL, 9UL), (m.Sequence, m.Version));
            var line = WireCodec.Decode<ChatLine>(m.Body);
            Assert.Equal((42, 15, "hi", (byte)1, 0), (line.PlayerId, line.RoomId, line.Text, line.Kind, line.TargetId));
            Assert.Empty(line.HeardBy);
        });
        AssertRoundTrip(new PlayersOnline(3, 8, [player], []), m => Assert.Equal((3, 8UL, player), (m.Plugin, m.Version, m.Players[0])));
        AssertRoundTrip(new PlayersGone(3, [player]), m => Assert.Equal(player, m.Players[0]));
        AssertRoundTrip(new PlayerRoomEntry(42, 15, "Lobby", 7, "owner"), m => Assert.Equal("Lobby", m.RoomName));
        AssertRoundTrip(new PlayerRoomExit(42, 15), m => Assert.Equal(15, m.RoomId));
        AssertRoundTrip(new ChatAnswer(true, "no", "text"), m => Assert.Equal((true, "no", "text"), (m.Cancelled, m.Reason, m.Text)));
        AssertRoundTrip(new WalkRequest(42, 15, 1, 2, 3, 4, 5_000_000), m => Assert.Equal(5_000_000, m.SinceLastMicroseconds));
        AssertRoundTrip(new CancelAnswer(true, "slow down"), m => Assert.Equal("slow down", m.Reason));
        AssertRoundTrip(new Hook(12, 1, 2, 3, [4]), m => Assert.Equal((2, 3), (m.Type, m.Handler)));
        AssertRoundTrip(new TableList([new("notes", false, [new("Id", ColumnType.Int, 0, 1, false), new("Text", ColumnType.Text, 40, 0, true)])]), m =>
        {
            Assert.Equal("notes", m.Tables[0].Name);
            Assert.Equal(new Column("Text", ColumnType.Text, 40, 0, true), m.Tables[0].Columns[1]);
        });
        AssertRoundTrip(new TableQuery(6, "notes", TableOp.Range, "Score", cells, 10, true, [new(cells)]), m =>
        {
            Assert.Equal((6u, TableOp.Range, "Score", 10, true), (m.Transaction, m.Op, m.Column, m.Limit, m.Descending));
            Assert.Equal(cells, m.Arguments);
            Assert.Equal(cells, m.Rows[0].Cells);
        });
        AssertRoundTrip(new TableResult(5, [new(cells)]), m => Assert.Equal((5L, "text"), (m.Number, m.Rows[0].Cells[2].Text)));
        AssertRoundTrip(new TransactionRef(9), m => Assert.Equal(9u, m.Transaction));
        AssertRoundTrip(new PlayerData(1, 12, [new(2, 42, true, cells), new(2, 43, false, [])]), m =>
        {
            Assert.Equal(12UL, m.Sequence);
            Assert.Equal((true, false), (m.Rows[0].Exists, m.Rows[1].Exists));
        });
        AssertRoundTrip(new PlayerDataSave(7, true, 99, [new(0, 42, true, cells)]), m => Assert.Equal((7u, true, 99UL, 42), (m.Save, m.Last, m.LastEvent, m.Rows[0].PlayerId)));
        AssertRoundTrip(new SaveResult([new(1, 42, "too long")]), m => Assert.Equal(new RefusedRow(1, 42, "too long"), m.Refused[0]));
    }

    [Fact]
    public void ANumberThatIsNoMemberOfAnEnumIsRefused()
    {
        var bytes = WireCodec.Encode(new HookResult(12, HookStatus.Answered, [4]));
        bytes[4] = 99;

        Assert.Throws<WireFormatException>(() => WireCodec.Decode<HookResult>(bytes));
    }

    [Fact]
    public void AQuestionOnALineAndTheTokenOfTheLinesKeepTheirValues()
    {
        AssertRoundTrip(new Hook(12, 1, 2, 3, [4]) { After = 9_000_000_000 }, m => Assert.Equal((9_000_000_000UL, (byte)4), (m.After, m.Body[0])));
        AssertRoundTrip(new HookLinesReady([1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16]), m => Assert.Equal(16, m.Token.Length));
    }

    private static void AssertRoundTrip<T>(T message, Action<T> check) where T : IWireBody<T>
    {
        var bytes = WireCodec.Encode(message);
        var read = WireCodec.Decode<T>(bytes);

        Assert.Equal(bytes, WireCodec.Encode(read));
        check(read);
    }
}

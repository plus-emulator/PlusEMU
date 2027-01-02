using System.Buffers.Binary;
using System.Text;
using Dapper;
using Plus.Communication.Packets.Incoming.Users;
using Plus.Communication.Packets.Outgoing;
using Plus.HabboHotel.Users;
using Plus.HabboHotel.Users.Authentication;
using Plus.HabboHotel.Users.Filtering;
using Xunit;

namespace Plus.Tests;

public sealed class PersonalWordFilterTests
{
    [Theory]
    [InlineData("abc", 1)]
    [InlineData("ab", 0)]
    [InlineData("two words", 1)]
    [InlineData("abcdefghijklmnopqrstuvwxyzabcd", 1)]
    [InlineData("abcdefghijklmnopqrstuvwxyzabcde", 0)]
    public async Task AWordHasThreeToThirtyCharacters(string word, int result)
    {
        var (service, store, client, sent) = Start();
        await new AddCustomFilterWordEvent(service).Parse(client, HabbiconTestSupport.Incoming(word));
        Assert.Equal((ServerPacketHeader.ModifyCustomFilterResultComposer, result, word), Change(Assert.Single(sent)));
        Assert.Equal(result == 1 ? [word] : [], store.Words);
    }

    [Fact]
    public async Task AWordThatIsInTheListGetsNoAnswer()
    {
        var (service, store, client, sent) = Start("apple");
        await service.Add(client, "Apple");
        Assert.Empty(sent);
        Assert.Equal(["apple"], store.Words);
    }

    [Fact]
    public async Task TheWholeListHasALimit()
    {
        // 76 words of 10 characters use 988 of the 999 places.
        var words = Enumerable.Range(0, 76).Select(index => $"gapword{index:000}").ToArray();
        var (service, store, client, sent) = Start(words);
        await service.Add(client, "123456789");
        Assert.Equal(0, Change(Assert.Single(sent)).Result);
        await service.Add(client, "12345678");
        Assert.Equal(1, Change(sent[1]).Result);
        Assert.Equal(77, store.Words.Count);
    }

    [Fact]
    public async Task ARemovedWordIsNamedAndAnUnknownWordGetsNoAnswer()
    {
        var (service, store, client, sent) = Start("apple", "pear");
        await new RemoveCustomFilterWordEvent(service).Parse(client, HabbiconTestSupport.Incoming("apple"));
        await service.Remove(client, "plum");
        Assert.Equal((ServerPacketHeader.ModifyCustomFilterResultComposer, 3, "apple"), Change(Assert.Single(sent)));
        Assert.Equal(["pear"], store.Words);
    }

    [Fact]
    public async Task TheListShowsEveryWord()
    {
        var (service, _, client, sent) = Start("apple", "pear");
        await new GetCustomFilterEvent(service).Parse(client, HabbiconTestSupport.Incoming());
        var (header, payload) = Assert.Single(sent);
        Assert.Equal((ServerPacketHeader.CustomFilterResultComposer, 2), (header, BinaryPrimitives.ReadInt32BigEndian(payload)));
        Assert.Equal("apple", Text(payload, 4));
    }

    [Theory]
    [InlineData("I like APPLE pie", "I like Bobba pie")]
    [InlineData("pineapples", "pineBobbas")]
    [InlineData("nothing here ", "nothing here ")]
    public void OnlyTheWordIsHidden(string message, string shown) => Assert.Equal(shown, new PersonalWordFilter(["apple"]).Hide(message));

    [FoundationRuntimeDatabaseFact]
    public Task TheListIsKept() => FoundationRuntimeDatabase.Run(async (database, connection) =>
    {
        connection.Execute("INSERT INTO users (id, username) VALUES (7, 'One')");
        connection.Execute(File.ReadAllText(HabbiconPacketTests.Repo("Database/Migrations/229_ReportsAndSanctions.sql")));
        var store = new PersonalWordFilterStore(database);
        Assert.True(await store.Add(7, "apple"));
        Assert.False(await store.Add(7, "APPLE"));
        Assert.True(await store.Add(7, "pear"));
        Assert.Equal(["apple", "pear"], await store.Load(7));
        Assert.True(await store.Remove(7, "apple"));
        Assert.False(await store.Remove(7, "apple"));
        Assert.Equal(["pear"], await store.Load(7));
    });

    private static (PersonalWordFilterService, Store, Plus.HabboHotel.GameClients.GameClient, List<(uint Header, byte[] Payload)>) Start(params string[] words)
    {
        var store = new Store(words);
        var (client, sent) = HabbiconTestSupport.Client(new Habbo { Id = 7, WordFilter = new(words) });

        return (new(store, new AccountSessionGate()), store, client, sent);
    }

    private static (uint Header, int Result, string Word) Change((uint Header, byte[] Payload) packet) =>
        (packet.Header, BinaryPrimitives.ReadInt32BigEndian(packet.Payload), Text(packet.Payload, 4));

    private static string Text(byte[] payload, int at) =>
        Encoding.UTF8.GetString(payload, at + 2, BinaryPrimitives.ReadUInt16BigEndian(payload.AsSpan(at)));

    private sealed class Store(IEnumerable<string> words) : IPersonalWordFilterStore
    {
        public List<string> Words { get; } = [.. words];
        public Task<IReadOnlyList<string>> Load(int userId) => Task.FromResult<IReadOnlyList<string>>(Words);
        public Task<bool> Add(int userId, string word)
        {
            Words.Add(word);

            return Task.FromResult(true);
        }
        public Task<bool> Remove(int userId, string word) => Task.FromResult(Words.Remove(word));
    }
}

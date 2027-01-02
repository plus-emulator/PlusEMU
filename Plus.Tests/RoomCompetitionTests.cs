using Dapper;
using MySqlConnector;
using Plus.HabboHotel.Campaigns;
using Plus.HabboHotel.RoomCompetitions;
using Plus.HabboHotel.Rooms;
using Xunit;

namespace Plus.Tests;

[Collection(CampaignFeatureCollection.Name)]
public sealed class RoomCompetitionTests(CampaignFeatureTables tables)
{
    private static readonly DateTimeOffset Now = new(2040, 2, 3, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly Today = new(2040, 2, 3);

    [Theory]
    [InlineData(false, RoomAccess.Open, 50u, "throne,club_sofa", EntryStep.CheckAgain, EntryResult.AcceptRulesFirst)]
    [InlineData(false, RoomAccess.Open, 50u, "throne,club_sofa", EntryStep.Confirm, EntryResult.AcceptRulesFirst)]
    [InlineData(true, RoomAccess.Doorbell, 50u, "throne,club_sofa", EntryStep.CheckAgain, EntryResult.DoorNotOpen)]
    [InlineData(true, RoomAccess.Open, 49u, "throne,club_sofa", EntryStep.CheckAgain, EntryResult.RoomTooOld)]
    [InlineData(true, RoomAccess.Open, 50u, "throne", EntryStep.Confirm, EntryResult.FurnitureMissing)]
    [InlineData(true, RoomAccess.Open, 50u, "throne,club_sofa", EntryStep.CheckAgain, EntryResult.AskToSubmit)]
    [InlineData(true, RoomAccess.Open, 50u, "throne,club_sofa", EntryStep.AcceptRules, EntryResult.AskToSubmit)]
    [InlineData(true, RoomAccess.Open, 50u, "throne,club_sofa", EntryStep.Submit, EntryResult.AskToConfirm)]
    [InlineData(true, RoomAccess.Open, 50u, "throne,club_sofa", EntryStep.Confirm, EntryResult.Submitted)]
    public void ARoomIsCheckedAgainstEveryRuleAtEachStep(bool acceptedRules, RoomAccess access, uint roomId, string furniture, EntryStep step, EntryResult expected) =>
        Assert.Equal(expected, Competition().Check(new(roomId, access, furniture.Split(',').ToHashSet()), acceptedRules, step).Result);

    [Fact]
    public void TheMissingFurnitureIsNamed()
    {
        var check = Competition().Check(new(50, RoomAccess.Open, new HashSet<string> { "throne" }), true, EntryStep.Submit);

        Assert.Equal(["throne", "club_sofa"], check.RequiredFurniture);
        Assert.Equal(["club_sofa"], check.MissingFurniture);
    }

    [FoundationRuntimeDatabaseFact]
    public void APlayerEntersOneRoomAndOneTime() => Run((store, id, connection) =>
    {
        Assert.Null(store.FindEntry(id, 1));
        store.AcceptRules(id, 1);
        store.AcceptRules(id, 1);
        Assert.Equal(new OwnEntry(null), store.FindEntry(id, 1));

        Assert.True(store.Enter(id, 1, 501, Now));
        Assert.False(store.Enter(id, 1, 502, Now));
        Assert.False(store.Enter(id, 2, 501, Now));

        Assert.Equal(new OwnEntry(501), store.FindEntry(id, 1));
        Assert.True(store.IsEntered(id, 501));
        Assert.False(store.IsEntered(id, 502));
    });

    [FoundationRuntimeDatabaseFact]
    public void APlayerVotesOneTimeForARoomAndHasADailyNumberOfVotes() => Run((store, id, connection) =>
    {
        store.Enter(id, 1, 501, Now);
        store.Enter(id, 2, 502, Now);
        store.Enter(id, 3, 503, Now);

        Assert.True(store.Vote(id, 4, 501, Today, 2));
        Assert.False(store.Vote(id, 4, 501, Today.AddDays(1), 2));
        Assert.True(store.Vote(id, 4, 502, Today, 2));
        Assert.False(store.Vote(id, 4, 503, Today, 2));
        Assert.Equal(2, store.VotesOn(id, 4, Today));
        Assert.True(store.Vote(id, 4, 503, Today.AddDays(1), 2));
        Assert.True(store.HasVoted(id, 4, 503));
    });

    [FoundationRuntimeDatabaseFact]
    public void OnlyAnEnteredRoomOfAnotherPlayerGetsVotes() => Run((store, id, connection) =>
    {
        store.Enter(id, 1, 501, Now);

        Assert.False(store.Vote(id, 1, 501, Today, 5));
        Assert.False(store.Vote(id, 4, 502, Today, 5));
    });

    [FoundationRuntimeDatabaseFact]
    public void TheRoomWithTheMostVotesIsOnTop() => Run((store, id, connection) =>
    {
        store.Enter(id, 1, 501, Now);
        store.Enter(id, 2, 502, Now.AddMinutes(1));
        store.Enter(id, 3, 503, Now.AddMinutes(2));
        store.Vote(id, 4, 502, Today, 5);

        Assert.Equal([(2, 1, 1), (1, 2, 0), (3, 3, 0)], store.Top(id, 10).Select(entry => (entry.UserId, entry.Rank, entry.Score)));
        Assert.Equal(3, store.CountEntries(id));
        Assert.Equal([501u, 502u], store.Entries(id, 0, 2));
        Assert.Equal([503u], store.Entries(id, 2, 2));
        Assert.NotEqual(501u, store.RandomEntry(id, 501));
    });

    [FoundationRuntimeDatabaseFact]
    public void ACompetitionKnowsItsFurniture() => Run((store, id, connection) =>
    {
        connection.Execute("INSERT INTO room_competition_furniture VALUES (@id, 'throne'), (@id, 'club_sofa')", new { id });

        Assert.Equal(["club_sofa", "throne"], store.Load().Single(competition => competition.Id == id).RequiredFurniture);
    });

    private static RoomCompetition Competition() => new(1, "contest", new CampaignId(1), true, 5, "", 50, ["throne", "club_sofa"]);

    private void Run(Action<RoomCompetitionStore, int, MySqlConnection> test)
    {
        var connection = tables.Reset(4);
        connection.Execute("INSERT INTO room_competitions (code, campaign_id) VALUES ('contest', 9001)");

        foreach (var owner in Enumerable.Range(1, 4)) {
            connection.Execute("INSERT INTO rooms (id, roomtype, caption, owner, model_name) VALUES (@id, 'private', 'Room', @owner, 'model_a')", new { id = 500 + owner, owner });
        }

        test(new(tables.Database), connection.QuerySingle<int>("SELECT id FROM room_competitions WHERE code = 'contest'"), connection);
    }
}

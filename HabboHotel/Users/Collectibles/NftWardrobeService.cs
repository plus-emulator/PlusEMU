using System.Collections.Immutable;
using Plus.Communication.Packets.Outgoing.Avatar;
using Plus.Communication.Packets.Outgoing.Rooms.Avatar;
using Plus.Communication.Packets.Outgoing.Rooms.Engine;
using Plus.Database;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Rooms;

namespace Plus.HabboHotel.Users.Collectibles;

/// <summary>The collectible worn now: its token and the look it replaced.</summary>
public sealed record WornCollectible(string TokenId, string FallbackFigure, string FallbackGender);

/// <summary>The hotel's avatar collectibles: looks staff give to a user, listed in the avatar editor's Avatar Collectibles tab.</summary>
public interface INftWardrobeService
{
    Task<ImmutableArray<NftWardrobeItem>> List(GameClient session);
    Task<WornCollectible?> Worn(int userId);
    Task Wear(GameClient session, string id);
    Task<NftWardrobeItem> Give(Habbo target, string figure, string gender, string contractKey);
}

public sealed class NftWardrobeService(IDatabase database) : INftWardrobeService
{
    public async Task<ImmutableArray<NftWardrobeItem>> List(GameClient session)
    {
        var habbo = session.GetHabbo();
        using var store = new NftWardrobeStore(database);
        var rows = await store.List(habbo.Id);
        habbo.NftWardrobeListed = true;

        return [.. rows.Select(ToItem)];
    }

    public async Task<WornCollectible?> Worn(int userId)
    {
        using var store = new NftWardrobeStore(database);

        return await store.Worn(userId);
    }

    public async Task Wear(GameClient session, string id)
    {
        if (!int.TryParse(id, out var nftId)) {
            return;
        }

        var habbo = session.GetHabbo();
        WardrobeEntry? collectible;

        using (var store = new NftWardrobeStore(database)) {
            collectible = await store.Wear(habbo.Id, nftId);
        }

        if (collectible == null) {
            return;
        }

        habbo.Look = collectible.Figure;
        habbo.Gender = collectible.Gender.ToLower();
        habbo.ProfileChanged();
        session.Send(new AvatarAspectUpdateComposer(collectible.Figure, collectible.Gender));

        if (habbo.InRoom && habbo.CurrentRoom.GetRoomUserManager().GetRoomUserByHabbo(habbo.Id) is { } roomUser) {
            session.Send(new UserChangeComposer(AvatarChangeSnapshot.Capture(roomUser, true)));
            habbo.CurrentRoom.SendPacket(new UserChangeComposer(AvatarChangeSnapshot.Capture(roomUser, false)));
        }
    }

    public async Task<NftWardrobeItem> Give(Habbo target, string figure, string gender, string contractKey)
    {
        using var store = new NftWardrobeStore(database);
        var id = await store.Give(target.Id, figure, gender, contractKey);
        var item = ToItem(new WardrobeEntry(id, figure, gender, contractKey));

        if (target.NftWardrobeListed) {
            target.Client?.Send(new UserNftWardrobeComposer([item]));
        }

        return item;
    }

    private static NftWardrobeItem ToItem(WardrobeEntry row) =>
        new(row.Id.ToString(), row.Figure, row.Gender, row.Id.ToString(), row.ContractKey);
}

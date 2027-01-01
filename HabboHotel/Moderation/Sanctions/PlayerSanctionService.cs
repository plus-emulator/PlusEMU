using System.Globalization;
using Plus.Communication.Packets.Outgoing.Help;
using Plus.Communication.Packets.Outgoing.Moderation;
using Plus.Core.Language;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Permissions;
using Plus.Utilities.DependencyInjection;

namespace Plus.HabboHotel.Moderation.Sanctions;

[Singleton]
public interface IPlayerSanctionService
{
    /// <summary>Shows a player their own sanctions.</summary>
    void ShowOwn(GameClient session);

    /// <summary>Tells staff which measure the topic gives the player. A report stands for the player it is about.</summary>
    void Preview(GameClient staff, int reportId, int userId, int topicId);

    /// <summary>Gives the player the next measure. False when the staff member may not do that.</summary>
    Task<bool> GiveNext(GameClient staff, int userId, int topicId, string message);
}

public sealed class PlayerSanctionService(IPlayerSanctionRecord record, IModerationManager moderation, IModeratorActionService actions,
    IModerationSanctionService bans, ILanguageManager language, TimeProvider clock) : IPlayerSanctionService
{
    public void ShowOwn(GameClient session) => throw new NotImplementedException();
    public void Preview(GameClient staff, int reportId, int userId, int topicId) => throw new NotImplementedException();
    public Task<bool> GiveNext(GameClient staff, int userId, int topicId, string message) => throw new NotImplementedException();
}

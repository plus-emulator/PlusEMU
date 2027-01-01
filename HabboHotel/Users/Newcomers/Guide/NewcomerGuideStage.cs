using Plus.Communication.Packets.Outgoing.Newcomers;
using Plus.Communication.Packets.Outgoing.Rooms.AI.Bots;
using Plus.Communication.Packets.Outgoing.Users;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Rooms.AI;
using Plus.HabboHotel.Users.Newcomers.Gifts;

namespace Plus.HabboHotel.Users.Newcomers.Guide;

/// <summary>Lets a guide speak in its room and shows everything else to its own player only.</summary>
public sealed class NewcomerGuideStage(GameClient session, NewcomerGuideBot bot, INewcomerGiftService gifts, int chatStyle, Action save, Action endDay) : INewcomerGuideStage
{
    public void Say(string text) => bot.GetRoomUser()?.Chat(text.Replace("%username%", session.GetHabbo().Username), chatStyle);

    public void Point(string element) => session.Send(new ElementPointerComposer(element));

    public void Follow(string link) => session.Send(new InClientLinkComposer(link));

    public void ShowMenu(IReadOnlyList<BotSkill> rows, bool open)
    {
        session.Send(new BotSkillListUpdateComposer(bot.BaseId, rows));

        if (open) {
            session.Send(new BotForceOpenContextMenuComposer(bot.BaseId));
        }
    }

    public NewcomerGiftStep? FindGifts(int day, int step) => gifts.Open(session.GetHabbo(), day).FirstOrDefault(open => open.Step == step);

    public void OfferGifts(NewcomerGiftStep offered, bool inWindow) => gifts.Offer(session, [offered], inWindow);

    public void Save() => save();

    public void EndDay()
    {
        endDay();
        bot.Leave();
    }
}

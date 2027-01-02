using Plus.Core;
using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text.Json;
using Dapper;
using Plus.Communication.Packets;
using Plus.Communication.Packets.Outgoing.Help;
using Plus.Communication.Packets.Outgoing.Moderation;
using Plus.Core.Settings;
using Plus.Database;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Items;
using Plus.HabboHotel.Moderation.Reports;
using Plus.HabboHotel.Moderation.Sanctions;
using Plus.HabboHotel.Permissions;
using Plus.HabboHotel.Rooms;
using Plus.HabboHotel.Users;
using Plus.Utilities;

namespace Plus.HabboHotel.Moderation;

public sealed record SubmitTicketRequest(string Message, int Category, int ReportedUserId, int ReportedRoomId, ImmutableArray<string> Chats,
    string? ReportedName = null, ReportSource Source = ReportSource.Player);
public sealed record ForwardTicketRequest(Habbo Sender, int ReportedId, string ReportedName, int Category, string Message, uint RoomId, IReadOnlyList<string> Chats);
public sealed record ModeratorTicketSnapshot(int Id, ModerationTicketStatus Status, int Type, int Category, int AgeMilliseconds,
    int Priority, int SenderId, string SenderName, int ReportedId, string ReportedName, int ModeratorId, string ModeratorName,
    string Issue, uint RoomId, DateTimeOffset CreatedAt);
public sealed record ModeratorInitSnapshot(ImmutableArray<string> UserPresets, ImmutableArray<string> RoomPresets,
    ImmutableArray<ModeratorTicketSnapshot> Tickets);
public sealed record ModeratorTicketChatlogSnapshot(int TicketId, int SenderId, int ReportedId, uint RoomId, string RoomName,
    DateTimeOffset CreatedAt, string ReportedName, ImmutableArray<string> Chats);

public interface IModeratorTicketStore
{
    void RecordSubmission(int userId);
    void RecordAbuse(int userId);
}

public sealed class ModeratorTicketStore(IDatabase database) : IModeratorTicketStore
{
    public void RecordSubmission(int userId)
    {
        using var connection = database.Connection();
        connection.Execute("UPDATE user_info SET cfhs=cfhs+1 WHERE user_id=@userId LIMIT 1", new { userId });
    }
    public void RecordAbuse(int userId)
    {
        using var connection = database.Connection();
        connection.Execute("UPDATE user_info SET cfhs_abusive=cfhs_abusive+1 WHERE user_id=@userId LIMIT 1", new { userId });
    }
}

public interface IModeratorTicketService
{
    void SendInitialization(GameClient client);
    void Submit(GameClient client, SubmitTicketRequest request);

    /// <summary>Puts a case of another part of the hotel on the desk of the moderators. It does not count as a call for help of the player.</summary>
    void Forward(ForwardTicketRequest request);

    void Pick(GameClient client, int ticketId);
    void Release(GameClient client, IReadOnlyList<int> ticketIds);
    void Close(GameClient client, int ticketId, SupportTicketResult result);
    void DeletePending(GameClient client);
    void SendChatlogs(GameClient client, int ticketId);

    /// <summary>Reports a photo or selfie that hangs in the room of the player.</summary>
    void SubmitPicture(GameClient client, int roomId, int itemId, int topicId, string message, ReportSource source);

    /// <summary>Answers the sender of a report that this staff member handles. False when the message is for somebody else.</summary>
    bool Reply(GameClient staff, int ticketId, int userId, string message);

    /// <summary>Gives the reported player the next measure and closes the reports about them.</summary>
    Task CloseWithNextSanction(GameClient staff, int ticketId, IReadOnlyList<int> otherIds, int topicId);
    void ShowOwn(GameClient client);
    void Appeal(GameClient client, int reportId);
}

public sealed class ModeratorTicketService(IModerationManager moderation, IGameClientManager clients,
    IModeratorUserLookup users, IModeratorTicketStore store, TimeProvider clock, IRoomDataLoader rooms,
    IPlayerReportStore? reports = null, IPlayerSanctionService? sanctions = null, ISettingsManager? settings = null) : IModeratorTicketService, IStartable
{
    private const int ShownReports = 50;
    private const int DefaultAppealDays = 180;
    private static readonly TimeSpan SubmitCooldown = TimeSpan.FromSeconds(60);
    private readonly object _submissionLock = new();
    private readonly Dictionary<int, DateTimeOffset> _lastSubmissions = [];

    public int StartOrder => 40;

    public Task Start()
    {
        foreach (var waiting in reports?.Open() ?? []) {
            moderation.TryAddTicket(Ticket(new() { Id = waiting.Report.UserId, Username = waiting.SenderName }, waiting.Report, RoomOf(waiting.Report.RoomId), waiting.Id, waiting.IsAppeal));
        }

        return Task.CompletedTask;
    }

    public static ModeratorTicketSnapshot Capture(ModerationTicket ticket, int viewerId, DateTimeOffset now) =>
        new(ticket.Id, ticket.GetStatus(viewerId), ticket.Type, ticket.Category,
            Convert.ToInt32(Math.Clamp((now - ticket.CreatedAt).TotalMilliseconds, 0, int.MaxValue)), ticket.Priority,
            ticket.Sender.Id, ticket.Sender.Username, ticket.Reported?.Id ?? 0, ticket.Reported?.Username ?? "",
            ticket.Moderator?.Id ?? 0, ticket.Moderator?.Username ?? "", ticket.Issue, ticket.Room?.Id ?? 0, ticket.CreatedAt);

    public void SendInitialization(GameClient client)
    {
        var now = clock.GetUtcNow();
        // The initial packet historically calculates each tab relative to its ticket id.
        client.Send(new ModeratorInitComposer(new(moderation.UserMessagePresets.ToImmutableArray(),
            moderation.RoomMessagePresets.ToImmutableArray(), moderation.GetTickets.Select(ticket => Capture(ticket, ticket.Id, now)).ToImmutableArray())));
    }

    public void Submit(GameClient client, SubmitTicketRequest request)
    {
        var sender = client.GetHabbo();

        if (sender.TimeMuted > 0 && settings?.TryGetValue("moderation.report.muted_players") == "0") {
            client.Send(new CallForHelpDisabledNotifyComposer(settings?.TryGetValue("moderation.info_url", "") ?? ""));

            return;
        }

        lock (_submissionLock) {
            if (moderation.UserHasTickets(sender.Id)) {
                var pending = moderation.GetTicketBySenderId(sender.Id);

                if (pending != null) {
                    client.Send(new CallForHelpPendingCallsComposer(Capture(pending, sender.Id, clock.GetUtcNow())));

                    return;
                }
            }

            var now = clock.GetUtcNow();

            foreach (var (userId, submittedAt) in _lastSubmissions) {
                if (now - submittedAt >= SubmitCooldown) {
                    _lastSubmissions.Remove(userId);
                }
            }

            if (_lastSubmissions.TryGetValue(sender.Id, out var lastSubmit)) {
                var seconds = (int)Math.Ceiling((lastSubmit + SubmitCooldown - now).TotalSeconds);
                client.SendNotification($"You're sending calls for help too fast! Please wait {seconds} seconds!");

                return;
            }

            var isRoomReport = request.ReportedUserId == -1;
            var reportedName = isRoomReport ? "" : users.GetById(request.ReportedUserId)?.Username ?? request.ReportedName ?? users.GetUsername(request.ReportedUserId);

            if (reportedName == null) {
                return;
            }

            var room = RoomOf((uint)Math.Max(request.ReportedRoomId, 0));

            if (isRoomReport && room == null) {
                return;
            }

            var report = new NewPlayerReport(sender.Id, (int)(isRoomReport ? ReportSource.Room : request.Source), request.Category, isRoomReport ? 0 : request.ReportedUserId,
                reportedName, room?.Id ?? 0, StringCharFilter.Escape(request.Message.Trim()), request.Chats, now);
            store.RecordSubmission(sender.Id);
            var ticket = Ticket(sender, report, room, reports?.Add(report) ?? 0, isAppeal: false);

            if (!moderation.TryAddTicket(ticket)) {
                return;
            }

            _lastSubmissions[sender.Id] = now;
            client.Send(new CallForHelpResultComposer());
            clients.ModAlert("A new support ticket has been submitted!");
            Broadcast(ticket, sender.Id);
        }
    }

    public void Forward(ForwardTicketRequest request)
    {
        var room = RoomOf(request.RoomId);
        var report = new NewPlayerReport(request.Sender.Id, (int)ReportSource.Player, request.Category, request.ReportedId, request.ReportedName, room?.Id ?? 0,
            StringCharFilter.Escape(request.Message.Trim()), [.. request.Chats], clock.GetUtcNow());
        var ticket = Ticket(request.Sender, report, room, reports?.Add(report) ?? 0, isAppeal: false);

        if (!moderation.TryAddTicket(ticket)) {
            return;
        }

        clients.ModAlert("A new support ticket has been submitted!");
        Broadcast(ticket, request.Sender.Id);
    }

    public void Pick(GameClient client, int ticketId)
    {
        if (!moderation.TryGetTicket(ticketId, out var ticket)) {
            return;
        }

        ticket.Moderator = client.GetHabbo();
        Broadcast(ticket, client.GetHabbo().Id);
    }

    public void Release(GameClient client, IReadOnlyList<int> ticketIds)
    {
        foreach (var id in ticketIds) {
            if (!moderation.TryGetTicket(id, out var ticket)) {
                continue;
            }

            ticket.Moderator = null;
            Broadcast(ticket, client.GetHabbo().Id);
        }
    }

    public void Close(GameClient client, int ticketId, SupportTicketResult result)
    {
        if (!TryGetInHand(client, ticketId, out var ticket)) {
            return;
        }

        if (result == SupportTicketResult.Abusive) {
            store.RecordAbuse(ticket.Sender.Id);
        }

        var hadSanction = result == SupportTicketResult.Resolved;

        if (ticket.IsAppeal) {
            reports?.DecideAppeal(ticket.ReportId, hadSanction, clock.GetUtcNow());
        }
        else if (ticket.ReportId > 0) {
            reports?.Decide(ticket.ReportId, hadSanction, clock.GetUtcNow());
        }

        clients.GetClientByUserId(ticket.Sender.Id)?.Send(new ModeratorSupportTicketResponseComposer(result));
        ticket.Answered = true;
        moderation.RemoveTicket(ticket.Id);
        Broadcast(ticket, client.GetHabbo().Id);
    }

    public void DeletePending(GameClient client)
    {
        if (!moderation.UserHasTickets(client.GetHabbo().Id)) {
            return;
        }

        var ticket = moderation.GetTicketBySenderId(client.GetHabbo().Id);

        if (ticket == null) {
            return;
        }

        ticket.Answered = true;
        moderation.RemoveTicket(ticket.Id);
        reports?.Remove(ticket.ReportId);
        client.Send(new CallForHelpPendingCallsDeletedComposer());
        Broadcast(ticket, client.GetHabbo().Id);
    }

    public void SendChatlogs(GameClient client, int ticketId)
    {
        if (!moderation.TryGetTicket(ticketId, out var ticket) || ticket.Room == null ||
            !rooms.TryGetData(ticket.Room.Id, out var room)) {
            return;
        }

        client.Send(new ModeratorTicketChatlogComposer(new(ticket.Id, ticket.Sender.Id, ticket.Reported?.Id ?? 0,
            room.Id, room.Name, ticket.CreatedAt, ticket.Reported?.Username ?? "No username", ticket.ReportedChats.ToImmutableArray())));
    }

    public void SubmitPicture(GameClient client, int roomId, int itemId, int topicId, string message, ReportSource source)
    {
        if (client.GetHabbo().CurrentRoom is not { } room || room.Id != roomId || itemId <= 0 ||
            room.GetRoomItemHandler().GetItem((uint)itemId) is not { Definition.InteractionType: InteractionType.CameraPicture } item ||
            ReadPhoto(item.ExtraData.Serialize()) is not { } photo) {
            return;
        }

        Submit(client, new($"{message} {photo.Path}", topicId, photo.MakerId, roomId, [], photo.MakerName, source));
    }

    public bool Reply(GameClient staff, int ticketId, int userId, string message)
    {
        if (!TryGetInHand(staff, ticketId, out var ticket) || ticket.Sender.Id != userId) {
            return false;
        }

        clients.GetClientByUserId(userId)?.Send(new CallForHelpReplyComposer(StringCharFilter.WithoutMarkup(message)));

        return true;
    }

    public async Task CloseWithNextSanction(GameClient staff, int ticketId, IReadOnlyList<int> otherIds, int topicId)
    {
        if (sanctions == null || !TryGetInHand(staff, ticketId, out var ticket) || ticket.Reported is not { } reported ||
            !await sanctions.GiveNext(staff, reported.Id, topicId, "")) {
            return;
        }

        foreach (var id in otherIds.Where(id => moderation.TryGetTicket(id, out var other) && other.Reported?.Id == reported.Id).Prepend(ticketId).Distinct()) {
            Close(staff, id, SupportTicketResult.Resolved);
        }
    }

    public void ShowOwn(GameClient client)
    {
        if (reports != null) {
            client.Send(new MyReportStatusComposer([.. reports.Of(client.GetHabbo().Id, ShownReports)]));
        }
    }

    public void Appeal(GameClient client, int reportId)
    {
        var sender = client.GetHabbo();
        var now = clock.GetUtcNow();
        var days = int.TryParse(settings?.GetOptionalValue("moderation.report.appeal_days"), NumberStyles.None, CultureInfo.InvariantCulture, out var set) ? set : DefaultAppealDays;

        if (reports?.Appeal(sender.Id, reportId, now.AddDays(-days), now) is not { } report) {
            return;
        }

        var ticket = Ticket(sender, report with { CreatedAt = now }, RoomOf(report.RoomId), reportId, isAppeal: true);

        if (!moderation.TryAddTicket(ticket)) {
            return;
        }

        ShowOwn(client);
        clients.ModAlert("A player appeals against the decision on a report!");
        Broadcast(ticket, sender.Id);
    }

    private RoomData? RoomOf(uint roomId) => roomId > 0 && rooms.TryGetData(roomId, out var room) ? room : null;

    private static ModerationTicket Ticket(Habbo sender, NewPlayerReport report, RoomData? room, int reportId, bool isAppeal)
    {
        var reported = report.ReportedId == 0 ? null : new Habbo { Id = report.ReportedId, Username = report.ReportedName };

        return new(1, report.Source, report.TopicId, report.CreatedAt, 1, sender, reported, report.Message, room, [.. report.Evidence]) { ReportId = reportId, IsAppeal = isAppeal };
    }

    private bool TryGetInHand(GameClient staff, int ticketId, [NotNullWhen(true)] out ModerationTicket? ticket) =>
        moderation.TryGetTicket(ticketId, out ticket) && ticket.Moderator?.Id == staff.GetHabbo().Id;

    private static (string Path, int MakerId, string MakerName)? ReadPhoto(string data)
    {
        try {
            return JsonSerializer.Deserialize<PhotoData>(data) is { w: { } path, oi: > 0 } photo ? (path, photo.oi, photo.o ?? "") : null;
        }
        catch (JsonException) {
            return null;
        }
    }

    private sealed record PhotoData(string? w, int oi, string? o);

    private void Broadcast(ModerationTicket ticket, int viewerId) => clients.SendPacket(
        new ModeratorSupportTicketComposer(Capture(ticket, viewerId, clock.GetUtcNow())), PermissionKeys.Definition(PermissionKeys.ModerationTool));
}

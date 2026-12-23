using System.Data;
using System.Data.Common;
using Dapper;
using Microsoft.Extensions.Logging;
using Plus.Database;
using Plus.Plugin;

namespace Plus.HabboHotel.Campaigns;

public sealed record CampaignAudit(int? UserId, string Action, string Summary, DateTimeOffset At);

public interface ICampaignStore
{
    Task<IReadOnlyList<Campaign>> LoadAll();

    Task<CampaignEditResult> Create(CampaignScheduleEdit edit, string owner, CampaignAudit audit);

    Task<CampaignEditResult> Change(CampaignCode code, int revision, CampaignAudit audit, CampaignScheduleEdit? schedule,
        Func<Campaign, CampaignTransaction, Task<ContentWriteOutcome>>? content);

    Task<CampaignEditResult> Delete(CampaignCode code, int revision, CampaignAudit audit, Func<Campaign, bool> mayDelete);

    bool LockLive(CampaignId id, DateTimeOffset now, IDbConnection connection, IDbTransaction transaction);
}

public sealed class CampaignStore(IDatabase database, ILogger<CampaignStore> logger) : ICampaignStore
{
    private const string Columns = "id, code, name, owner, enabled, starts_at AS StartsAt, ends_at AS EndsAt, promo_title AS PromoTitle, " +
        "promo_image AS PromoImage, promo_link AS PromoLink, revision, updated_by AS UpdatedBy, updated_at AS UpdatedAt";

    private const string Contents = ", EXISTS (SELECT 1 FROM reward_tracks WHERE reward_tracks.campaign_id = campaigns.id) AS HasRewardTrack, " +
        "EXISTS (SELECT 1 FROM quests WHERE quests.campaign_id = campaigns.id) AS HasQuests";

    public async Task<IReadOnlyList<Campaign>> LoadAll()
    {
        using var connection = database.Connection();
        var rows = await connection.QueryAsync<Row>("SELECT " + Columns + Contents + " FROM campaigns ORDER BY id");

        var campaigns = new List<Campaign>();

        foreach (var row in rows) {
            if (row.Capture() is { } campaign) {
                campaigns.Add(campaign);
            }
            else {
                logger.LogWarning("Campaign {Id} is skipped: its code {Code} may only have lowercase letters, digits and underscores.", row.Id, row.Code);
            }
        }

        await WarnMissing(connection, "reward_tracks", "id");
        await WarnMissing(connection, "quests", "id");

        return campaigns;
    }

    // SQL edits can remove a campaign that content still points at. That content stays closed.
    private async Task WarnMissing(IDbConnection connection, string table, string key)
    {
        var lost = string.Join(", ", await connection.QueryAsync<string>(
            $"SELECT CAST({key} AS CHAR) FROM {table} WHERE campaign_id IS NOT NULL AND NOT EXISTS (SELECT 1 FROM campaigns WHERE campaigns.id = {table}.campaign_id) ORDER BY {key}"));

        if (lost.Length > 0) {
            logger.LogWarning("These rows of {Table} stay closed, because their campaign does not exist: {Rows}.", table, lost);
        }
    }

    public Task<CampaignEditResult> Create(CampaignScheduleEdit edit, string owner, CampaignAudit audit) => InTransaction(async (connection, transaction) =>
    {
        if (await Find(connection, transaction, edit.Code, lockRow: true) is { } taken) {
            return new CampaignEditResult(CampaignEditError.CodeTaken, taken);
        }

        await connection.ExecuteAsync("INSERT INTO campaigns (code, name, owner, enabled, starts_at, ends_at, promo_title, promo_image, promo_link, " +
            "revision, updated_by, updated_at) VALUES (@code, @name, @owner, @enabled, @startsAt, @endsAt, @promoTitle, @promoImage, @promoLink, 1, @updatedBy, @at)",
            new
            {
                code = edit.Code.Value,
                name = edit.Name,
                owner,
                enabled = edit.Window.Enabled,
                startsAt = edit.Window.StartsAt?.UtcDateTime,
                endsAt = edit.Window.EndsAt?.UtcDateTime,
                promoTitle = edit.Promo.Title,
                promoImage = edit.Promo.Image,
                promoLink = edit.Promo.Link,
                updatedBy = audit.UserId,
                at = audit.At.UtcDateTime,
            }, transaction);
        var created = (await Find(connection, transaction, edit.Code))!;
        await WriteAudit(connection, transaction, created, audit);

        return new CampaignEditResult(CampaignEditError.None, created);
    });

    public Task<CampaignEditResult> Change(CampaignCode code, int revision, CampaignAudit audit, CampaignScheduleEdit? schedule,
        Func<Campaign, CampaignTransaction, Task<ContentWriteOutcome>>? content) => InTransaction(async (connection, transaction) =>
    {
        var changed = await connection.ExecuteAsync("UPDATE campaigns SET revision = revision + 1, updated_by = @updatedBy, updated_at = @at" +
            (schedule == null ? "" : ", name = @name, enabled = @enabled, starts_at = @startsAt, ends_at = @endsAt, promo_title = @promoTitle, " +
                "promo_image = @promoImage, promo_link = @promoLink") +
            " WHERE code = @code AND revision = @revision",
            new
            {
                code = code.Value,
                revision,
                updatedBy = audit.UserId,
                at = audit.At.UtcDateTime,
                name = schedule?.Name,
                enabled = schedule?.Window.Enabled,
                startsAt = schedule?.Window.StartsAt?.UtcDateTime,
                endsAt = schedule?.Window.EndsAt?.UtcDateTime,
                promoTitle = schedule?.Promo.Title,
                promoImage = schedule?.Promo.Image,
                promoLink = schedule?.Promo.Link,
            }, transaction);
        var stored = await Find(connection, transaction, code);

        if (changed == 0) {
            return new CampaignEditResult(stored == null ? CampaignEditError.NotFound : CampaignEditError.Conflict, stored);
        }

        if (content != null && await content(stored!, new CampaignTransaction(connection, transaction)) is { Ok: false } refused) {
            return new CampaignEditResult(CampaignEditError.ContentInvalid, null, refused.Detail);
        }

        await WriteAudit(connection, transaction, stored!, audit);

        return new CampaignEditResult(CampaignEditError.None, content == null ? stored : await Find(connection, transaction, code));
    });

    public Task<CampaignEditResult> Delete(CampaignCode code, int revision, CampaignAudit audit, Func<Campaign, bool> mayDelete) => InTransaction(async (connection, transaction) =>
    {
        var stored = await Find(connection, transaction, code, lockRow: true);

        if (stored != null && !mayDelete(stored)) {
            return new CampaignEditResult(CampaignEditError.OwnedByPlugin, stored);
        }

        if (stored == null || stored.Revision != revision) {
            return new CampaignEditResult(stored == null ? CampaignEditError.NotFound : CampaignEditError.Conflict, stored);
        }

        await connection.ExecuteAsync("DELETE FROM campaigns WHERE id = @id", new { id = stored.Id.Value }, transaction);
        await WriteAudit(connection, transaction, stored, audit);

        return new CampaignEditResult(CampaignEditError.None, stored);
    });

    public bool LockLive(CampaignId id, DateTimeOffset now, IDbConnection connection, IDbTransaction transaction)
    {
        var row = connection.QuerySingleOrDefault<Row>("SELECT " + Columns + " FROM campaigns WHERE id = @id LOCK IN SHARE MODE", new { id = id.Value }, transaction);

        return row?.Window().StatusAt(now) == CampaignStatus.Live;
    }

    private async Task<CampaignEditResult> InTransaction(Func<IDbConnection, IDbTransaction, Task<CampaignEditResult>> write)
    {
        await using var connection = (DbConnection)database.Connection();
        await connection.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        var result = await write(connection, transaction);

        if (result.Ok) {
            await transaction.CommitAsync();
        }

        return result;
    }

    private static async Task<Campaign?> Find(IDbConnection connection, IDbTransaction transaction, CampaignCode code, bool lockRow = false)
    {
        var row = await connection.QuerySingleOrDefaultAsync<Row>("SELECT " + Columns + Contents + " FROM campaigns WHERE code = @code" + (lockRow ? " FOR UPDATE" : ""),
            new { code = code.Value }, transaction);

        return row?.Capture();
    }

    private static Task WriteAudit(IDbConnection connection, IDbTransaction transaction, Campaign campaign, CampaignAudit audit) =>
        connection.ExecuteAsync("INSERT INTO campaign_audit (campaign_id, user_id, action, revision, summary, at) VALUES (@campaignId, @userId, @action, @revision, @summary, @at)",
            new { campaignId = campaign.Id.Value, userId = audit.UserId, action = audit.Action, revision = campaign.Revision, summary = audit.Summary, at = audit.At.UtcDateTime },
            transaction);

    private sealed class Row
    {
        public int Id { get; init; }
        public string Code { get; init; } = "";
        public string Name { get; init; } = "";
        public string Owner { get; init; } = "";
        public bool Enabled { get; init; }
        public DateTimeOffset? StartsAt { get; init; }
        public DateTimeOffset? EndsAt { get; init; }
        public string PromoTitle { get; init; } = "";
        public string PromoImage { get; init; } = "";
        public string PromoLink { get; init; } = "";
        public int Revision { get; init; }
        public int? UpdatedBy { get; init; }
        public DateTimeOffset UpdatedAt { get; init; }
        public bool HasRewardTrack { get; init; }
        public bool HasQuests { get; init; }

        public CampaignWindow Window() => new(Enabled, StartsAt, EndsAt);

        private CampaignContent Contents() =>
            (Owner.StartsWith("plugin:", StringComparison.Ordinal) ? CampaignContent.Plugin : CampaignContent.None) |
            (HasRewardTrack ? CampaignContent.RewardTrack : CampaignContent.None) |
            (HasQuests ? CampaignContent.Quests : CampaignContent.None);

        public Campaign? Capture() => CampaignCode.TryParse(Code, out var code)
            ? new(new CampaignId(Id), code, Name, Owner, Window(), new CampaignPromo(PromoTitle, PromoImage, PromoLink),
                Contents(), Revision, UpdatedBy, UpdatedAt)
            : null;
    }
}

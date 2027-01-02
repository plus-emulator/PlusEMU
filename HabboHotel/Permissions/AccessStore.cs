using System.Data;
using Dapper;
using Plus.HabboHotel.Subscriptions;

namespace Plus.HabboHotel.Permissions;

internal static class AccessStore
{
    private const string RolesSql = "SELECT id, slug, name, weight, security_level AS SecurityLevel, badge_code AS BadgeCode, is_staff AS IsStaff FROM roles";
    private const string RolePermissionsSql = "SELECT role_id AS RoleId, permission_key AS PermissionKey FROM role_permissions";
    private const string RoleLimitsSql = "SELECT role_id AS RoleId, limit_key AS LimitKey, value FROM role_limits";
    private const string MarkOrphansSql = "UPDATE acl_permissions SET is_orphan = 1";
    private const string RegisterPermissionSql = "INSERT INTO acl_permissions (`key`, category, description, is_orphan) VALUES (@Key, @Category, @Description, 0) " +
        "ON DUPLICATE KEY UPDATE category = @Category, description = @Description, is_orphan = 0";

    /// <summary>The keys of plugins that are gone, which a part of the hotel still asks for.</summary>
    private const string KeptPermissionsSql = "SELECT `key`, category, description FROM acl_permissions WHERE is_kept = 1";

    /// <summary>A kept key ends when no part of the hotel asks for it any more.</summary>
    private static readonly string EndKeptPermissionsSql = "UPDATE acl_permissions SET is_kept = 0 WHERE is_kept = 1"
        + string.Concat(PermissionLocks.All.Select(place => $" AND NOT EXISTS (SELECT 1 FROM {place.Table} WHERE {place.Table}.{place.Column} = acl_permissions.`key`)"));

    internal static Task<int> EndKeptPermissionsAsync(IDbConnection connection) =>
        connection.ExecuteAsync(EndKeptPermissionsSql);

    internal static Task<IEnumerable<PermissionDefinition>> KeptPermissionsAsync(IDbConnection connection) =>
        connection.QueryAsync<PermissionDefinition>(KeptPermissionsSql);

    internal static IEnumerable<PermissionDefinition> KeptPermissions(IDbConnection connection) =>
        connection.Query<PermissionDefinition>(KeptPermissionsSql);

    internal static Task<IEnumerable<RoleRow>> RolesAsync(IDbConnection connection) =>
        connection.QueryAsync<RoleRow>(RolesSql);

    internal static IEnumerable<RoleRow> Roles(IDbConnection connection) =>
        connection.Query<RoleRow>(RolesSql);

    internal static Task<IEnumerable<RolePermissionRow>> RolePermissionsAsync(IDbConnection connection) =>
        connection.QueryAsync<RolePermissionRow>(RolePermissionsSql);

    internal static IEnumerable<RolePermissionRow> RolePermissions(IDbConnection connection) =>
        connection.Query<RolePermissionRow>(RolePermissionsSql);

    internal static Task<IEnumerable<RoleLimitRow>> RoleLimitsAsync(IDbConnection connection) =>
        connection.QueryAsync<RoleLimitRow>(RoleLimitsSql);

    internal static IEnumerable<RoleLimitRow> RoleLimits(IDbConnection connection) =>
        connection.Query<RoleLimitRow>(RoleLimitsSql);

    internal static Task<int> MarkPermissionsOrphanedAsync(IDbConnection connection, IDbTransaction transaction) =>
        connection.ExecuteAsync(MarkOrphansSql, transaction: transaction);

    internal static Task<int> RegisterPermissionAsync(IDbConnection connection, IDbTransaction transaction, PermissionDefinition permission) =>
        connection.ExecuteAsync(RegisterPermissionSql, permission, transaction);

    internal static void MarkPermissionsOrphaned(IDbConnection connection, IDbTransaction transaction) =>
        connection.Execute(MarkOrphansSql, transaction: transaction);

    internal static void RegisterPermission(IDbConnection connection, IDbTransaction transaction, PermissionDefinition permission) =>
        connection.Execute(RegisterPermissionSql, permission, transaction);

    internal static void RefreshRank(IDbConnection connection, int userId, int securityLevel) =>
        connection.Execute("UPDATE users FORCE INDEX(PRIMARY) SET `rank` = @securityLevel WHERE id = @userId", new { userId, securityLevel });

    internal static void AssignRole(IDbConnection connection, IDbTransaction transaction, int targetId, int roleId, int actorId, DateTime? expiresAt) =>
        connection.Execute("INSERT INTO user_roles (user_id, role_id, granted_by, expires_at) VALUES (@targetId, @roleId, @actorId, @expiresAt) " +
            "ON DUPLICATE KEY UPDATE granted_by = @actorId, expires_at = @expiresAt", new { targetId, roleId, actorId, expiresAt }, transaction);

    internal static int? RoleGrantor(IDbConnection connection, IDbTransaction transaction, int targetId, int roleId) =>
        connection.QuerySingleOrDefault<int?>("SELECT granted_by FROM user_roles WHERE user_id = @targetId AND role_id = @roleId",
            new { targetId, roleId }, transaction);

    internal static bool RevokeRole(IDbConnection connection, IDbTransaction transaction, int targetId, int roleId) =>
        connection.Execute("DELETE FROM user_roles WHERE user_id = @targetId AND role_id = @roleId", new { targetId, roleId }, transaction) > 0;

    internal static void SetOverride(IDbConnection connection, IDbTransaction transaction, int targetId, string key, string effect, int actorId,
        string reason, DateTime? expiresAt) =>
        connection.Execute("INSERT INTO user_permissions (user_id, permission_key, effect, granted_by, reason, expires_at) " +
            "VALUES (@targetId, @key, @effect, @actorId, @reason, @expiresAt) ON DUPLICATE KEY UPDATE effect = @effect, granted_by = @actorId, reason = @reason, expires_at = @expiresAt",
            new { targetId, key, effect, actorId, reason, expiresAt }, transaction);

    internal static string? OverrideEffect(IDbConnection connection, IDbTransaction transaction, int targetId, string key) =>
        connection.QuerySingleOrDefault<string>("SELECT effect FROM user_permissions WHERE user_id = @targetId AND permission_key = @key",
            new { targetId, key }, transaction);

    internal static bool RemoveOverride(IDbConnection connection, IDbTransaction transaction, int targetId, string key) =>
        connection.Execute("DELETE FROM user_permissions WHERE user_id = @targetId AND permission_key = @key", new { targetId, key }, transaction) > 0;

    internal static int[] LockUsers(IDbConnection connection, IDbTransaction transaction, int actorId, int targetId) =>
        connection.Query<int>("SELECT id FROM users WHERE id IN @ids ORDER BY id FOR UPDATE",
            new { ids = new[] { actorId, targetId } }, transaction).ToArray();

    internal static void UpdateRank(IDbConnection connection, IDbTransaction transaction, int targetId, int securityLevel) =>
        connection.Execute("UPDATE users SET `rank` = @securityLevel WHERE id = @targetId", new { targetId, securityLevel }, transaction);

    internal static void Audit(IDbConnection connection, IDbTransaction transaction, int actorId, string action, int targetId, string payload) =>
        connection.Execute("INSERT INTO acl_audit_log (actor_id, action, target_type, target_id, payload) VALUES (@actorId, @action, 'user', @targetId, @payload)",
            new { actorId, action, targetId, payload }, transaction);

    internal static IEnumerable<AssignmentRow> Assignments(IDbConnection connection, int userId, IDbTransaction? transaction) =>
        connection.Query<AssignmentRow>("SELECT role_id AS RoleId, expires_at AS ExpiresAt FROM user_roles WHERE user_id = @userId", new { userId }, transaction);

    internal static IEnumerable<OverrideRow> Overrides(IDbConnection connection, int userId, IDbTransaction? transaction) =>
        connection.Query<OverrideRow>("SELECT permission_key AS PermissionKey, effect, expires_at AS ExpiresAt FROM user_permissions WHERE user_id = @userId",
            new { userId }, transaction);

    internal static ClubMembershipRow? Membership(IDbConnection connection, int userId, IDbTransaction? transaction) =>
        connection.QuerySingleOrDefault<ClubMembershipRow>("SELECT " + ClubMembershipRow.Columns + " FROM user_club_memberships WHERE user_id = @userId",
            new { userId }, transaction);

    internal static void Expire(IDbConnection connection, IDbTransaction transaction, DateTime now, int? userId)
    {
        var filter = userId.HasValue ? " AND user_id = @userId" : string.Empty;
        var parameters = new { now, userId };
        connection.Execute("INSERT INTO acl_audit_log (actor_id, action, target_type, target_id, payload) " +
            "SELECT NULL, 'role.expire', 'user', user_id, JSON_OBJECT('roleId', role_id) FROM user_roles WHERE expires_at <= @now" + filter,
            parameters, transaction);
        connection.Execute("INSERT INTO acl_audit_log (actor_id, action, target_type, target_id, payload) " +
            "SELECT NULL, 'permission.expire', 'user', user_id, JSON_OBJECT('key', permission_key, 'effect', effect) FROM user_permissions WHERE expires_at <= @now" + filter,
            parameters, transaction);
        connection.Execute("DELETE FROM user_roles WHERE expires_at <= @now" + filter, parameters, transaction);
        connection.Execute("DELETE FROM user_permissions WHERE expires_at <= @now" + filter, parameters, transaction);
    }

    internal static void RebuildRanks(IDbConnection connection, IDbTransaction transaction, DateTime now, int defaultSecurity) =>
        connection.Execute("UPDATE users u SET u.`rank` = GREATEST(@defaultSecurity, COALESCE((SELECT MAX(r.security_level) FROM user_roles ur JOIN roles r ON r.id = ur.role_id " +
            "WHERE ur.user_id = u.id AND (ur.expires_at IS NULL OR ur.expires_at > @now)), @defaultSecurity))",
            new { now, defaultSecurity }, transaction);

    internal sealed class RoleRow
    {
        public int Id { get; set; }
        public string Slug { get; set; } = "";
        public string Name { get; set; } = "";
        public int Weight { get; set; }
        public int SecurityLevel { get; set; }
        public string BadgeCode { get; set; } = "";
        public bool IsStaff { get; set; }
    }

    internal sealed class RolePermissionRow
    {
        public int RoleId { get; set; }
        public string PermissionKey { get; set; } = "";
    }

    internal sealed class RoleLimitRow
    {
        public int RoleId { get; set; }
        public string LimitKey { get; set; } = "";
        public int Value { get; set; }
    }

    internal sealed class AssignmentRow
    {
        public int RoleId { get; set; }
        public DateTimeOffset? ExpiresAt { get; set; }
    }

    internal sealed class OverrideRow
    {
        public string PermissionKey { get; set; } = "";
        public string Effect { get; set; } = "";
        public DateTimeOffset? ExpiresAt { get; set; }
    }
}

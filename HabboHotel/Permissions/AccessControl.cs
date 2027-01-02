using Plus.Core;
using System.Collections.Frozen;
using System.Data;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Plus.Communication.Packets.Outgoing.Handshake;
using Plus.Database;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Users;

namespace Plus.HabboHotel.Permissions;

public sealed class AccessControl : IAccessControl, IDisposable, IStartable
{
    private readonly IDatabase _database;
    private readonly IGameClientManager _clients;
    private readonly ILogger<AccessControl> _logger;
    private readonly TimeProvider _clock;
    private readonly object _sync = new();
    private FrozenDictionary<int, AccessRole> _roles = new Dictionary<int, AccessRole>().ToFrozenDictionary();
    private string[] _registry = Array.Empty<string>();
    private readonly Dictionary<string, PermissionDefinition[]> _extraKeys = new(StringComparer.Ordinal);
    private readonly System.Collections.Concurrent.ConcurrentDictionary<int, DateTimeOffset> _refreshAt = new();
    private readonly System.Collections.Concurrent.ConcurrentDictionary<int, CachedAccess> _resolved = new();
    private ITimer? _expiryTimer;
    public event Action<Habbo>? AccessChanged;

    public AccessControl(IDatabase database, IGameClientManager clients, ILogger<AccessControl> logger, TimeProvider clock)
    {
        _database = database;
        _clients = clients;
        _logger = logger;
        _clock = clock;
    }

    public int StartOrder => 20;

    public async Task Start()
    {
        using var connection = _database.Connection();
        await AccessStore.EndKeptPermissionsAsync(connection).ConfigureAwait(false);
        var rows = (await AccessStore.RolesAsync(connection).ConfigureAwait(false)).ToArray();
        var permissions = (await AccessStore.RolePermissionsAsync(connection).ConfigureAwait(false)).ToArray();
        var limits = (await AccessStore.RoleLimitsAsync(connection).ConfigureAwait(false)).ToArray();
        var definitions = Definitions(rows, await AccessStore.KeptPermissionsAsync(connection).ConfigureAwait(false));

        if (connection is System.Data.Common.DbConnection asyncConnection) {
            await asyncConnection.OpenAsync().ConfigureAwait(false);
        }
        else {
            connection.Open();
        }

        using var transaction = connection.BeginTransaction();
        await AccessStore.MarkPermissionsOrphanedAsync(connection, transaction).ConfigureAwait(false);

        foreach (var permission in definitions) {
            await AccessStore.RegisterPermissionAsync(connection, transaction, permission).ConfigureAwait(false);
        }

        transaction.Commit();
        Publish(connection, rows, permissions, limits, definitions);
    }

    public void Init()
    {
        // Runtime mutations already hold this lock. Reload synchronously so publication stays on that thread.
        lock (_sync) {
            using var connection = _database.Connection();
            var rows = AccessStore.Roles(connection).ToArray();
            var permissions = AccessStore.RolePermissions(connection).ToArray();
            var limits = AccessStore.RoleLimits(connection).ToArray();
            var definitions = Definitions(rows, AccessStore.KeptPermissions(connection));
            connection.Open();
            using var transaction = connection.BeginTransaction();
            AccessStore.MarkPermissionsOrphaned(connection, transaction);

            foreach (var permission in definitions) {
                AccessStore.RegisterPermission(connection, transaction, permission);
            }

            transaction.Commit();
            Publish(connection, rows, permissions, limits, definitions);
        }
    }

    private PermissionDefinition[] Definitions(IEnumerable<AccessStore.RoleRow> rows, IEnumerable<PermissionDefinition> kept) =>
        PermissionKeys.All.Concat(PermissionKeys.ForRoles(rows.Select(role => role.Slug))).Concat(_extraKeys.Values.SelectMany(keys => keys)).Concat(kept)
            .DistinctBy(permission => permission.Key).ToArray();

    public void RegisterKeys(string owner, IReadOnlyCollection<PermissionDefinition> keys)
    {
        PermissionDefinition[]? before;

        lock (_sync) {
            var next = keys.DistinctBy(permission => permission.Key).ToArray();
            _extraKeys.TryGetValue(owner, out before);

            // An owner without keys of its own changes nothing in the registry.
            if (before == null ? next.Length == 0 : before.SequenceEqual(next)) {
                return;
            }

            _extraKeys[owner] = next;
        }

        try {
            // The new keys join the registry, and every online player gets them when a role already holds them.
            Reload();
        }
        catch {
            // The keys are not in the registry. The next call with the same keys must try again.
            lock (_sync) {
                if (before == null) {
                    _extraKeys.Remove(owner);
                }
                else {
                    _extraKeys[owner] = before;
                }
            }

            throw;
        }
    }

    private void Publish(IDbConnection connection, AccessStore.RoleRow[] rows, AccessStore.RolePermissionRow[] permissions,
        AccessStore.RoleLimitRow[] limits, PermissionDefinition[] definitions)
    {
        var registry = definitions.Select(permission => permission.Key).ToArray();
        var roles = rows.ToFrozenDictionary(role => role.Id, role => new AccessRole(role.Id, role.Slug, role.Name, role.Weight,
            role.SecurityLevel, role.BadgeCode, role.IsStaff, permissions.Where(p => p.RoleId == role.Id).Select(p => p.PermissionKey).ToArray(),
            limits.Where(limit => limit.RoleId == role.Id).ToFrozenDictionary(limit => limit.LimitKey, limit => limit.Value, StringComparer.Ordinal)));

        if (!roles.Values.Any(role => role.Slug == "default")) {
            throw new InvalidOperationException("The default access role is missing. Apply the RBAC migration.");
        }

        lock (_sync) {
            _registry = registry;
            _roles = roles;

            foreach (var entry in _resolved.Values.ToArray()) {
                if (!ReferenceEquals(GetOnlineHabbo(entry.Habbo.Id), entry.Habbo)) {
                    Evict(entry);
                }
            }

            Prune(connection);

            foreach (var client in _clients.GetClients.ToArray()) {
                if (client.GetHabbo() is { AccessClosed: false } habbo) {
                    Resolve(habbo.Id);
                }
            }

            _expiryTimer ??= _clock.CreateTimer(_ => RefreshExpired(), null, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1));
            _logger.LogInformation("Loaded {Roles} access roles and {Permissions} permission keys", _roles.Count, _registry.Length);
        }
    }

    public UserAccess Resolve(int userId)
    {
        lock (_sync) {
            using var connection = _database.Connection();
            var access = Read(connection, userId);
            var habbo = GetOnlineHabbo(userId);

            if (_resolved.TryGetValue(userId, out var current) && !ReferenceEquals(current.Habbo, habbo)) {
                Evict(current);
                current = null;
            }

            if (habbo == null) {
                return access;
            }

            if (current != null) {
                current.Access.ReplaceWith(access);
                access = current.Access;
            }
            else {
                habbo.Disconnected += OnAccessEnded;
                habbo.Disposed += OnAccessEnded;

                if (habbo.AccessClosed) {
                    habbo.Disconnected -= OnAccessEnded;
                    habbo.Disposed -= OnAccessEnded;

                    return access;
                }

                _resolved[userId] = new(habbo, access);
            }

            habbo.Access = access;
            // Reads must not cancel an expiry that has yet to be published to the client.
            var next = access.NextExpiry ?? DateTimeOffset.MaxValue;
            _refreshAt.AddOrUpdate(userId, next, (_, pending) => pending < next ? pending : next);

            return access;
        }
    }

    public void Reload()
    {
        Init();

        lock (_sync) {
            foreach (var client in _clients.GetClients.ToArray()) {
                if (client.GetHabbo() is { AccessClosed: false } habbo) {
                    Publish(habbo.Id, GetAccess(habbo.Id));
                }
            }
        }
    }

    public void Refresh(int userId)
    {
        lock (_sync) {
            var access = Resolve(userId);

            using (var connection = _database.Connection()) {
                AccessStore.RefreshRank(connection, userId, access.SecurityLevel);
                Prune(connection, userId);
            }

            Publish(userId, access);
        }
    }


    private Habbo? GetOnlineHabbo(int userId) => _clients.GetClientByUserId(userId)?.GetHabbo() is { AccessClosed: false } habbo ? habbo : null;

    private UserAccess GetAccess(int userId) => _resolved.TryGetValue(userId, out var entry) &&
        ReferenceEquals(GetOnlineHabbo(userId), entry.Habbo) ? entry.Access : Resolve(userId);

    private void Publish(int userId, UserAccess access)
    {
        var client = _clients.GetClientByUserId(userId);

        if (client?.GetHabbo() is not { AccessClosed: false } habbo) {
            return;
        }

        habbo.Access = access;
        client.Send(new UserRightsComposer(UserRightsSnapshot.Capture(access)));
        AccessChanged?.Invoke(habbo);
        _refreshAt[userId] = access.NextExpiry ?? DateTimeOffset.MaxValue;
    }

    private void OnAccessEnded(object? sender, EventArgs args)
    {
        lock (_sync) {
            if (sender is Habbo habbo && _resolved.TryGetValue(habbo.Id, out var entry) && ReferenceEquals(entry.Habbo, habbo)) {
                Evict(entry);
            }
        }
    }

    private void Evict(CachedAccess entry)
    {
        _resolved.TryRemove(entry.Habbo.Id, out _);
        _refreshAt.TryRemove(entry.Habbo.Id, out _);
        entry.Habbo.Disconnected -= OnAccessEnded;
        entry.Habbo.Disposed -= OnAccessEnded;
    }

    public bool Can(int userId, string key) => GetAccess(userId).Can(key);
    public int Limit(int userId, string key, int fallback = 0) => GetAccess(userId).Limit(key, fallback);
    public bool Outranks(int actorId, int targetId) => actorId != targetId && GetAccess(actorId).Outranks(GetAccess(targetId));
    public bool TryGetRole(int roleId, out AccessRole role)
    {
        lock (_sync) {
            return _roles.TryGetValue(roleId, out role!);
        }
    }


    public bool AssignRole(Habbo actor, int targetId, int roleId, DateTimeOffset? expiresAt = null) =>
        Mutate(actor, targetId, "role.assign", new { roleId, expiresAt }, (connection, transaction, actorAccess, targetAccess) =>
        {
            if (!TryGetRole(roleId, out var role) || role.Slug == "default" ||
                !AccessMutationPolicy.CanAssign(actor.Id, targetId, actorAccess, targetAccess, role, _registry) ||
                expiresAt <= _clock.GetUtcNow()) {
                return false;
            }

            AccessStore.AssignRole(connection, transaction, targetId, roleId, actor.Id, expiresAt?.UtcDateTime);

            return true;
        });

    public bool RevokeRole(Habbo actor, int targetId, int roleId) =>
        Mutate(actor, targetId, "role.revoke", new { roleId }, (connection, transaction, actorAccess, targetAccess) =>
        {
            if (!TryGetRole(roleId, out var role) || role.Slug == "default") {
                return false;
            }

            var grantedBy = AccessStore.RoleGrantor(connection, transaction, targetId, roleId);

            if (!AccessMutationPolicy.CanRevoke(actor.Id, targetId, actorAccess, targetAccess, Read(connection, targetId, transaction, roleId), role, grantedBy == actor.Id)) {
                return false;
            }

            return AccessStore.RevokeRole(connection, transaction, targetId, roleId);
        }, checkEdit: false);

    public bool SetOverride(Habbo actor, int targetId, string key, bool deny, string reason, DateTimeOffset? expiresAt = null) =>
        Mutate(actor, targetId, deny ? "permission.deny" : "permission.grant", new { key, reason, expiresAt }, (connection, transaction, actorAccess, _) =>
        {
            if (reason.Length > 512 || expiresAt <= _clock.GetUtcNow() || !ValidPattern(key) ||
                !deny && !AccessMutationPolicy.CanGrant(actorAccess, key, _registry)) {
                return false;
            }

            AccessStore.SetOverride(connection, transaction, targetId, key, deny ? "deny" : "grant", actor.Id, reason, expiresAt?.UtcDateTime);

            return true;
        });

    public bool RemoveOverride(Habbo actor, int targetId, string key) =>
        Mutate(actor, targetId, "permission.remove", new { key }, (connection, transaction, actorAccess, _) =>
        {
            var effect = AccessStore.OverrideEffect(connection, transaction, targetId, key);

            if (effect == null || effect == "deny" && !AccessMutationPolicy.CanGrant(actorAccess, key, _registry)) {
                return false;
            }

            return AccessStore.RemoveOverride(connection, transaction, targetId, key);
        });

    private bool Mutate(Habbo actor, int targetId, string action, object payload, Func<IDbConnection, IDbTransaction, UserAccess, UserAccess, bool> mutation,
        bool checkEdit = true)
    {
        lock (_sync) {
            if (actor.Id == targetId || actor.Id <= 0 || targetId <= 0) {
                return false;
            }

            using var connection = _database.Connection();
            connection.Open();
            using var transaction = connection.BeginTransaction();
            // Serialize authorization with writes to either account, including concurrent administrative mutations.
            var users = AccessStore.LockUsers(connection, transaction, actor.Id, targetId);

            if (users.Length != 2) {
                return false;
            }

            var actorAccess = Read(connection, actor.Id, transaction);
            var targetAccess = Read(connection, targetId, transaction);

            if (checkEdit && !AccessMutationPolicy.CanEdit(actor.Id, targetId, actorAccess, targetAccess) || !mutation(connection, transaction, actorAccess, targetAccess)) {
                return false;
            }

            var resolved = Read(connection, targetId, transaction);
            AccessStore.UpdateRank(connection, transaction, targetId, resolved.SecurityLevel);
            AccessStore.Audit(connection, transaction, actor.Id, action, targetId, JsonSerializer.Serialize(payload));
            transaction.Commit();
            Refresh(targetId);

            return true;
        }
    }

    private bool ValidPattern(string pattern) => pattern.Length <= 191 &&
        (pattern == "*" || _registry.Contains(pattern, StringComparer.Ordinal) || pattern.EndsWith(".*", StringComparison.Ordinal) && _registry.Any(key => UserAccess.Matches(pattern, key)));

    private UserAccess Read(IDbConnection connection, int userId, IDbTransaction? transaction = null, int? withoutRole = null)
    {
        var assignments = new List<RoleAssignment> { new(_roles.Values.Single(role => role.Slug == "default")) };

        foreach (var row in AccessStore.Assignments(connection, userId, transaction)) {
            if (row.RoleId != withoutRole && _roles.TryGetValue(row.RoleId, out var role) && role.Slug != "default") {
                assignments.Add(new(role, row.ExpiresAt));
            }
        }

        var overrides = AccessStore.Overrides(connection, userId, transaction)
            .Select(row => new UserPermissionOverride(row.PermissionKey, row.Effect == "deny", row.ExpiresAt));
        var membership = AccessStore.Membership(connection, userId, transaction)?.ToMembership();

        return UserAccess.Create(assignments, overrides, _registry, _clock, membership);
    }

    private void Prune(IDbConnection connection, int? userId = null)
    {
        var now = _clock.GetUtcNow().UtcDateTime;

        if (connection.State != ConnectionState.Open) {
            connection.Open();
        }

        using var transaction = connection.BeginTransaction();
        AccessStore.Expire(connection, transaction, now, userId);

        if (!userId.HasValue) {
            AccessStore.RebuildRanks(connection, transaction, now, _roles.Values.Single(role => role.Slug == "default").SecurityLevel);
        }

        transaction.Commit();
    }

    private void RefreshExpired()
    {
        try {
            var now = _clock.GetUtcNow();

            foreach (var client in _clients.GetClients.ToArray()) {
                if (client.GetHabbo() is { AccessClosed: false } habbo && _refreshAt.TryGetValue(habbo.Id, out var expiry) && expiry <= now) {
                    Refresh(habbo.Id);
                }
            }
        }
        catch (Exception exception) {
            _logger.LogError(exception, "Refreshing expired access failed");
        }
    }

    public void Dispose()
    {
        _expiryTimer?.Dispose();

        lock (_sync) {
            foreach (var entry in _resolved.Values.ToArray()) {
                Evict(entry);
            }
        }
    }
    private sealed record CachedAccess(Habbo Habbo, UserAccess Access);
}

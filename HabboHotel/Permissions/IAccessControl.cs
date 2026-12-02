using Plus.HabboHotel.Users;

namespace Plus.HabboHotel.Permissions;

public interface IAccessControl
{
    event Action<Habbo>? AccessChanged;
    void Init();
    bool Can(int userId, string key);
    int Limit(int userId, string key, int fallback = 0);
    UserAccess Resolve(int userId);
    void Reload();

    /// <summary>
    /// Adds permission keys that are not part of the emulator itself, for example the keys of a plugin, under the name of their owner.
    /// A second call for the same owner replaces its keys. Roles can then hold these keys like any other key.
    /// </summary>
    void RegisterKeys(string owner, IReadOnlyCollection<PermissionDefinition> keys)
    {
    }
    void Refresh(int userId);
    bool Outranks(int actorId, int targetId);
    bool TryGetRole(int roleId, out AccessRole role);
    bool AssignRole(Habbo actor, int targetId, int roleId, DateTimeOffset? expiresAt = null);
    bool RevokeRole(Habbo actor, int targetId, int roleId);
    bool SetOverride(Habbo actor, int targetId, string key, bool deny, string reason, DateTimeOffset? expiresAt = null);
    bool RemoveOverride(Habbo actor, int targetId, string key);
}

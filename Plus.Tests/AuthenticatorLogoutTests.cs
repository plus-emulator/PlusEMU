using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Moderation;
using Plus.HabboHotel.Users.Authentication.Tasks;
using Plus.HabboHotel.Permissions;
using Plus.HabboHotel.Users;
using Plus.HabboHotel.Users.Authentication;
using Plus.HabboHotel.Users.UserData;
using Plus.Plugins;
using Plus.Tests.Plugins;
using Xunit;

namespace Plus.Tests;

public sealed class AuthenticatorLogoutTests
{
    private const int UserId = 7;

    [Fact]
    public async Task AFailingLogoutTaskDoesNotStopTheOthersOrTheDisconnect()
    {
        var clients = new SharedTestClients();
        var saves = 0;
        var persistence = CatalogSnapshotTestSupport.Proxy<IUserPersistenceService>((name, _) =>
        {
            if (name == nameof(IUserPersistenceService.Save)) {
                saves++;
            }

            return null;
        });
        Habbo? loaded = null;
        var after = new RecordingTask();
        var (session, _) = HabbiconTestSupport.Client(null!);

        Assert.Null(await Login([new FailingTask(), after], clients, persistence, habbo => loaded = habbo).AuthenticateUsingSSO(session, "ticket-for-user-seven"));
        loaded!.OnDisconnect();

        Assert.Equal(1, after.LoggedOut);
        Assert.Equal(1, saves);
        Assert.Null(clients.GetClientByUserId(UserId));
    }

    [Fact]
    public async Task PluginsHearOfALogoutBeforeThePlayerIsSavedAndNeverOfALoginAfterIt()
    {
        var events = new RecordingPluginEvents();
        var plugins = new GamePlugins();
        plugins.Attach(events);
        var order = new List<string>();
        events.Told = line => order.Add(line.Split(' ')[0]);
        var persistence = CatalogSnapshotTestSupport.Proxy<IUserPersistenceService>((name, _) =>
        {
            if (name == nameof(IUserPersistenceService.Save)) {
                order.Add("save");
            }

            return null;
        });
        Habbo? loaded = null;
        var (session, _) = HabbiconTestSupport.Client(null!);

        Assert.Null(await Login([new PluginLogoutTask(plugins)], new SharedTestClients(), persistence, habbo => loaded = habbo).AuthenticateUsingSSO(session, "ticket-for-user-seven"));
        plugins.PlayerLoggedIn(loaded!);
        loaded!.OnDisconnect();
        plugins.PlayerLoggedIn(loaded);

        Assert.Equal(["login", "logout", "save"], order);
        Assert.Equal("logout 7 seven", events.Seen[^1]);
    }

    [Fact]
    public async Task ResumeWaitsForTheAccountGateAndCannotReplaceANewLogin()
    {
        var gate = new AccountSessionGate();
        var clients = new SharedTestClients();
        var (old, _) = HabbiconTestSupport.Client(null!);
        var (current, _) = HabbiconTestSupport.Client(new Habbo { Id = UserId });
        IAuthenticator login = new Authenticator([new DisconnectCurrentOnlineHabboTask(clients)],
            clients, null!, null!, gate, null!, TestLoginThrottle.Off);
        Task<AuthenticationError?> resume;

        using (gate.Enter(UserId)) {
            resume = login.Resume(old, UserId);
            Assert.False(resume.IsCompleted);
            clients.RegisterClient(current, UserId, "seven");
        }

        Assert.Equal(AuthenticationError.LoginProhibited, await resume);
        Assert.Same(current, clients.GetClientByUserId(UserId));
        Assert.False(current.Closed.IsCancellationRequested);
    }

    [Fact]
    public async Task ResumeChecksTheMachineBanBeforeLoadingTheAccount()
    {
        var (session, _) = HabbiconTestSupport.Client(null!);
        session.RecordMachineId("banned");
        var users = CatalogSnapshotTestSupport.Proxy<IUserDataFactory>((name, _) =>
            name == nameof(IUserDataFactory.GetUsernameForHabboById) ? Task.FromResult("seven") : throw new NotSupportedException(name));
        var bans = CatalogSnapshotTestSupport.Proxy<IModerationManager>((_, args) =>
            (ModerationBanType)args[0]! == ModerationBanType.Machine && (string)args[1]! == "banned");
        IAuthenticator login = new Authenticator([new BanLoginCheckTask(bans, users)], new SharedTestClients(),
            users, null!, new AccountSessionGate(), null!, TestLoginThrottle.Off);

        Assert.Equal(AuthenticationError.LoginProhibited, await login.Resume(session, UserId));
        Assert.False(session.IsAuthenticated);
    }

    private static Authenticator Login(IAuthenticationTask[] tasks, SharedTestClients clients, IUserPersistenceService persistence, Action<Habbo> loaded)
    {
        var tickets = CatalogSnapshotTestSupport.Proxy<ISsoTicketStore>((name, _) => name == nameof(ISsoTicketStore.Consume)
            ? Task.FromResult<int?>(UserId)
            : throw new NotSupportedException(name));
        var users = CatalogSnapshotTestSupport.Proxy<IUserDataFactory>((name, _) =>
        {
            if (name != nameof(IUserDataFactory.Create)) {
                throw new NotSupportedException(name);
            }

            var habbo = new Habbo
            {
                Id = UserId,
                Username = "seven",
                Access = UserAccess.Empty,
                SessionStartedAt = DateTimeOffset.UtcNow,
                HabboStats = new(0, 0, 0, 0, 0, 0, 0, 0, 0, ""),
                Persistence = persistence
            };
            habbo.SetHotelServices(clients, TestRoomManager.Unused);
            loaded(habbo);

            return Task.FromResult<Habbo?>(habbo);
        });

        return new Authenticator(tasks, clients, users, tickets, new AccountSessionGate(), persistence, TestLoginThrottle.Off);
    }

    private sealed class FailingTask : IAuthenticationTask
    {
        public void UserLoggedOut(Habbo habbo) => throw new InvalidOperationException("logout task failed");
    }

    private sealed class RecordingTask : IAuthenticationTask
    {
        public int LoggedOut { get; private set; }

        public void UserLoggedOut(Habbo habbo) => LoggedOut++;
    }
}

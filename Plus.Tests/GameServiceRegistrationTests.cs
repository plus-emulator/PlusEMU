using Microsoft.Extensions.DependencyInjection;
using Plus.Core.Composition;
using Plus.HabboHotel.Users.Authentication;
using Plus.HabboHotel.Users.Permissions;
using Plus.HabboHotel.Users.UserData;
using Xunit;

namespace Plus.Tests;

public sealed class GameServiceRegistrationTests
{
    [Fact]
    public void OnePermissionLoaderRunsOnceAtEachStageOfLogin()
    {
        var services = new ServiceCollection();
        services.AddGameServiceTypes();
        services.AddLogging();
        services.AddOptions();
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton(EditorTestSupport.UntouchableDatabase());
        using var provider = services.BuildServiceProvider();
        var loader = Assert.Single(provider.GetServices<IUserDataLoadingTask>().OfType<LoadUserPermissionsTask>());
        var hook = Assert.Single(provider.GetServices<IAuthenticationTask>().OfType<LoadUserPermissionsTask>());

        Assert.Same(loader, hook);
    }
}

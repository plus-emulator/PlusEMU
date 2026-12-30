using Microsoft.Extensions.DependencyInjection;
using Plus.Communication.Packets;
using Plus.Communication.Packets.Incoming.Handshake;
using Plus.Core.Composition;
using Plus.HabboHotel.Users.Authentication;
using Plus.HabboHotel.Users.Permissions;
using Plus.HabboHotel.Users.UserData;
using Xunit;

namespace Plus.Tests;

public sealed class GameServiceRegistrationTests
{
    [Fact]
    public void WorkerRegistersThePacketManagerAndAllPacketEventsOnce()
    {
        var services = new ServiceCollection();
        services.AddGameServiceTypes();
        Assert.Single(services, descriptor => descriptor.ServiceType == typeof(IPacketManager));

        var handlers = typeof(IPacketEvent).Assembly.GetTypes()
            .Where(type => type is { IsClass: true, IsAbstract: false } && typeof(IPacketEvent).IsAssignableFrom(type))
            .Where(type => !type.IsDefined(typeof(Utilities.DependencyInjection.NotInjectedAttribute), false))
            .ToArray();

        Assert.Contains(typeof(SSOTicketEvent), handlers);
        Assert.All(handlers, handler => Assert.Single(services, descriptor => descriptor.ServiceType == handler));
        Assert.Equal(handlers.Length, services.Count(descriptor => descriptor.ServiceType == typeof(IPacketEvent)));
    }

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

using Microsoft.Extensions.DependencyInjection;
using Plus.Communication.Packets;
using Plus.Communication.Packets.Incoming;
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

        var headers = typeof(ClientPacketHeader).GetFields().Where(field => field.IsLiteral && field.FieldType == typeof(uint));
        Assert.All(headers, header => Assert.Single(handlers, handler => handler.Name == header.Name));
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

using System.Reflection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Plus.Communication.Http;
using Plus.Communication.Http.Air;
using Plus.Communication.RCON;
using Plus.Database;
using Plus.Database.Migrator;
using Plus.HabboHotel.Camera;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Users.Authentication;
using Plus.Plugins;
using Plus.Utilities.DependencyInjection;
using Scrutor;

namespace Plus.Core.Composition;

internal static class GameServices
{
    public static IServiceCollection AddGameServices(this IServiceCollection services, IConfiguration configuration, MigrationRunOptions migrationOptions)
    {
        Dapper.DefaultTypeMap.MatchNamesWithUnderscores = true;

        services.AddConfiguration<DatabaseConfiguration>(configuration.GetSection("Database"));
        services.AddConfiguration<RconConfiguration>(configuration.GetSection("Rcon"));
        services.AddConfiguration<CameraConfiguration>(configuration.GetSection("Camera"));
        services.AddConfiguration<WebServerConfiguration>(configuration.GetSection("WebServer"));
        services.AddConfiguration<AirClientConfiguration>(configuration.GetSection("AirClient"));
        services.AddConfiguration<LoginThrottleConfiguration>(configuration.GetSection("LoginThrottle"));
        services.AddConfiguration<ConnectionCheckConfiguration>(configuration.GetSection("ConnectionCheck"));
        services.AddConfiguration<PluginOptions>(configuration.GetSection("Plugins"));

        services.AddGameServiceTypes();
        services.AddSingleton(migrationOptions);

        return services;
    }

    internal static IServiceCollection AddGameServiceTypes(this IServiceCollection services)
    {
        Assembly[] assemblies = [typeof(Program).Assembly, typeof(IStartable).Assembly];
        var interfaces = assemblies.SelectMany(assembly => assembly.GetTypes()).Where(type => type.IsInterface).ToArray();

        foreach (var type in interfaces.Where(type => type.GetCustomAttributes<SingletonAttribute>().Any())) {
            services.AddAssignableTo(assemblies, type, ServiceLifetime.Singleton);
        }

        foreach (var type in interfaces.Where(type => type.GetCustomAttributes<ScopedAttribute>().Any())) {
            services.AddAssignableTo(assemblies, type, ServiceLifetime.Scoped);
        }

        services.Scan(scan => scan.FromAssemblies(assemblies.Append(typeof(IDatabase).Assembly))
            .AddClasses(classes => classes.Where(c => c.GetInterface($"I{c.Name}") != null))
            .UsingRegistrationStrategy(RegistrationStrategy.Skip)
            .AsSelfWithInterfaces()
            .WithSingletonLifetime());

        return services;
    }
}

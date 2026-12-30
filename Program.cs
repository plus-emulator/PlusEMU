using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NLog;
using Plus.Communication.Encryption;
using Plus.Communication.Encryption.Keys;
using Plus.Communication.Revisions;
using Plus.Communication.Worker;
using Plus.Core;
using Plus.Core.Composition;
using Plus.Database.Migrator;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Rooms;
using Plus.PluginHost;
using Plus.Plugins;
using Plus.Utilities.DependencyInjection;
using Scrutor;

namespace Plus;

public static class Program
{
    public static async Task Main(string[] args)
    {
        if (args is ["--check-runtime"]) {
            return;
        }

        if (args is [PluginHostProgram.Switch, .. var hostArguments]) {
            Environment.Exit(PluginHostProgram.Run(hostArguments));

            return;
        }

        if (args is ["--air-build"]) {
            WriteAirBuild(Console.Out);

            return;
        }

        if (args is ["--generate-rsa-key", .. var keyArgs]) {
            Environment.Exit(GenerateRsaKey(keyArgs));

            return;
        }

        var worker = args is ["--worker", ..];
        using var term = worker ? PosixSignalRegistration.Create(PosixSignal.SIGTERM, signal => signal.Cancel = true) : null;
        using var interrupt = worker ? PosixSignalRegistration.Create(PosixSignal.SIGINT, signal => signal.Cancel = true) : null;

        if (worker && args.Length < 4) {
            Console.Error.WriteLine("--worker requires the host's startup data and pipe handles.");
            Environment.ExitCode = 2;

            return;
        }

        if (!TryParseMigrationArguments(args, out var migrationMode, out var migrationOptions)) {
            Environment.Exit(2);

            return;
        }

        var configuration = new ConfigurationBuilder()
            .SetBasePath(Path.Join(Directory.GetCurrentDirectory(), "Config"))
            .AddJsonFile("config.json")
            .Build();

        var services = new ServiceCollection();
        services.AddServerServices(configuration);

        if (!worker && migrationMode == MigrationMode.Startup) {
            Environment.ExitCode = await StartHost(services, args);

            return;
        }

        services.AddGameServices(configuration, migrationOptions);

        if (worker) {
            services.AddWorkerServices(JsonSerializer.Deserialize<WorkerStart>(args[1])!, args[^2], args[^1]);
        }

        var serviceProvider = services.BuildServiceProvider();
        var loggerFactory = serviceProvider.GetRequiredService<ILoggerFactory>();
        ExceptionLogger.Configure(loggerFactory);
        ConsoleCommands.Configure(loggerFactory, serviceProvider.GetRequiredService<IGameClientManager>(),
            serviceProvider.GetRequiredService<IPlannedShutdown>(), serviceProvider.GetRequiredService<IPluginService>());

        Console.ForegroundColor = ConsoleColor.White;
        ConsoleWindow.HideCursor();
        AppDomain.CurrentDomain.UnhandledException += OnUnhandledException;

        if (migrationMode != MigrationMode.Startup) {
            var migrated = await serviceProvider.GetRequiredService<ISchemaMigrator>().Run(migrationMode, migrationOptions);
            LogManager.Shutdown();
            Environment.Exit(migrated ? 0 : 1);

            return;
        }

        var start = serviceProvider.GetRequiredService<WorkerStart>();
        var rooms = serviceProvider.GetRequiredService<IRoomManager>();

        foreach (var (id, until) in start.BlockedRooms) {
            rooms.BlockRoom(id, until);
        }

        if (!await serviceProvider.GetRequiredService<IPlusEnvironment>().Start(start.Restarting) ||
            !serviceProvider.GetRequiredService<WorkerServer>().Start()) {
            Environment.Exit(1);
        }

        await Task.Delay(Timeout.Infinite);
    }

    private static async Task<int> StartHost(IServiceCollection services, string[] args)
    {
        services.AddHostServices();

        using var host = services.BuildServiceProvider();
        HabboEncryptionV2.Initialize(host.GetRequiredService<IHandshakeRsaKeyProvider>().Key);

        return await host.GetRequiredService<WorkerSupervisor>().Run(args);
    }

    public static IServiceCollection AddAssignableTo<T>(this IServiceCollection services, Assembly assembly, ServiceLifetime lifetime = ServiceLifetime.Singleton) => services.AddAssignableTo(new[] { assembly }, typeof(T), lifetime);

    public static IServiceCollection AddAssignableTo<T>(this IServiceCollection services, IEnumerable<Assembly> assemblies, ServiceLifetime lifetime = ServiceLifetime.Singleton) => services.AddAssignableTo(assemblies, typeof(T), lifetime);

    public static IServiceCollection AddAssignableTo(this IServiceCollection services, Assembly assembly, Type type, ServiceLifetime lifetime = ServiceLifetime.Singleton) => services.AddAssignableTo(new[] { assembly }, type, lifetime);

    public static IServiceCollection AddAssignableTo(this IServiceCollection services, IEnumerable<Assembly> assemblies, Type type, ServiceLifetime lifetime = ServiceLifetime.Singleton) =>
        services.AddServiceClasses(assemblies, type.IsAssignableFrom, lifetime);

    internal static IServiceCollection AddServiceClasses(this IServiceCollection services, IEnumerable<Assembly> assemblies,
        Func<Type, bool> matches, ServiceLifetime lifetime) =>
        services.Scan(scan => scan.FromAssemblies(assemblies)
            .AddClasses(classes => classes.Where(t => matches(t) && !t.IsAbstract && !t.IsInterface && !t.IsDefined(typeof(NotInjectedAttribute), false)))
            .UsingRegistrationStrategy(RegistrationStrategy.Append)
            .AsSelfWithInterfaces()
            .WithLifetime(lifetime));

    // --migrate applies pending database migrations and exits, --migrate-status lists them; --migrate-allow-gaps and
    // --migrate-mark-applied <name> settle legacy migrations the startup check could not place (Database/Migrator).
    private static bool TryParseMigrationArguments(string[] args, out MigrationMode mode, out MigrationRunOptions options)
    {
        mode = MigrationMode.Startup;
        options = new MigrationRunOptions();
        var allowGaps = false;
        var markApplied = new List<string>();

        for (var i = 0; i < args.Length; i++) {
            switch (args[i]) {
                case "--migrate":
                    mode = MigrationMode.Apply;
                    break;
                case "--migrate-status":
                    mode = MigrationMode.Status;
                    break;
                case "--migrate-allow-gaps":
                    allowGaps = true;
                    break;
                case "--migrate-mark-applied" when i + 1 < args.Length:
                    markApplied.Add(args[++i]);
                    break;
                case "--migrate-mark-applied":
                    Console.Error.WriteLine("Usage: --migrate-mark-applied <migration file name>");

                    return false;
            }
        }

        options = new MigrationRunOptions(allowGaps, markApplied);

        return true;
    }

    // Writes the one AIR build whose clients can connect, so a release can ship the matching client.
    public static void WriteAirBuild(TextWriter output) => output.WriteLine(new RevisionsCache().InternalRevision.Name);

    // Writes a new 2048-bit handshake key (exponent 65537, what the AIR client uses) and prints its public modulus.
    private static int GenerateRsaKey(string[] args)
    {
        if (args is not [var path]) {
            Console.Error.WriteLine("Usage: \"Plus Emulator\" --generate-rsa-key <private-key.pem>");

            return 2;
        }

        if (File.Exists(path)) {
            Console.Error.WriteLine($"{path} already exists; not overwriting it.");

            return 1;
        }

        var pem = HandshakeRsaKey.GeneratePem();

        using (var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write)) {
            if (!OperatingSystem.IsWindows()) {
                File.SetUnixFileMode(stream.SafeFileHandle, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }

            using var writer = new StreamWriter(stream);
            writer.Write(pem);
        }

        Console.WriteLine($"Wrote {path}. Point Encryption:RsaPrivateKeyFile or {EncryptionConfiguration.PrivateKeyFileVariable} at it and keep it out of git.");
        Console.WriteLine("Public modulus (rsa.modulus in air.json):");
        Console.WriteLine(HandshakeRsaKey.FromPem(pem).ModulusHex);

        return 0;
    }

    public static IServiceCollection AddConfiguration<T>(this IServiceCollection services, IConfigurationSection section)
        where T : class
    {
        services.Configure<T>(section);

        return services;
    }

    private static void OnUnhandledException(object sender, UnhandledExceptionEventArgs args)
    {
        PlusEnvironment.ShutDownAfterCrash((Exception)args.ExceptionObject);
        Thread.Sleep(Timeout.Infinite);
    }
}

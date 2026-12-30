using Plus.Communication.Abstractions;
using Plus.Communication.Flash;

namespace Plus.Communication.Nitro;

public class NitroServerConfiguration : IGameServerOptions
{
    public string[] AllowedOrigins { get; set; } = [];
    public string Name { get; set; } = "Nitro";
    public int Port { get; set; }
    public string Hostname { get; set; } = "127.0.0.1";
    public IEnumerable<string>? TrustedProxies { get; set; }
    public int MaxConnections { get; set; } = 10000;
    public int MaxConnectionsPerIp { get; set; } = 20;

    internal NitroServerConfiguration Validate()
    {
        if (AllowedOrigins == null) {
            throw new InvalidOperationException("Set Nitro:AllowedOrigins to an array of origins.");
        }

        if (MaxConnections < 1) {
            throw new InvalidOperationException("Nitro:MaxConnections must be positive.");
        }

        foreach (var origin in AllowedOrigins) {
            if (!Uri.TryCreate(origin, UriKind.Absolute, out var uri)
                || uri.Scheme is not ("http" or "https")
                || !string.Equals(origin, uri.GetLeftPart(UriPartial.Authority), StringComparison.OrdinalIgnoreCase)
                || uri.UserInfo.Length != 0) {
                throw new InvalidOperationException("Each Nitro:AllowedOrigins entry must be an HTTP or HTTPS origin, such as https://hotel.example.");
            }
        }

        return this;
    }
}

public interface INitroServer : IGameServer { }

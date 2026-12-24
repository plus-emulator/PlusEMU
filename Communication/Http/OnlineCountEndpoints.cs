using System.Net;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Plus.Communication.Abstractions;
using Plus.HabboHotel.GameClients;

namespace Plus.Communication.Http;

/// <summary>
/// GET /api/online-count for vote sites and server lists: <c>{"online": 12}</c>. It gives the number only, never who is online.
/// The count is read at most once in <see cref="Fresh"/>, so many requests cost the hotel nothing. Each visitor address has its own limit.
/// </summary>
public sealed class OnlineCountEndpoints(IGameClientManager clients, ConnectionAdmission proxies, TimeProvider time) : IDisposable
{
    public const string Path = "/api/online-count";
    public const int RequestsPerMinute = 30;
    public static readonly TimeSpan Fresh = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan Window = TimeSpan.FromMinutes(1);

    private readonly PartitionedRateLimiter<IPAddress> _limiter = PartitionedRateLimiter.Create<IPAddress, IPAddress>(address =>
        RateLimitPartition.GetFixedWindowLimiter(address, _ => new() { PermitLimit = RequestsPerMinute, Window = Window, QueueLimit = 0 }));

    private readonly Lock _lock = new();
    private long? _readAt;
    private int _online;

    public void Map(IEndpointRouteBuilder routes) => routes.MapGet(Path, (Delegate)Count);

    public void Dispose() => _limiter.Dispose();

    private IResult Count(HttpContext context)
    {
        using var lease = _limiter.AttemptAcquire(Visitor(context));

        if (!lease.IsAcquired) {
            var wait = lease.TryGetMetadata(MetadataName.RetryAfter, out var after) ? after : Window;
            context.Response.Headers.RetryAfter = $"{Math.Max(1, (int)Math.Ceiling(wait.TotalSeconds))}";

            return Results.Json(new { error = "Too many requests. Please try again later.", code = WebErrors.TooManyRequests }, statusCode: StatusCodes.Status429TooManyRequests);
        }

        return Results.Json(new { online = Online() });
    }

    private int Online()
    {
        lock (_lock) {
            if (_readAt is not { } readAt || time.GetElapsedTime(readAt) >= Fresh) {
                _online = clients.Count;
                _readAt = time.GetTimestamp();
            }

            return _online;
        }
    }

    private IPAddress Visitor(HttpContext context) => context.Connection.RemoteIpAddress is { } peer
        ? ConnectionAdmission.LimitKey(proxies.Resolve(peer, context.Request.Headers.Select(header => (header.Key, header.Value.ToString()))).Address)
        : IPAddress.None;
}

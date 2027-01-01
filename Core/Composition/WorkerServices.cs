using System.IO.Pipes;
using Microsoft.Extensions.DependencyInjection;
using Plus.Communication.Worker;

namespace Plus.Core.Composition;

internal static class WorkerServices
{
    public static IServiceCollection AddWorkerServices(this IServiceCollection services, WorkerStart start, string inputHandle, string outputHandle)
    {
        services.AddSingleton(start);
        services.AddSingleton(GameMessage.Connect(new AnonymousPipeClientStream(PipeDirection.In, inputHandle),
            new AnonymousPipeClientStream(PipeDirection.Out, outputHandle)));
        services.AddSingleton<WorkerServer>();

        return services;
    }
}

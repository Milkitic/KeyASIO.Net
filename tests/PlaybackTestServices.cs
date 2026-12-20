using System;
using System.Threading.Tasks;
using KeyAsio.Application;
using KeyAsio.Application.Abstractions;
using KeyAsio.Configuration;
using KeyAsio.Core.Audio;
using KeyAsio.Sync;
using Microsoft.Extensions.DependencyInjection;

namespace KeyAsio.Testing;

internal static class PlaybackTestServices
{
    public static ServiceProvider Create(AppSettings settings, IAudioDeviceManager? devices = null)
    {
        var services = new ServiceCollection()
            .AddLogging()
            .AddSingleton(settings)
            .AddAudioModule()
            .AddSyncModule()
            .AddApplicationModule()
            .AddSingleton<IApplicationDispatcher, InlineDispatcher>();
        if (devices != null) services.AddSingleton(devices);

        var provider = services.BuildServiceProvider();
        // This also initializes all four sequencers for tests that drive the clock manually.
        _ = provider.GetRequiredService<SyncController>();
        return provider;
    }

    private sealed class InlineDispatcher : IApplicationDispatcher
    {
        public Task InvokeAsync(Action action)
        {
            action();
            return Task.CompletedTask;
        }
    }
}

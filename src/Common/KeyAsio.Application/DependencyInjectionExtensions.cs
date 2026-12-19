using KeyAsio.Application.Models;
using KeyAsio.Application.Services;
using KeyAsio.Configuration;
using KeyAsio.Sync.Abstractions;
using Microsoft.Extensions.DependencyInjection;

namespace KeyAsio.Application;

public static class DependencyInjectionExtensions
{
    public static IServiceCollection AddApplicationModule(this IServiceCollection services)
    {
        services.AddSingleton<ApplicationState>();
        services.AddSingleton<IAppSettingsPersistence, AppSettingsPersistence>();
        services.AddSingleton<IPlaybackRuntimeState>(static provider =>
            provider.GetRequiredService<ApplicationState>());

        services.AddSingleton<SkinManager>();
        services.AddSingleton<ISkinResourceProvider>(static provider =>
            provider.GetRequiredService<SkinManager>());

        return services;
    }
}

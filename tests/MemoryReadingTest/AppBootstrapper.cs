using KeyAsio.Configuration;
using KeyAsio.Sync.Sources;
using KeyAsio.Sync;
using Microsoft.Extensions.DependencyInjection;
using NLog.Extensions.Logging;
using System;

namespace MemoryReadingTest
{
    public static class AppBootstrapper
    {
        public static IServiceProvider InitServices()
        {
            var services = new ServiceCollection();
            services.AddNLog();
            services.AddSingleton(new AppSettings());
            services.AddSingleton<MemoryScan>();
            services.AddSingleton<StableMemoryGameSyncSource>();
            services.AddSingleton<IGameSyncSource>(sp => sp.GetRequiredService<StableMemoryGameSyncSource>());
            services.AddSingleton<GameSyncSourceCoordinator>();
            services.AddSingleton<SyncSessionContext>();
            return services.BuildServiceProvider();
        }

        public static void ConfigureMemoryScan(IServiceProvider provider)
        {
            provider.GetRequiredService<StableMemoryGameSyncSource>().ConfigureIntervals(50, 2);
            provider.GetRequiredService<GameSyncSourceCoordinator>().Start();
        }
    }
}

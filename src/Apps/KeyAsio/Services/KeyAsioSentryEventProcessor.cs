using System.Text;
using KeyAsio.Configuration;
using KeyAsio.Sync;
using KeyAsio.Sync.Services;
using KeyAsio.Common;
using Sentry.Extensibility;

namespace KeyAsio.Services;

public class KeyAsioSentryEventProcessor : ISentryEventProcessor
{
    private readonly SyncSessionContext _syncSessionContext;
    private readonly GameplaySessionManager _gameplaySessionManager;
    private readonly AppSettings _appSettings;

    public KeyAsioSentryEventProcessor(
        SyncSessionContext syncSessionContext,
        GameplaySessionManager gameplaySessionManager,
        AppSettings appSettings)
    {
        _syncSessionContext = syncSessionContext;
        _gameplaySessionManager = gameplaySessionManager;
        _appSettings = appSettings;
    }

    internal static void ConfigureReporting(SentryOptions options, AppSettingsLogging settings)
    {
        // Structured logs bypass event processors. Check the live setting for both pipelines, even during startup.
        options.SetBeforeSendLog(log => IsEnabled(settings) ? log : null);
        options.SetBeforeSend(e => IsEnabled(settings) ? e : null);
    }

    private static bool IsEnabled(AppSettingsLogging settings)
    {
#if DEBUG
        return false;
#else
        return settings.EnableErrorReporting == true;
#endif
    }

    public SentryEvent? Process(SentryEvent @event)
    {
        if (!IsEnabled(_appSettings.Logging))
        {
            return null;
        }

        @event.SetTag("osu.filename_real", _gameplaySessionManager.OsuFile?.ToString() ?? "");
        @event.SetTag("osu.status", _syncSessionContext.OsuStatus.ToString());

        var username = _syncSessionContext.Username;
        var finalUsername = string.IsNullOrEmpty(username)
            ? EncodeUtils.FromBase64StringEmptyIfError(_appSettings.Logging.PlayerBase64 ?? "", Encoding.ASCII)
            : username;

        @event.SetTag("osu.username", finalUsername ?? "");

        return @event;
    }
}

using System.Collections.Concurrent;
using System.Text;
using KeyAsio.Configuration;
using KeyAsio.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Moq;
using Sentry.Extensibility;
using Sentry.Protocol.Envelopes;

namespace KeyAsio.UnitTests;

public sealed class StartupTests
{
    [Fact]
    public void SentryCapturesErrorsButKeepsWarningsAsBreadcrumbs()
    {
        var events = new List<SentryEvent>();
        using var sentry = new EmbeddedSentryConfiguration(options =>
        {
            options.Dsn = "https://test@example.invalid/1";
            options.Transport = Mock.Of<ITransport>();
            options.SetBeforeSend(e =>
            {
                events.Add(e);
                return null;
            });
        });
        using var host = new HostBuilder()
            .ConfigureLogging(Program.AddSentryLogging)
            .Build();
        var logger = host.Services.GetRequiredService<ILogger<StartupTests>>();

        logger.LogWarning("Before failure");
        logger.LogError("Test failure");

        var error = Assert.Single(events);
        Assert.Equal(SentryLevel.Error, error.Level);
        Assert.Contains(error.Breadcrumbs, b => b.Message == "Before failure");
    }

    [Fact]
    public async Task StructuredLogsFollowLiveReportingPreference()
    {
        var settings = new AppSettingsLogging();
        var transport = new RecordingTransport();
        using var sentry = new EmbeddedSentryConfiguration(options =>
        {
            options.Dsn = "https://test@example.invalid/1";
            options.Transport = transport;
            KeyAsioSentryEventProcessor.ConfigureReporting(options, settings);
        });
        using var host = new HostBuilder().ConfigureLogging(Program.AddSentryLogging).Build();
        var logger = host.Services.GetRequiredService<ILogger<StartupTests>>();

        logger.LogInformation("Before consent");
        settings.EnableErrorReporting = true;
        logger.LogInformation("Sample rate {SampleRate}", 48000);
        settings.EnableErrorReporting = false;
        logger.LogInformation("After opt-out");
        await SentrySdk.FlushAsync();

        var logs = string.Join("\n", transport.Logs);
#if DEBUG
        Assert.Empty(logs);
#else
        Assert.Contains("Sample rate 48000", logs);
        Assert.Contains("sentry.message.parameter.SampleRate", logs);
        Assert.DoesNotContain("Before consent", logs);
        Assert.DoesNotContain("After opt-out", logs);
#endif
    }

    private sealed class RecordingTransport : ITransport
    {
        public ConcurrentQueue<string> Logs { get; } = new();

        public Task SendEnvelopeAsync(Envelope envelope, CancellationToken cancellationToken = default)
        {
            foreach (var item in envelope.Items)
            {
                if (item.Header["type"] is not "log") continue;
                using var stream = new MemoryStream();
                item.Serialize(stream, null);
                Logs.Enqueue(Encoding.UTF8.GetString(stream.ToArray()));
            }
            return Task.CompletedTask;
        }
    }
}

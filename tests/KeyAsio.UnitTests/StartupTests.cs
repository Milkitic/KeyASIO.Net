using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Moq;
using Sentry.Extensibility;

namespace KeyAsio.UnitTests;

public sealed class StartupTests
{
    [Fact]
    public void HostBuildsWithEmbeddedSentryConfiguration()
    {
        using var host = new HostBuilder()
            .ConfigureLogging(logging => logging.AddSentry(options =>
            {
                EmbeddedSentryConfiguration.Configure(options);
                // The publish workflow injects a real DSN before running the tests.
                options.Transport = Mock.Of<ITransport>();
            }))
            .Build();
    }
}

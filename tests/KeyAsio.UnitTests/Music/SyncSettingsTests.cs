using KeyAsio.Configuration;
using KeyAsio.Configuration.Serialization;
using KeyAsio.Core.Audio.SampleProviders.BalancePans;

namespace KeyAsio.UnitTests.Music;

public sealed class SyncSettingsTests
{
    [Theory]
    [InlineData("MidSide", true)]
    [InlineData("ProMixFocus", false)]
    [InlineData("CenterFocus", true)]
    public void ExistingSettings_PreserveMusicAndBalance(string mode, bool enabled)
    {
        var yaml = $"""
            sync:
              enableMixSync: {enabled.ToString().ToLowerInvariant()}
              playback:
                balanceMode: "{mode}" # existing preset
            """;

        var converter = MyYamlConfigurationConverter.Instance;
        var settings = Assert.IsType<AppSettings>(converter.DeserializeSettings(yaml, typeof(AppSettings)));
        Assert.Equal(enabled, settings.Sync.EnableMixSync);
        Assert.Equal(BalanceMode.CenterFocus, settings.Sync.Playback.BalanceMode);
        Assert.Contains("balanceMode: CenterFocus", converter.SerializeSettings(settings));
    }
}

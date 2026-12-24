using System.Reflection.PortableExecutable;
using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;
using Avalonia;
using KeyAsio.Common;
using KeyAsio.Configuration;
using KeyAsio.Configuration.Serialization;
using KeyAsio.Core.Audio;
using KeyAsio.Core.Audio.SampleProviders.BalancePans;
using KeyAsio.Core.Memory.Configuration;
using KeyAsio.Sync.Sources;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NAudio.Wave;

namespace KeyAsio.PublishTests;

internal static class PublishChecks
{
    [STAThread]
    public static int Main(string[] args)
    {
        try
        {
            if (args is ["--wait-for-update-test"])
            {
                Console.ReadLine();
                return 0;
            }

            if (args is not ([_, "satori" or "stock"] or [_, "satori" or "stock", "--require-signature"]))
                throw new ArgumentException("Expected <publish-directory> <satori|stock> [--require-signature].");

            Check(args[0], expectSatori: args[1] == "satori", requireSignature: args.Length == 3);
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex);
            return 1;
        }
    }

    private static void Check(string directory, bool expectSatori, bool requireSignature)
    {
        var executable = Path.Combine(directory, "KeyASIO.exe");
        if (!File.Exists(executable) || Directory.GetFileSystemEntries(directory).Length != 1)
            throw new InvalidDataException($"Expected only KeyASIO.exe in {directory}.");

        // Single-file CoreCLR is compiled into the host. Compare its code, ignoring the
        // application-specific resources, bundled assemblies and optional signature.
        using var app = new PEReader(File.OpenRead(executable));
        using var runner = new PEReader(File.OpenRead(Environment.ProcessPath!));
        var code = app.GetSectionData(".text").GetContent();
        if (code.IsEmpty || !code.AsSpan().SequenceEqual(runner.GetSectionData(".text").GetContent().AsSpan()))
            throw new InvalidDataException("The application and test host contain different runtime code.");

        if (!RuntimeFeature.IsDynamicCodeCompiled || RuntimeInfo.IsSatori != expectSatori)
            throw new InvalidOperationException($"Unexpected runtime. JIT={RuntimeFeature.IsDynamicCodeCompiled}, Satori={RuntimeInfo.IsSatori}.");
        if (Environment.GetEnvironmentVariable("DOTNET_EnableAVX") == "0" &&
            (Avx.IsSupported || Vector256.IsHardwareAccelerated || !Sse2.IsSupported))
            throw new InvalidOperationException("Expected the SSE2 fallback without AVX.");
        CheckStereoBalance();
        // A 512-bit host would otherwise skip the provider's 256-bit loop.
        if (Vector512.IsHardwareAccelerated && ProfessionalBalanceProvider.EnableAvx512)
        {
            try
            {
                ProfessionalBalanceProvider.EnableAvx512 = false;
                CheckStereoBalance();
            }
            finally
            {
                ProfessionalBalanceProvider.EnableAvx512 = true;
            }
        }
        if (requireSignature && !Secrets.VerifyUtils.VerifyFile(executable))
            throw new InvalidDataException("The published executable did not pass signature verification.");
        if (Environment.GetEnvironmentVariable("DOTNET_EnableAVX") != "0")
            PortableUpdateChecks.CheckHandoff(executable);
        if (MemoryProfile.Parse(MemoryRules.Read()).Values.Count == 0)
            throw new InvalidDataException("The memory rules contain no values.");

        // Exercise reflection-based deserialization in the trimmed assemblies without network access.
        var release = new Octokit.Internal.SimpleJsonSerializer().Deserialize<Octokit.Release>(
            """
            {"tag_name":"v1.2.3","assets":[
                {"name":"KeyAsio.Net-v1.2.3-win64-stock-portable.zip","size":100},
                {"name":"KeyAsio.Net-v1.2.3-win64-satori-portable.zip","size":100},
                {"name":"KeyAsio.Net-v1.2.3-win64-stock-setup.exe","size":200},
                {"name":"KeyAsio.Net-v1.2.3-win64-satori-setup.exe","size":200}
            ]}
            """);
        var portable = Services.UpdateInstaller.SelectAsset(release, "win64", RuntimeInfo.IsSatori, installed: false);
        var setup = Services.UpdateInstaller.SelectAsset(release, "win64", RuntimeInfo.IsSatori, installed: true);
        var prefix = $"KeyAsio.Net-v1.2.3-win64-{(expectSatori ? "satori" : "stock")}";
        if (portable?.Name != $"{prefix}-portable.zip" || portable.Size != 100 ||
            setup?.Name != $"{prefix}-setup.exe" || setup.Size != 200)
            throw new InvalidDataException("Could not read release metadata.");

        using var map = new MemoryStream("osu file format v14\n\n[General]\nAudioFilename: test.wav\n"u8.ToArray());
        if (Coosu.Beatmap.OsuFile.ReadFromStream(map).General?.AudioFilename != "test.wav")
            throw new InvalidDataException("Could not read beatmap metadata.");

        var converter = MyYamlConfigurationConverter.Instance;
        var settings = new AppSettings();
        settings.Audio.SampleRate = 44100;
        settings.Audio.PlaybackDevice = new DeviceDescription
        {
            WavePlayerType = WavePlayerType.ASIO,
            DeviceId = "smoke",
            ForceASIOBufferSize = 128
        };
        string yaml = converter.SerializeSettings(settings);
        var restored = (AppSettings)converter.DeserializeSettings(yaml, typeof(AppSettings));
        if (restored.Audio.SampleRate != 44100 || restored.Audio.PlaybackDevice is not
            { WavePlayerType: WavePlayerType.ASIO, DeviceId: "smoke", ForceASIOBufferSize: 128 })
            throw new InvalidDataException("Audio settings did not survive YAML serialization.");

        using var sentry = new EmbeddedSentryConfiguration(options =>
        {
            options.Dsn = string.Empty;
            Services.KeyAsioSentryEventProcessor.ConfigureReporting(options, restored.Logging);
        });
        using var host = Program.CreateHostBuilder(restored).ConfigureLogging(Program.AddSentryLogging).Build();
        if (NLog.LogManager.Configuration?.FindTargetByName("logfile") == null)
            throw new InvalidDataException("Missing NLog file target.");
        RuntimeInfo.CheckCoreClr(host.Services.GetRequiredService<ILogger<RuntimeInfo>>());
        Program.BuildAvaloniaApp().SetupWithoutStarting();
        _ = new Views.Pages.DashboardPage();
        _ = new Views.Pages.AudioEnginePage();
        _ = new Views.Pages.SettingsPage();
        _ = new Views.Pages.SyncModePage();
        _ = new Views.Dialogs.PresetSelectionDialog();
        _ = new Views.Dialogs.UpdateDialogView();
        _ = new Views.Controls.VolumeMixerControl();
        _ = new Views.Controls.WizardAudioConfigView();
        Application.Localization.LocalizationService.Instance.NotifyLanguageChanged();
        var devices = host.Services.GetRequiredService<IAudioDeviceManager>();
        var outputs = devices.GetCachedAvailableDevicesAsync().GetAwaiter().GetResult();
        Console.WriteLine($"Publish smoke test passed. Satori={RuntimeInfo.IsSatori}, JIT enabled, {outputs.Count} output entries. " +
                          $"SSE2={Sse2.IsSupported}, AVX2={Avx2.IsSupported}, Vector256={Vector256.IsHardwareAccelerated}, Vector512={Vector512.IsHardwareAccelerated}.");
    }

    private static void CheckStereoBalance()
    {
        // 15 frames exercise the widest available loop, the 128-bit loop and a scalar tail.
        // Binary fractions keep the reference calculation exact at every width.
        var input = new float[30];
        for (int i = 0; i < input.Length; i++) input[i] = (i % 7 - 3) / 8f;
        var pan = new ProfessionalBalanceProvider
        {
            Source = new StereoSamples(input),
            Mode = BalanceMode.CenterFocus,
            Balance = 0.5f
        };
        Span<float> output = stackalloc float[input.Length];
        if (pan.Read(output) != input.Length)
            throw new InvalidDataException("Incomplete stereo buffer.");
        for (int i = 0; i < input.Length; i += 2)
        {
            float mid = (input[i] + input[i + 1]) * 0.5f;
            float side = (input[i] - input[i + 1]) * 0.25f;
            if (output[i] != mid * 0.75f + side || output[i + 1] != mid * 1.25f - side)
                throw new InvalidDataException($"Incorrect stereo balance at frame {i / 2}.");
        }
        Console.WriteLine($"Stereo balance passed. EnableAvx512={ProfessionalBalanceProvider.EnableAvx512}, " +
                          $"Vector512={Vector512.IsHardwareAccelerated}, Vector256={Vector256.IsHardwareAccelerated}.");
    }

    private sealed class StereoSamples(float[] samples) : ISampleProvider
    {
        public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(48000, 2);

        public int Read(Span<float> buffer)
        {
            samples.CopyTo(buffer);
            return samples.Length;
        }
    }
}

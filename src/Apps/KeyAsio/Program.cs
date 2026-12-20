using Avalonia;
using KeyAsio.Application;
using KeyAsio.Application.Services;
using KeyAsio.Common;
using KeyAsio.Configuration;
using KeyAsio.Configuration.Serialization;
using KeyAsio.Core.Audio;
using KeyAsio.Core.Memory.Utils;
using KeyAsio.Lang;
using KeyAsio.Services;
using KeyAsio.Sync;
using KeyAsio.Utils;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Milki.Extensions.Configuration;
using NLog.Extensions.Logging;
using Sentry.Extensibility;
using System.Diagnostics;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.WindowsAndMessaging;

namespace KeyAsio;

internal sealed class Program
{
    internal static IHost Host { get; private set; } = null!;

    // Initialization code. Don't use any Avalonia, third-party APIs or any
    // SynchronizationContext-reliant code before AppMain is called: things aren't initialized
    // yet and stuff might break.
    [STAThread]
    public static async Task Main(string[] args)
    {
        if (args is ["--aot-smoke-test"])
        {
            try
            {
                RunAotSmokeTest();
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine(ex);
                Environment.ExitCode = 1;
            }
            return;
        }

        AppDomain.CurrentDomain.UnhandledException += CurrentDomain_UnhandledException;

        var configFolder = ".";
        if (!IsDirectoryWritable(configFolder))
        {
            var appData = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "KeyAsio");
            if (!Directory.Exists(appData))
            {
                Directory.CreateDirectory(appData);
            }

            // Migrate existing config if local is readable but not writable
            var localConfig = Path.Combine(configFolder, "appsettings.yaml");
            var appDataConfig = Path.Combine(appData, "appsettings.yaml");
            if (File.Exists(localConfig) && !File.Exists(appDataConfig))
            {
                try
                {
                    File.Copy(localConfig, appDataConfig);
                }
                catch
                {
                    // Ignore copy errors
                }
            }

            configFolder = appData;
        }

        var appSettings = ConfigurationFactory.GetConfiguration<AppSettings>(
            configFolder, "appsettings.yaml", MyYamlConfigurationConverter.Instance);
        Mutex? mutex = null;
        if (!appSettings.General.AllowMultipleInstance)
        {
            mutex = new Mutex(true, "KeyAsio.Net", out bool createNew);
            if (!createNew)
            {
                try
                {
                    await using var client = new System.IO.Pipes.NamedPipeClientStream(".", IpcService.PipeName, System.IO.Pipes.PipeDirection.Out);
                    await client.ConnectAsync(1000);
                    await using var writer = new StreamWriter(client);
                    await writer.WriteAsync("SHOW_WINDOW");
                    await writer.FlushAsync();
                    return;
                }
                catch
                {
                    // Ignore
                }

                // logic to bring existing V3 instance to foreground
                var processName = Process.GetCurrentProcess().ProcessName;
                var process = Process
                    .GetProcessesByName(processName)
                    .FirstOrDefault(k => k.Id != Environment.ProcessId && k.MainWindowHandle != IntPtr.Zero);
                if (process == null || !OperatingSystem.IsWindowsVersionAtLeast(5)) return;
                PInvoke.ShowWindow((HWND)process.MainWindowHandle, SHOW_WINDOW_CMD.SW_RESTORE);
                PInvoke.SetForegroundWindow((HWND)process.MainWindowHandle);
                return;
            }
        }

        if (!OperatingSystem.IsWindowsVersionAtLeast(6))
        {
            throw new PlatformNotSupportedException(
                string.Format(SR.Error_OSNotSupported, Environment.OSVersion.Version));
        }

        if (appSettings.Logging.EnableDebugConsole)
        {
            ConsoleManager.Show();
        }

        Host = CreateHost(appSettings);

        var processors = Host.Services.GetServices<ISentryEventProcessor>();
        SentrySdk.ConfigureScope(scope =>
        {
            foreach (var processor in processors)
            {
                scope.AddEventProcessor(processor);
            }
        });

        try
        {
            RuntimeInfo.CheckCoreClr(Host.Services.GetRequiredService<ILogger<RuntimeInfo>>());

            if (OperatingSystem.IsWindowsVersionAtLeast(8))
                PowerThrottling.DisableThrottling();

            await Host.RunAsync();
        }
        finally
        {
            Host?.Dispose();
            mutex?.Dispose();
        }
    }

    private static IHost CreateHost(AppSettings appSettings) =>
        Microsoft.Extensions.Hosting.Host.CreateDefaultBuilder()
            .ConfigureLogging(logging =>
            {
                logging.ClearProviders();
                logging.AddNLog("nlog.config");
                logging.AddSentry(options =>
                {
                    EmbeddedSentryConfiguration.Configure(options);
                    options.MinimumEventLevel = LogLevel.Error;
                    options.HttpProxy = HttpClient.DefaultProxy;
                    options.ShutdownTimeout = TimeSpan.FromSeconds(5);
#if !RELEASE
                    var diagnosticLoggerFactory = LoggerFactory.Create(builder =>
                    {
                        builder.AddNLog("nlog.config");
                        builder.SetMinimumLevel(LogLevel.Debug);
                    });
                    options.DiagnosticLogger =
                        new MicrosoftDiagnosticLogger(diagnosticLoggerFactory.CreateLogger("SentryDiagnostic"));
#endif
                });
            })
            .ConfigureServices(services => services
                .AddSingleton<App>()
                .AddSingleton<UpdateService>()
                .AddSingleton<RtssMonitorService>()
                .AddSingleton<ISentryEventProcessor, KeyAsioSentryEventProcessor>()
                .AddAudioModule()
                .AddSyncModule()
                .AddApplicationModule()
                .AddGuiModule()
                .AddSingleton(appSettings))
            .Build();

    // Exercise the published executable without loading user settings, starting hosted services,
    // opening a playback stream, installing hooks or taking the desktop single-instance mutex.
    private static void RunAotSmokeTest()
    {
        if (System.Runtime.CompilerServices.RuntimeFeature.IsDynamicCodeSupported)
            throw new InvalidOperationException("Run this check on the Native AOT publish.");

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

        using var host = Host = CreateHost(restored);
        BuildAvaloniaApp().SetupWithoutStarting();
        _ = new Views.Pages.AudioEnginePage();
        _ = new Views.Controls.VolumeMixerControl();
        _ = new Views.Controls.WizardAudioConfigView();
        Application.Localization.LocalizationService.Instance.NotifyLanguageChanged();
        var devices = host.Services.GetRequiredService<IAudioDeviceManager>();
        var outputs = devices.GetCachedAvailableDevicesAsync().GetAwaiter().GetResult();
        Console.WriteLine($"Native AOT smoke test passed. Found {outputs.Count} output entries. " +
                          $"AVX2 enabled: {System.Runtime.Intrinsics.X86.Avx2.IsSupported}.");
    }

    // Avalonia configuration, don't remove; also used by visual designer.
    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
#if DEBUG
            .WithDeveloperTools()
#endif
            .LogToTrace();

    private static void CurrentDomain_UnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        var exception = (Exception)e.ExceptionObject;
        MessageBox.Error(AppExtensions.CurrentDesktop?.MainWindow == null
                ? "Unhandled error occurs while starting KeyASIO..."
                : "Unhandled error occurs while KeyASIO is running...", "Program critical error",
            title: "KeyASIO.Net", detail: exception.ToFullTypeMessage());
    }

    private static bool IsDirectoryWritable(string dirPath)
    {
        try
        {
            using (File.Create(Path.Combine(dirPath, Path.GetRandomFileName()), 1, FileOptions.DeleteOnClose))
            { }
            return true;
        }
        catch
        {
            return false;
        }
    }
}

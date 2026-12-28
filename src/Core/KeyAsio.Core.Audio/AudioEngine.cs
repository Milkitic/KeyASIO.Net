using System.ComponentModel;
using System.Runtime.CompilerServices;
using KeyAsio.Core.Audio.Broadcast;
using KeyAsio.Core.Audio.SampleProviders;
using KeyAsio.Core.Audio.SampleProviders.Limiters;
using Microsoft.Extensions.Logging;
using Milki.Extensions.Threading;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;
using NAudio.Wave;

namespace KeyAsio.Core.Audio;

public class AudioEngine : IPlaybackEngine, INotifyPropertyChanged
{
    private readonly IAudioDeviceManager _audioDeviceManager;
    private readonly ILogger<AudioEngine> _logger;
    private readonly Lock _deviceLock = new();
    private SingleSynchronizationContext? _ownedContext;
    private bool _disposed;

    private readonly EnhancedVolumeSampleProvider _effectVolumeSampleProvider = new(null) { ExcludeFromPool = true };
    private readonly EnhancedVolumeSampleProvider _musicVolumeSampleProvider = new(null) { ExcludeFromPool = true };
    private readonly EnhancedVolumeSampleProvider _mainVolumeSampleProvider = new(null) { ExcludeFromPool = true };
    private readonly ObsAudioTapSink _obsAudioTapSink = new();
    private readonly AudioTapSampleProvider _effectTap;
    private readonly AudioTapSampleProvider _musicTap;
    private DynamicLimiterProvider? _limiterProvider;
    private LimiterType _limiterType = LimiterType.Peak;

    public event Action<DeviceDescription>? DeviceStarted;
    public event Action? DeviceStopped;
    public event Action<Exception>? DeviceError;

    public AudioEngine(IAudioDeviceManager audioDeviceManager, ILogger<AudioEngine>? logger = null)
    {
        _audioDeviceManager = audioDeviceManager;
        _logger = logger ?? Microsoft.Extensions.Logging.Abstractions.NullLogger<AudioEngine>.Instance;
        _effectTap = new AudioTapSampleProvider(_effectVolumeSampleProvider, _obsAudioTapSink, ObsAudioChannel.Effects);
        _musicTap = new AudioTapSampleProvider(_musicVolumeSampleProvider, _obsAudioTapSink, ObsAudioChannel.Music);
    }

    public IWavePlayer? CurrentDevice { get; private set; }

    public DeviceDescription? CurrentDeviceDescription
    {
        get;
        private set => SetField(ref field, value);
    }

    public WaveFormat EngineWaveFormat
    {
        get;
        private set => SetField(ref field, value);
    } = null!;

    public WaveFormat SourceWaveFormat { get; private set; } = null!;

    public IMixingSampleProvider EffectMixer { get; private set; } = null!;
    public IMixingSampleProvider MusicMixer { get; private set; } = null!;
    public IMixingSampleProvider RootMixer { get; private set; } = null!;
    public ISampleProvider RootSampleProvider { get; private set; } = null!;

    public LimiterType LimiterType
    {
        get => _limiterType;
        set
        {
            _limiterType = value;
            _limiterProvider?.UpdateLimiter(value);
        }
    }

    public float MainVolume
    {
        get => _mainVolumeSampleProvider.Volume;
        set => _mainVolumeSampleProvider.Volume = value;
    }

    public float EffectVolume
    {
        get => _effectVolumeSampleProvider.Volume;
        set => _effectVolumeSampleProvider.Volume = value;
    }

    public float MusicVolume
    {
        get => _musicVolumeSampleProvider.Volume;
        set => _musicVolumeSampleProvider.Volume = value;
    }

    public bool EnableObsBroadcast
    {
        get => _obsAudioTapSink.IsEnabled;
        set => _obsAudioTapSink.IsEnabled = value;
    }

    public void StartDevice(DeviceDescription? deviceDescription, WaveFormat? waveFormat = null)
    {
        try
        {
            lock (_deviceLock)
            {
                StartDeviceCore(deviceDescription, waveFormat);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error while starting audio device.");
            DeviceError?.Invoke(ex);
            throw;
        }
    }

    private void StartDeviceCore(DeviceDescription? deviceDescription, WaveFormat? waveFormat = null)
    {
        waveFormat ??= new WaveFormat(44100, 2);

        if (CurrentDevice != null &&
            SourceWaveFormat != null &&
            SourceWaveFormat.SampleRate == waveFormat.SampleRate &&
            SourceWaveFormat.Channels == waveFormat.Channels &&
            DeviceComparer.AreSettingsEqual(deviceDescription, CurrentDeviceDescription))
        {
            return;
        }

        if (CurrentDevice != null)
        {
            StopDeviceCore();
        }

        ObjectDisposedException.ThrowIf(_disposed, this);
        var creationDeviceDescription = PrepareDeviceDescriptionForCreation(deviceDescription, waveFormat);
        var (outputDevice, actualDescription) = OpenAndPlay(creationDeviceDescription, waveFormat);
        CurrentDevice = outputDevice;
        CurrentDeviceDescription = RestoreDeviceDescriptionForState(deviceDescription, actualDescription);

        if (OperatingSystem.IsWindows() && outputDevice is AsioWavePlayer asio)
        {
            asio.Device.DriverResetRequest += OnAsioDriverResetRequest;
            asio.Device.LatenciesChanged += OnAsioLatenciesChanged;
        }

        _obsAudioTapSink.SetDeviceActive(true);
        DeviceStarted?.Invoke(CurrentDeviceDescription);
    }

    private void ConfigureMixer(WaveFormat waveFormat, WaveFormat newWaveFormat)
    {
        bool waveFormatChanged = EngineWaveFormat == null! ||
                                 EngineWaveFormat.SampleRate != newWaveFormat.SampleRate ||
                                 EngineWaveFormat.Channels != newWaveFormat.Channels;

        SourceWaveFormat = waveFormat;
        EngineWaveFormat = newWaveFormat;

        if (waveFormatChanged)
        {
            RootMixer = new QueueMixingSampleProvider(EngineWaveFormat)
            {
                ReadFully = true
            };
            EffectMixer = new QueueMixingSampleProvider(EngineWaveFormat)
            {
                ReadFully = true,
                WantsKeep = true
            };
            _effectVolumeSampleProvider.Source = EffectMixer;

            MusicMixer = new QueueMixingSampleProvider(EngineWaveFormat)
            {
                ReadFully = true,
                WantsKeep = true
            };
            _musicVolumeSampleProvider.Source = MusicMixer;
            RootMixer.AddMixerInput(_effectTap);
            RootMixer.AddMixerInput(_musicTap);

            _mainVolumeSampleProvider.Source = RootMixer;
            _limiterProvider = new DynamicLimiterProvider(_mainVolumeSampleProvider, _limiterType);
        }
        else
        {
            _effectVolumeSampleProvider.Source = EffectMixer;
            _musicVolumeSampleProvider.Source = MusicMixer;
            _mainVolumeSampleProvider.Source = RootMixer;
            if (_limiterProvider == null)
            {
                _limiterProvider = new DynamicLimiterProvider(_mainVolumeSampleProvider, _limiterType);
            }
        }

        RootSampleProvider = new AudioTapSampleProvider(_limiterProvider, _obsAudioTapSink, ObsAudioChannel.Master);
        _obsAudioTapSink.ConfigureFormat(EngineWaveFormat.SampleRate, EngineWaveFormat.Channels);
    }

    private WaveFormat GetEngineFormat(IWavePlayer player, DeviceDescription settings, WaveFormat requested)
    {
        var format = WaveFormat.CreateIeeeFloatWaveFormat(requested.SampleRate, requested.Channels);
        if (!OperatingSystem.IsWindows() || player is not WasapiPlayer wasapi ||
            !AudioBufferPolicy.RequestMinimumPeriod(settings) || settings.IsExclusive)
            return format;

        // IAudioClient3 accepts only the shared engine's rate. Render the entire graph at
        // that rate when the driver can use it, keeping the user's saved rate for rollback.
        try
        {
            int rate = wasapi.DeviceMixFormat.SampleRate;
            if (rate == requested.SampleRate) return format;
            var native = WaveFormat.CreateIeeeFloatWaveFormat(rate, requested.Channels);
            if (wasapi.GetPlaybackCapability(native).LowLatencyActive)
            {
                _logger.LogInformation("Using the WASAPI shared mix rate of {Rate} Hz for low latency.", rate);
                return native;
            }
        }
        catch (System.Runtime.InteropServices.COMException ex)
        {
            _logger.LogWarning(ex, "Could not query the WASAPI mix format. Using the configured sample rate.");
        }
        return format;
    }

    private (IWavePlayer, DeviceDescription) InitializeOutput(DeviceDescription? description, WaveFormat waveFormat)
    {
        var (player, actual) = _audioDeviceManager.CreateDevice(description, SynchronizationContext.Current);
        try
        {
            var output = OperatingSystem.IsWindows() && player is WasapiWavePlayer owned ? owned.Player : player;
            ConfigureMixer(waveFormat, GetEngineFormat(output, actual, waveFormat));
            player.Init(RootSampleProvider);
            PrepareRealtimeBuffers(player);
            player.Play();
            if (OperatingSystem.IsWindows() && player is AsioWavePlayer asio)
                actual = asio.GetDescription(actual);
            else if (OperatingSystem.IsWindows() && output is WasapiPlayer wasapi)
            {
                actual = actual with
                {
                    WasapiRawModeUnavailable = false,
                    WasapiLatencyMs = wasapi.LatencyMilliseconds,
                    WasapiLowLatencyActive = wasapi.LowLatencyActive,
                    WasapiLowLatencyUnavailableReason = wasapi.LowLatencyUnavailableReason
                };
                if (wasapi.LowLatencyUnavailableReason is { } reason)
                    _logger.LogWarning("WASAPI fell back to standard shared mode. {Reason}", reason);
            }
            return (player, actual);
        }
        catch
        {
            player.Dispose();
            throw;
        }
    }

    private void PrepareRealtimeBuffers(IWavePlayer player)
    {
        int frames = player switch
        {
            AsioWavePlayer asio when OperatingSystem.IsWindows() => asio.FramesPerBuffer,
            IWaveLatency latency => AudioBufferPolicy.RealtimePreallocationFrames(
                latency.AverageLatency, EngineWaveFormat.SampleRate),
            _ => 0
        };

        if (frames <= 0) return;
        int samples = checked(frames * EngineWaveFormat.Channels);

        if (RootMixer is QueueMixingSampleProvider root)
            root.PrepareForPlayback(samples);
        if (EffectMixer is QueueMixingSampleProvider effects)
            effects.PrepareForPlayback(samples);
        if (MusicMixer is QueueMixingSampleProvider music)
            music.PrepareForPlayback(samples);
    }

    private static bool IsRawModeRejection(Exception error)
    {
        if (!OperatingSystem.IsWindows()) return false;
        if (error is CoreAudioException core) return core.ErrorCode == AudioClientErrorCode.RawModeUnsupported;

        // NAudio 3.4 reports a missing IAudioClient2 without a dedicated HRESULT.
        return error is InvalidOperationException &&
               error.Message.Contains("requires IAudioClient2", StringComparison.Ordinal);
    }

    private (IWavePlayer, DeviceDescription) OpenAndPlay(DeviceDescription? description, WaveFormat waveFormat)
    {
        (IWavePlayer, DeviceDescription) Start()
        {
            try
            {
                return InitializeOutput(description, waveFormat);
            }
            catch (Exception ex) when (description is { WavePlayerType: WavePlayerType.WASAPI, WasapiRawMode: true } &&
                                       IsRawModeRejection(ex))
            {
                // SetClientProperties rejected RAW. Retry on a fresh client, keeping the requested settings.
                _logger.LogWarning("The WASAPI endpoint rejected raw mode. Retrying with system processing.");
                var (player, actual) = InitializeOutput(description with { WasapiRawMode = false }, waveFormat);
                return (player, actual with { WasapiRawMode = true, WasapiRawModeUnavailable = true });
            }
        }

        if (SynchronizationContext.Current != null) return Start();

        _ownedContext ??= new SingleSynchronizationContext("AudioPlaybackEngine_STA",
            staThread: true, threadPriority: ThreadPriority.AboveNormal);
        // The pinned SingleSynchronizationContext pools Send items without resetting their
        // completion or exception. Use a fresh completion for each start, including retries.
        var pending = new TaskCompletionSource<(IWavePlayer, DeviceDescription)>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        _ownedContext.Post(_ =>
        {
            try { pending.SetResult(Start()); }
            catch (Exception ex) { pending.SetException(ex); }
        }, null);
        return pending.Task.GetAwaiter().GetResult();
    }

    /// <summary>
    /// Hook for subclasses to rewrite the device description before it is handed to
    /// the <see cref="IAudioDeviceManager"/>. The default implementation is a no-op;
    /// a subclass can, for example, convert latency from milliseconds to buffer
    /// frames for a backend that requires the latter.
    /// </summary>
    protected virtual DeviceDescription? PrepareDeviceDescriptionForCreation(
        DeviceDescription? description,
        WaveFormat waveFormat)
    {
        return description;
    }

    /// <summary>
    /// Hook for subclasses to adjust the post-creation description that becomes the
    /// engine's <see cref="CurrentDeviceDescription"/>. The default implementation
    /// returns <paramref name="actualDescription"/> as-is; a subclass can, for
    /// example, restore the user-facing latency in milliseconds after the backend
    /// has reported a buffer-frame value.
    /// </summary>
    protected virtual DeviceDescription RestoreDeviceDescriptionForState(
        DeviceDescription? configuredDescription,
        DeviceDescription actualDescription)
    {
        return actualDescription;
    }

    public void StopDevice()
    {
        lock (_deviceLock)
        {
            StopDeviceCore();
        }
    }

    private void StopDeviceCore()
    {
        if (CurrentDevice == null) return;
        var currentDevice = CurrentDevice;

        CurrentDevice = null;
        CurrentDeviceDescription = null;

        _obsAudioTapSink.SetDeviceActive(false);
        DisposeDevice(currentDevice);

        _limiterProvider = null;
        _effectVolumeSampleProvider.Source = null;
        _musicVolumeSampleProvider.Source = null;
        _mainVolumeSampleProvider.Source = null;

        DeviceStopped?.Invoke();
    }

    private void DisposeDevice(IWavePlayer device)
    {
        if (OperatingSystem.IsWindows() && device is AsioWavePlayer asio)
        {
            asio.Device.DriverResetRequest -= OnAsioDriverResetRequest;
            asio.Device.LatenciesChanged -= OnAsioLatenciesChanged;
        }

        device.Dispose();
    }

    private void OnAsioDriverResetRequest(object? sender, EventArgs e) => UpdateAsioDevice(sender, reset: true);

    private void OnAsioLatenciesChanged(object? sender, EventArgs e) => UpdateAsioDevice(sender, reset: false);

    private void UpdateAsioDevice(object? sender, bool reset)
    {
        if (!OperatingSystem.IsWindows() || CurrentDevice is not AsioWavePlayer current ||
            !ReferenceEquals(current.Device, sender)) return;

        // A device switch may hold the lock while sending work to this same STA.
        // Let that work run first and discard requests from devices that have since closed.
        if (!_deviceLock.TryEnter())
        {
            if (SynchronizationContext.Current is { } context)
            {
                context.Post(_ => UpdateAsioDevice(sender, reset), null);
                return;
            }

            // Without a captured context NAudio dispatches on the thread pool, which can wait.
            _deviceLock.Enter();
        }

        try
        {
            if (CurrentDevice is not AsioWavePlayer asio || !ReferenceEquals(asio.Device, sender) ||
                CurrentDeviceDescription is not { } description) return;

            try
            {
                if (reset)
                {
                    bool restart = asio.PlaybackState == PlaybackState.Playing;
                    asio.Reinitialize();
                    PrepareRealtimeBuffers(asio);
                    if (restart) asio.Play();
                    _obsAudioTapSink.ConfigureFormat(EngineWaveFormat.SampleRate, EngineWaveFormat.Channels);
                    _obsAudioTapSink.SetDeviceActive(true);
                    _logger.LogInformation("ASIO driver reset completed successfully.");
                }

                CurrentDeviceDescription = asio.GetDescription(description);
            }
            catch (Exception ex) when (!reset)
            {
                _logger.LogWarning(ex, "Could not refresh ASIO output latency.");
            }
            catch (Exception ex)
            {
                StopDeviceCore();
                _logger.LogError(ex, "Failed to re-initialize ASIO device after driver reset request.");
                DeviceError?.Invoke(ex);
            }
        }
        finally
        {
            _deviceLock.Exit();
        }
    }

    WaveFormat? IMusicPlaybackSink.WaveFormat => MusicMixer?.WaveFormat;

    public void AddInput(ISampleProvider input)
    {
        MusicMixer.AddMixerInput(input);
    }

    public void RemoveInput(ISampleProvider input)
    {
        MusicMixer.RemoveMixerInput(input);
    }

    public void Dispose()
    {
        SingleSynchronizationContext? context = null;
        try
        {
            lock (_deviceLock)
            {
                if (_disposed) return;
                _disposed = true;
                context = _ownedContext;
                _ownedContext = null;
                StopDeviceCore();
                _obsAudioTapSink.Dispose();
            }
        }
        finally
        {
            // Joining the STA must happen outside the device lock and off the STA itself.
            if (context != null)
            {
                if (SynchronizationContext.Current == context)
                    ThreadPool.QueueUserWorkItem(static owner => owner.Dispose(), context, preferLocal: false);
                else
                    context.Dispose();
            }
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    protected virtual void OnPropertyChanged([CallerMemberName] string? propertyName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }

    protected bool SetField<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        OnPropertyChanged(propertyName);
        return true;
    }
}

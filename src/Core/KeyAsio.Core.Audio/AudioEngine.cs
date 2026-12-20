using System.ComponentModel;
using System.Runtime.CompilerServices;
using KeyAsio.Core.Audio.SampleProviders;
using KeyAsio.Core.Audio.SampleProviders.Limiters;
using Microsoft.Extensions.Logging;
using Milki.Extensions.Threading;
using NAudio.Wave;

namespace KeyAsio.Core.Audio;

public class AudioEngine : IPlaybackEngine, INotifyPropertyChanged
{
    private readonly IAudioDeviceManager _audioDeviceManager;
    private readonly ILogger<AudioEngine> _logger;
    private readonly Lock _deviceLock = new();
    private SingleSynchronizationContext? _ownedContext;

    private readonly EnhancedVolumeSampleProvider _effectVolumeSampleProvider = new(null) { ExcludeFromPool = true };
    private readonly EnhancedVolumeSampleProvider _musicVolumeSampleProvider = new(null) { ExcludeFromPool = true };
    private readonly EnhancedVolumeSampleProvider _mainVolumeSampleProvider = new(null) { ExcludeFromPool = true };
    private DynamicLimiterProvider? _limiterProvider;
    private LimiterType _limiterType = LimiterType.Peak;

    public event Action<DeviceDescription>? DeviceStarted;
    public event Action? DeviceStopped;
    public event Action<Exception>? DeviceError;

    public AudioEngine(IAudioDeviceManager audioDeviceManager, ILogger<AudioEngine>? logger = null)
    {
        _audioDeviceManager = audioDeviceManager;
        _logger = logger ?? Microsoft.Extensions.Logging.Abstractions.NullLogger<AudioEngine>.Instance;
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

        var creationDeviceDescription = PrepareDeviceDescriptionForCreation(deviceDescription, waveFormat);
        var newWaveFormat = WaveFormat.CreateIeeeFloatWaveFormat(waveFormat.SampleRate, waveFormat.Channels);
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
            RootMixer.AddMixerInput(_effectVolumeSampleProvider);
            RootMixer.AddMixerInput(_musicVolumeSampleProvider);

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

        RootSampleProvider = _limiterProvider;

        var (outputDevice, actualDescription) = OpenAndPlay(creationDeviceDescription);
        CurrentDevice = outputDevice;
        CurrentDeviceDescription = RestoreDeviceDescriptionForState(deviceDescription, actualDescription);

        if (OperatingSystem.IsWindows() && outputDevice is AsioWavePlayer asio)
        {
            asio.Device.DriverResetRequest += OnAsioDriverResetRequest;
        }

        DeviceStarted?.Invoke(CurrentDeviceDescription);
    }

    private (IWavePlayer, DeviceDescription) OpenAndPlay(DeviceDescription? description)
    {
        (IWavePlayer, DeviceDescription) Start()
        {
            var (player, actual) = _audioDeviceManager.CreateDevice(description);
            try
            {
                player.Init(RootSampleProvider);
                player.Play();
                if (OperatingSystem.IsWindows() && player is AsioWavePlayer asio)
                    actual = asio.GetDescription(actual);
                return (player, actual);
            }
            catch
            {
                player.Dispose();
                throw;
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
        }

        device.Dispose();
    }

    private void OnAsioDriverResetRequest(object? sender, EventArgs e)
    {
        if (!OperatingSystem.IsWindows() || CurrentDevice is not AsioWavePlayer current ||
            !ReferenceEquals(current.Device, sender)) return;

        // A device switch may hold the lock while sending work to this same STA.
        // Let that work run first and discard requests from devices that have since closed.
        if (!_deviceLock.TryEnter())
        {
            SynchronizationContext.Current?.Post(_ => OnAsioDriverResetRequest(sender, e), null);
            return;
        }

        try
        {
            if (CurrentDevice is not AsioWavePlayer asio || !ReferenceEquals(asio.Device, sender) ||
                CurrentDeviceDescription is not { } description) return;

            try
            {
                asio.Device.Stop();
                asio.Device.Reinitialize();
                asio.Device.Start();
                CurrentDeviceDescription = asio.GetDescription(description);
                _logger.LogInformation("ASIO driver reset completed successfully.");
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
        StopDevice();
        var context = Interlocked.Exchange(ref _ownedContext, null);
        if (context == null) return;
        // SingleSynchronizationContext.Dispose joins its thread.
        if (SynchronizationContext.Current == context)
            ThreadPool.QueueUserWorkItem(static owner => owner.Dispose(), context, preferLocal: false);
        else
            context.Dispose();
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

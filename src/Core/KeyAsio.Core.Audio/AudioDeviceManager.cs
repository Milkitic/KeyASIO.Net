using System.Runtime.Versioning;
using Microsoft.Extensions.Logging;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace KeyAsio.Core.Audio;

[SupportedOSPlatform("windows")]
public sealed class AudioDeviceManager : IAudioDeviceManager
{
    private readonly ILogger<AudioDeviceManager> _logger;
    private readonly MMDeviceEnumerator _mmDeviceEnumerator;
    private readonly MMDeviceNotificationClient _notifications;

    private bool _disposed;
    private volatile Lazy<Task<IReadOnlyList<DeviceDescription>>> _cachedDevices;

    public AudioDeviceManager(ILogger<AudioDeviceManager> logger)
    {
        _logger = logger;
        if (!OperatingSystem.IsWindowsVersionAtLeast(6))
        {
            throw new NotSupportedException("This functionality is only supported on Windows Vista or newer.");
        }

        _mmDeviceEnumerator = new MMDeviceEnumerator();
        _cachedDevices = CreateLazyDeviceListAsync();

        _notifications = _mmDeviceEnumerator.CreateNotificationClient(useSynchronizationContext: false);
        _notifications.DeviceStateChanged += OnDevicesChanged;
        _notifications.DeviceAdded += OnDevicesChanged;
        _notifications.DeviceRemoved += OnDevicesChanged;
        _notifications.DefaultDeviceChanged += OnDevicesChanged;
    }

    public (IWavePlayer Player, DeviceDescription ActualDescription) CreateDevice(
        DeviceDescription? description = null,
        SynchronizationContext? context = null)
    {
        (IWavePlayer Player, DeviceDescription ActualDescription) result = default;

        if (context != null)
        {
            context.Send(_ => result = CreationCore(description), null);
        }
        else
        {
            result = CreationCore(description);
        }

        return result;
    }

    public Task<IReadOnlyList<DeviceDescription>> GetCachedAvailableDevicesAsync()
    {
        return _cachedDevices.Value;
    }

    public void ClearCache()
    {
        _cachedDevices = CreateLazyDeviceListAsync();
    }

    private Lazy<Task<IReadOnlyList<DeviceDescription>>> CreateLazyDeviceListAsync()
    {
        return new Lazy<Task<IReadOnlyList<DeviceDescription>>>(
            () => Task.Run(IReadOnlyList<DeviceDescription> () => EnumerateAllDevices().ToArray()),
            LazyThreadSafetyMode.ExecutionAndPublication
        );
    }

    private (IWavePlayer Player, DeviceDescription ActualDescription) CreationCore(DeviceDescription? description)
    {
        description ??= _mmDeviceEnumerator.HasDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia)
            ? DeviceDescription.WasapiDefault
            : DeviceDescription.DirectSoundDefault;

        return description.WavePlayerType switch
        {
            WavePlayerType.ASIO => CreateAsio(description),
            WavePlayerType.DirectSound => CreateDirectSoundDevice(description),
            WavePlayerType.WASAPI => CreateWasapiDevice(description),
            _ => throw new ArgumentOutOfRangeException()
        };
    }

    private (IWavePlayer Player, DeviceDescription ActualDescription) CreateAsio(DeviceDescription description)
    {
        var actual = description with
        {
            FriendlyName = string.IsNullOrEmpty(description.FriendlyName) ? description.DeviceId : description.FriendlyName
        };
        return (new AsioWavePlayer(description), actual);
    }

    private (IWavePlayer Player, DeviceDescription ActualDescription) CreateDirectSoundDevice(DeviceDescription description)
    {
        var device = DeviceComparer.Instance.Equals(description, DeviceDescription.DirectSoundDefault)
            ? new DirectSoundOut(description.Latency)
            : new DirectSoundOut(Guid.Parse(description.DeviceId!), description.Latency);

        var friendlyName = description.FriendlyName;
        if (string.IsNullOrEmpty(friendlyName))
        {
            if (DeviceComparer.Instance.Equals(description, DeviceDescription.DirectSoundDefault))
            {
                friendlyName = DeviceDescription.DirectSoundDefault.FriendlyName;
            }
            else
            {
                try
                {
                    var deviceId = Guid.Parse(description.DeviceId!);
                    friendlyName = DirectSoundOut.Devices.FirstOrDefault(d => d.Guid == deviceId)?.Description;
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Could not query the friendly name of DirectSound device {DeviceId}.",
                        description.DeviceId);
                }
            }
        }

        return (device, description with { FriendlyName = friendlyName });
    }

    private (IWavePlayer Player, DeviceDescription ActualDescription) CreateWasapiDevice(DeviceDescription description)
    {
        var (player, friendlyName) = CreateWasapi(description);
        return (player, description with { FriendlyName = friendlyName });
    }

    private (WasapiPlayer Player, string? FriendlyName) CreateWasapi(DeviceDescription description)
    {
        MMDevice? endpoint = null;
        try
        {
            endpoint = description.DeviceId is null
                ? _mmDeviceEnumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Console)
                : _mmDeviceEnumerator.GetDevice(description.DeviceId);
            var friendlyName = !string.IsNullOrEmpty(description.FriendlyName)
                ? description.FriendlyName
                : description.DeviceId is null
                    ? DeviceDescription.WasapiDefault.FriendlyName
                    : endpoint.FriendlyName;
            var builder = new WasapiPlayerBuilder().WithDevice(endpoint).WithEventSync().WithMmcssThreadPriority()
                .WithCategory(AudioStreamCategory.GameMedia);
            if (description.WasapiRawMode) builder.WithRawMode();

            long minimumPeriod = 0;
            if (description.IsExclusive)
            {
                builder.WithExclusiveMode();
                if (AudioBufferPolicy.RequestMinimumPeriod(description))
                    minimumPeriod = GetMinimumDevicePeriod(endpoint);
            }
            else if (AudioBufferPolicy.RequestMinimumPeriod(description))
            {
                builder.WithLowLatency();
            }

            return (builder.WithLatency(AudioBufferPolicy.WasapiMilliseconds(description, minimumPeriod)).Build(),
                friendlyName);
        }
        catch (Exception ex)
        {
            endpoint?.Dispose();
            if (description.DeviceId == null) throw;
            _logger.LogError(ex, "Error opening WASAPI device {DeviceId}. Falling back to default.",
                description.DeviceId);
            return CreateWasapi(description with { DeviceId = null, FriendlyName = null });
        }
    }

    private long GetMinimumDevicePeriod(MMDevice endpoint)
    {
        try
        {
            using var client = endpoint.CreateAudioClient();
            return client.MinimumDevicePeriod;
        }
        catch (System.Runtime.InteropServices.COMException ex)
        {
            _logger.LogWarning(ex, "Could not query the exclusive WASAPI period. Trying 3 ms.");
            return 0;
        }
    }

    private IEnumerable<DeviceDescription> EnumerateAllDevices()
    {
        foreach (var deviceDescription in EnumerateFromDirectSound()) yield return deviceDescription;
        foreach (var deviceDescription in EnumerateFromWasapi()) yield return deviceDescription;
        foreach (var deviceDescription in EnumerateFromAsio()) yield return deviceDescription;
    }

    private IEnumerable<DeviceDescription> EnumerateFromDirectSound()
    {
        IEnumerable<DirectSoundDeviceInfo> devices;
        try
        {
            devices = DirectSoundOut.Devices;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error while enumerating DirectSoundOut device");
            devices = [];
        }

        foreach (var dev in devices)
        {
            DeviceDescription? info = null;
            try
            {
                info = new DeviceDescription
                {
                    DeviceId = dev.Guid.ToString(),
                    FriendlyName = dev.Description,
                    WavePlayerType = WavePlayerType.DirectSound
                };
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error while enumerating DirectSoundOut device");
            }

            if (info != null)
            {
                yield return info;
            }
        }
    }

    private IEnumerable<DeviceDescription> EnumerateFromWasapi()
    {
        yield return DeviceDescription.WasapiDefault;

        MMDeviceCollection mmDeviceCollection;
        try
        {
            mmDeviceCollection = _mmDeviceEnumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error while enumerating WASAPI device");
            yield break;
        }

        using var endpoints = mmDeviceCollection;
        foreach (var wasapi in endpoints)
        {
            DeviceDescription? info = null;
            try
            {
                using var device = wasapi;
                info = new DeviceDescription
                {
                    DeviceId = device.ID,
                    FriendlyName = device.FriendlyName,
                    WavePlayerType = WavePlayerType.WASAPI
                };
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error while enumerating WASAPI device");
            }

            if (info != null)
            {
                yield return info;
            }
        }
    }

    private IEnumerable<DeviceDescription> EnumerateFromAsio()
    {
        string[] asioDriverNames;
        try
        {
            asioDriverNames = AsioDevice.GetDriverNames();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error while enumerating ASIO device");
            asioDriverNames = [];
        }

        foreach (var name in asioDriverNames)
        {
            yield return new DeviceDescription
            {
                DeviceId = name,
                FriendlyName = name,
                WavePlayerType = WavePlayerType.ASIO
            };
        }
    }

    private void OnDevicesChanged(object? sender, EventArgs e) => ClearCache();

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _notifications.Dispose();
        _mmDeviceEnumerator.Dispose();
    }
}

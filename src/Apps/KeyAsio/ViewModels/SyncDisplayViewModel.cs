using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using KeyAsio.Sync.Sources;
using KeyAsio.Sync;
using KeyAsio.Sync.Models;

namespace KeyAsio.ViewModels;

public partial class SyncDisplayViewModel : ObservableObject, IDisposable
{
    private readonly SyncSessionContext _session;
    private readonly DispatcherTimer _timer;

    public SyncDisplayViewModel(SyncSessionContext session)
    {
        _session = session;
        _timer = new DispatcherTimer(TimeSpan.FromMilliseconds(1000 / 30), DispatcherPriority.Background, Tick);
        _timer.Start();
    }

    [ObservableProperty]
    public partial int PlayTime { get; set; }

    [ObservableProperty]
    public partial string SyncedStatusText { get; set; } = "OFFLINE";

    [ObservableProperty]
    public partial int ProcessId { get; set; } = -1;

    [ObservableProperty]
    public partial OsuMemoryStatus OsuStatus { get; set; } = OsuMemoryStatus.Unknown;

    [ObservableProperty]
    public partial BeatmapIdentifier Beatmap { get; set; }

    private void Tick(object? sender, EventArgs e)
    {
        // Poll values from the high-frequency session context
        if (PlayTime != _session.PlayTime)
            PlayTime = _session.PlayTime;

        if (SyncedStatusText != _session.SyncedStatusText)
            SyncedStatusText = _session.SyncedStatusText;

        if (ProcessId != _session.ProcessId)
            ProcessId = _session.ProcessId;

        if (OsuStatus != _session.OsuStatus)
            OsuStatus = _session.OsuStatus;

        if (Beatmap != _session.Beatmap)
            Beatmap = _session.Beatmap;
    }

    public void SetPollingActive(bool isActive)
    {
        if (isActive)
        {
            Tick(this, EventArgs.Empty);
            if (!_timer.IsEnabled)
            {
                _timer.Start();
            }
        }
        else if (_timer.IsEnabled)
        {
            _timer.Stop();
        }
    }

    public void Dispose()
    {
        _timer.Stop();
    }
}

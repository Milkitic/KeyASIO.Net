using System.Diagnostics;
using System.Runtime.CompilerServices;
using Coosu.Shared.IO;
using KeyAsio.Core.Memory;
using KeyAsio.Core.Memory.Configuration;
using KeyAsio.Core.Memory.Utils;
using Microsoft.Extensions.Logging;

namespace KeyAsio.Sync.Sources;

public class MemoryScan
{
    private readonly ILogger<MemoryScan> _logger;

    private int _generalInterval;
    private int _timingInterval;

    private Process? _process;
    private volatile bool _processExited;
    private SigScan? _sigScan;
    private MemoryProfile? _memoryProfile;
    private StableMemoryReader? _reader;
    private MemoryProfile? _pendingProfile;
    private readonly Stopwatch _clock = new();

    private string? _songsDirectory;
    private bool _scanSuccessful;

    private Task? _readTask;
    private CancellationTokenSource? _cts;
    private bool _isStarted;
    private readonly ManualResetEventSlim _intervalUpdatedEvent = new(false);
    private readonly ManualResetEventSlim _scanResumeEvent = new(true);
    private volatile bool _scanSuppressed;
    internal bool CaptureDiagnostics { get; init; }

    public MemoryScan(ILogger<MemoryScan> logger)
    {
        _logger = logger;
    }

    public MemoryReadObject MemoryReadObject
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get;
    } = new();

    public void Start(int generalInterval, int timingInterval)
    {
        if (_isStarted) return;
        _generalInterval = generalInterval;
        _timingInterval = timingInterval;
        if (_scanSuppressed)
            _scanResumeEvent.Reset();
        else
            _scanResumeEvent.Set();

        try
        {
            _memoryProfile = MemoryProfile.Parse(MemoryRules.Read());
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to load memory rules");
            throw;
        }

        _isStarted = true;
        _clock.Restart();
        _cts = new CancellationTokenSource();
        // WARN: Single threaded reading to avoid thread pool switching
        _readTask = Task.Factory.StartNew(ReadImpl,
            TaskCreationOptions.LongRunning | TaskCreationOptions.DenyChildAttach);
    }

    public async Task StopAsync()
    {
        if (!_isStarted) return;
        await _cts!.CancelAsync();
        _scanResumeEvent.Set();

        if (_readTask != null)
            await _readTask;

        CleanupProcess(MemoryReadObject, delayOnDisconnect: false);
        _cts.Dispose();
        _intervalUpdatedEvent.Reset();

        _isStarted = false;
    }

    public void UpdateIntervals(int generalInterval, int timingInterval)
    {
        _generalInterval = generalInterval;
        _timingInterval = timingInterval;
        _intervalUpdatedEvent.Set();
    }

    public void SetScanSuppressed(bool suppressed)
    {
        if (_scanSuppressed == suppressed) return;

        _scanSuppressed = suppressed;
        if (suppressed)
        {
            _scanResumeEvent.Reset();
            _logger.LogInformation("osu!stable memory scan suppressed.");
        }
        else
        {
            _scanResumeEvent.Set();
            _logger.LogInformation("osu!stable memory scan resumed.");
        }
    }

    public void ReloadRules()
    {
        try
        {
            // Only the scan thread may dispose the reader and publish a disconnect.
            Interlocked.Exchange(ref _pendingProfile, MemoryProfile.Parse(MemoryRules.Read()));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to reload memory rules");
        }
    }

    private void ReadImpl()
    {
        var memoryReadObject = MemoryReadObject;
        using var timerScope = new HighPrecisionTimerScope();
        var nextGeneralScan = 0L;
        var nextTimingScan = 0L;
        var stopwatch = _clock;

        while (!_cts!.IsCancellationRequested)
        {
            if (Interlocked.Exchange(ref _pendingProfile, null) is { } profile)
            {
                CleanupProcess(memoryReadObject, delayOnDisconnect: false);
                _memoryProfile = profile;
                _logger.LogInformation("Memory rules reloaded.");
            }

            if (_scanSuppressed)
            {
                WaitWhileScanSuppressed(memoryReadObject);
                nextGeneralScan = stopwatch.ElapsedMilliseconds;
                nextTimingScan = nextGeneralScan;
                continue;
            }

            if (!EnsureConnected(memoryReadObject))
            {
                Thread.Sleep(500);
                continue;
            }

            if (_scanSuppressed)
            {
                WaitWhileScanSuppressed(memoryReadObject);
                nextGeneralScan = stopwatch.ElapsedMilliseconds;
                nextTimingScan = nextGeneralScan;
                continue;
            }

            if (!EnsureScanned())
            {
                Thread.Sleep(100);
                continue;
            }

            EnsureSongsDirectory();

            long now = stopwatch.ElapsedMilliseconds;
            bool generalDue = now >= nextGeneralScan;
            if (now < nextTimingScan && !generalDue)
            {
                Thread.Sleep(1);
                continue;
            }

            try
            {
                var sample = _reader!.Read(now, _process!.Id, _songsDirectory, generalDue, memoryReadObject);
                memoryReadObject.Apply(sample);
                if (now >= nextTimingScan) nextTimingScan = now + _timingInterval;
                if (sample.General != null && sample.IsConsistent) nextGeneralScan = now + _generalInterval;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error reading memory");
                CleanupProcess(memoryReadObject);
            }
        }
    }

    private void WaitWhileScanSuppressed(MemoryReadObject memoryReadObject)
    {
        CleanupProcess(memoryReadObject, delayOnDisconnect: false);

        while (_scanSuppressed && _cts?.IsCancellationRequested == false)
        {
            try
            {
                _scanResumeEvent.Wait(_cts.Token);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    private bool EnsureConnected(MemoryReadObject memoryReadObject)
    {
        if (_scanSuppressed) return false;

        if (_reader != null && !_processExited)
            return true;

        CleanupProcess(memoryReadObject);

        try
        {
            var processes = Process.GetProcessesByName("osu!");
            if (processes.Length > 0)
            {
                _process = processes[0];

                try
                {
                    var uptime = DateTime.Now - _process.StartTime;
                    if (uptime.TotalSeconds < 6)
                    {
                        _logger.LogInformation(
                            "osu! process detected early (uptime {Uptime:F1}s). Delaying connection for 10s...",
                            uptime.TotalSeconds);
                        for (var i = 0; i < 60; i++)
                        {
                            if (_cts?.IsCancellationRequested == true) return false;
                            if (_scanSuppressed) return false;
                            Thread.Sleep(100);
                        }
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Failed to check process uptime");
                }

                _process.EnableRaisingEvents = true;
                _process.Exited += OnProcessExited;
                _processExited = false;

                if (_process.HasExited)
                {
                    CleanupProcess(memoryReadObject);
                    return false;
                }

                _sigScan = new SigScan(_process);
                _reader = new StableMemoryReader(_sigScan, _memoryProfile!, _logger, CaptureDiagnostics);
                _logger.LogInformation("Connected to osu! process");
                return true;
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error finding osu! process");
            CleanupProcess(memoryReadObject, delayOnDisconnect: false);
        }

        return false;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void OnProcessExited(object? sender, EventArgs e)
    {
        _processExited = true;
    }

    private void CleanupProcess(MemoryReadObject memoryReadObject, bool delayOnDisconnect = true)
    {
        var exiting = _process != null;
        if (_process != null)
        {
            _process.Exited -= OnProcessExited;
        }

        _process?.Dispose();
        _sigScan?.Dispose();

        _process = null;
        _sigScan = null;
        _reader = null;
        _songsDirectory = null;
        _scanSuccessful = false;
        if (memoryReadObject.ProcessId != 0)
            memoryReadObject.Apply(new StableMemorySample(_clock.ElapsedMilliseconds, 0));

        if (exiting)
        {
            _logger.LogInformation("Disconnected from osu! process");
            if (delayOnDisconnect)
            {
                Thread.Sleep(2000);
            }
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private bool EnsureScanned()
    {
        if (_scanSuccessful) return true;
        if (_scanSuppressed) return false;
        if (_reader == null) return false;

        if (_reader.TryScan())
        {
            _scanSuccessful = true;
            EnsureSongsDirectory();
            return true;
        }

        _sigScan?.Reload();
        return false;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void EnsureSongsDirectory()
    {
        if (_songsDirectory != null) return;

        try
        {
            var mainModuleFileName = _process?.MainModule?.FileName;
            if (string.IsNullOrEmpty(mainModuleFileName)) return;

            var baseDirectory = Path.GetDirectoryName(mainModuleFileName);
            if (baseDirectory == null) return;

            var beatmapDirectory = "Songs";
            var configPath = Path.Combine(baseDirectory, $"osu!.{Environment.UserName}.cfg");

            if (File.Exists(configPath))
            {
                try
                {
                    using var sr = new StreamReader(configPath);
                    using var lineReader = new EphemeralLineReader(sr);
                    while (lineReader.ReadLine() is { } memory)
                    {
                        var span = memory.Span.Trim();
                        if (span.StartsWith('#')) continue;
                        if (span.IsEmpty) continue;

                        var commentIndex = span.IndexOf('#');
                        var validSpan = commentIndex == -1 ? span : span.Slice(0, commentIndex).TrimEnd();

                        var splitterIndex = span.IndexOf('=');
                        if (splitterIndex == -1) continue;

                        var key = validSpan.Slice(0, splitterIndex).TrimEnd();
                        var value = validSpan.Slice(splitterIndex + 1).TrimStart();

                        if (key.Equals("BeatmapDirectory", StringComparison.OrdinalIgnoreCase))
                        {
                            beatmapDirectory = value.ToString();
                            break;
                        }
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Failed to read osu! configuration file");
                }
            }
            else
            {
                _logger.LogWarning("osu! configuration file not found at {ConfigPath}", configPath);
            }

            _songsDirectory = Path.IsPathRooted(beatmapDirectory)
                ? beatmapDirectory
                : Path.Combine(baseDirectory, beatmapDirectory);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error getting osu! main module path");
            // Ignore exceptions when accessing MainModule
        }
    }
}

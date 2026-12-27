using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using KeyAsio.Configuration;
using KeyAsio.Sync;
using KeyAsio.Sync.Sources;
using Microsoft.Extensions.Logging.Abstractions;

namespace MemoryReadingTest;

// Shared by the diagnostic CLI and xUnit. Time is elapsed scan time, not the song clock.
internal sealed class StableReplay
{
    private sealed class ReplayClock : TimeProvider
    {
        public long AtMs { get; set; }
        public override long TimestampFrequency => Stopwatch.Frequency;
        public override long GetTimestamp() => checked(AtMs * TimestampFrequency) / 1000;
    }

    private readonly ReplayClock _clock = new();
    public MemoryReadObject Memory { get; } = new();
    public StableMemoryGameSyncSource Source { get; }
    public SyncSessionContext Context { get; }
    public StableReadDecision Decision { get; private set; }

    public StableReplay()
    {
        Context = new SyncSessionContext(new AppSettings(), _clock);
        Source = new StableMemoryGameSyncSource(Memory);
        new GameSyncSourceCoordinator(Context, [Source], NullLogger<GameSyncSourceCoordinator>.Instance).Start();
    }

    public int Step(StableMemorySample sample)
    {
        if (sample.AtMs < _clock.AtMs) throw new InvalidDataException("Trace time went backwards.");
        _clock.AtMs = sample.AtMs;
        Decision = Memory.Apply(sample);
        return Context.PlayTime;
    }
}

internal static class StableTrace
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        IgnoreReadOnlyProperties = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    public static IEnumerable<StableMemorySample> Read(TextReader input)
    {
        long previous = 0;
        int number = 0;
        while (input.ReadLine() is { } line)
        {
            number++;
            if (string.IsNullOrWhiteSpace(line)) continue;
            StableMemorySample sample;
            try
            {
                using var document = JsonDocument.Parse(line);
                if (document.RootElement.ValueKind != JsonValueKind.Object ||
                    !document.RootElement.TryGetProperty("atMs", out _) ||
                    !document.RootElement.TryGetProperty("processId", out _))
                    throw new JsonException("Expected atMs and processId.");
                sample = document.RootElement.Deserialize<StableMemorySample>(Options);
                if (sample.AtMs < previous || sample.ProcessId < 0 ||
                    sample.Input is { FirstIndex: < 0 } or { Frames: null } ||
                    sample.HitErrors is { Index: < 0 } or { Values: null })
                    throw new JsonException("Invalid timestamp, process ID or hit errors.");
            }
            catch (JsonException ex)
            {
                throw new InvalidDataException($"Invalid stable trace at line {number}: {ex.Message}", ex);
            }
            previous = sample.AtMs;
            yield return sample;
        }
    }

    // Local recordings retain beatmap identity. Player names are always aliased.
    internal sealed class Writer(TextWriter output, bool redactBeatmap = false)
    {
        private readonly Dictionary<(string Prefix, string Value), string> _aliases = new();

        private string? Alias(string? value, string prefix, string suffix = "")
        {
            if (string.IsNullOrWhiteSpace(value)) return value;
            if (!_aliases.TryGetValue((prefix, value), out var alias))
                _aliases[(prefix, value)] = alias = prefix + _aliases.Count + suffix;
            return alias;
        }

        public void Write(StableMemorySample sample)
        {
            if (sample.General is { } data)
            {
                sample = sample with
                {
                    General = data with
                    {
                        SongsDirectory = redactBeatmap ? Alias(data.SongsDirectory, "Songs") : data.SongsDirectory,
                        FolderName = redactBeatmap ? Alias(data.FolderName, "Set") : data.FolderName,
                        OsuFileName = redactBeatmap ? Alias(data.OsuFileName, "Map", ".osu") : data.OsuFileName,
                        BeatmapMd5 = redactBeatmap ? null : data.BeatmapMd5,
                        Username = Alias(data.Username, "Player")
                    }
                };
            }
            output.WriteLine(JsonSerializer.Serialize(sample, Options));
        }
    }
}

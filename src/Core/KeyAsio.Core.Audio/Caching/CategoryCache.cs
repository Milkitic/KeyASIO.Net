using System.Collections.Concurrent;

namespace KeyAsio.Core.Audio.Caching;

// The same file can produce different stereo PCM when the output device changes.
internal readonly record struct PcmCacheKey(string SourceHash, int SampleRate);

internal sealed class CategoryCache
{
    public ConcurrentDictionary<string, PcmCacheKey> KeysByPath { get; } = new();

    public ConcurrentDictionary<PcmCacheKey, Lazy<Task<CachedAudio>>> AudioByKey { get; } = new();

    public Lazy<Task<CachedAudio>>? Find(string path, int? sampleRate)
    {
        if (!KeysByPath.TryGetValue(path, out var key)) return null;
        if (sampleRate is { } rate && rate != key.SampleRate)
        {
            var requested = key with { SampleRate = rate };
            if (!AudioByKey.TryGetValue(requested, out var match)) return null;
            KeysByPath.TryUpdate(path, requested, key);
            return match;
        }

        return AudioByKey.GetValueOrDefault(key);
    }
}

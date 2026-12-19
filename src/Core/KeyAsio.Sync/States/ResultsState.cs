using KeyAsio.Configuration;
using KeyAsio.Plugins.Contracts.Sync;
using KeyAsio.Sync.Music;

namespace KeyAsio.Sync.States;

public sealed class ResultsState(SynchronizedMusicPlayer music, AppSettings settings) : IGameState
{
    public Task EnterAsync(SyncSessionContext ctx, OsuMemoryStatus from)
    {
        music.ResetPlaybackRate();
        return Task.CompletedTask;
    }

    public void OnTick(SyncSessionContext ctx, int prevMs, int currMs, bool isAudioPaused)
    {
        if (!settings.Sync.EnableMixSync || !settings.Sync.EnableSync) music.ClearAudio();
    }

    public void Exit(SyncSessionContext ctx, OsuMemoryStatus to) => music.ClearAudio();
}

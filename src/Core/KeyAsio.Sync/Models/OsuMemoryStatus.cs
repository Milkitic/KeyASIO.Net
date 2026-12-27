namespace KeyAsio.Sync.Models;

public enum OsuMemoryStatus
{
    Unknown = -0xff,
    NotRunning = -0x0f,

    MainView = 0,
    Editing = 1,
    Playing = 2,
    GameShutdown = 3,
    EditSongSelection = 4,
    SongSelection = 5,
    SelectDrawings = 6,
    ResultsScreen = 7,
    Update = 8,
    Busy = 9,
    // osu.OsuModes.Unknown at startup, distinct from our invalid-read sentinel.
    GameStartup = 10,
    MultiLobby = 11,
    MultiRoom = 12,
    MultiSongSelection = 13,
    MultiResultsScreen = 14,
    OsuDirect = 15,
    OptionsOffsetWizard = 16,
    TagCoopRanking = 17,
    TeamRanking = 18,
    BeatmapProcessing = 19, // stable: BeatmapImport, lazer: PlayerLoader
    PackageUpdater = 20,
    Benchmark = 21,
    Tourney = 22,
    Charts = 23,
}

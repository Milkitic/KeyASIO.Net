namespace KeyAsio.Sync.Sources;

public static class MemoryRules
{
    private const string FileName = "osu_memory_rules.json";
    public static string FilePath => Path.Combine(AppContext.BaseDirectory, FileName);

    // A downloaded update takes precedence over the defaults bundled in the executable.
    public static string Read()
    {
        if (File.Exists(FilePath)) return File.ReadAllText(FilePath);

        using var stream = typeof(MemoryRules).Assembly.GetManifestResourceStream(FileName)
            ?? throw new FileNotFoundException("Missing embedded memory rules.", FileName);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}

namespace Alachemin.Core.Health;

/// <summary>Açılış denetimlerinin saf kısmı (spec §15, R1).</summary>
public static class StartupProbe
{
    /// <summary>Klasöre yazılabiliyor mu? Küçük bir dosya yazıp silerek dener.</summary>
    public static bool IsWritable(string folder, out string? error)
    {
        error = null;
        try
        {
            Directory.CreateDirectory(folder);
            var probe = Path.Combine(folder, $".yazma-{Guid.NewGuid():N}.tmp");
            File.WriteAllText(probe, "x");
            File.Delete(probe);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            error = e.Message;
            return false;
        }
    }

    /// <summary>Ana klasörde ya da altındaki runtimes klasörlerinde bulunamayan yerel DLL adları.</summary>
    public static IReadOnlyList<string> MissingNative(string baseDir, IEnumerable<string> names)
    {
        var missing = new List<string>();
        foreach (var name in names)
        {
            if (File.Exists(Path.Combine(baseDir, name))) continue;
            var runtimes = Path.Combine(baseDir, "runtimes");
            var found = Directory.Exists(runtimes)
                        && Directory.EnumerateFiles(runtimes, name, SearchOption.AllDirectories).Any();
            if (!found) missing.Add(name);
        }
        return missing;
    }
}

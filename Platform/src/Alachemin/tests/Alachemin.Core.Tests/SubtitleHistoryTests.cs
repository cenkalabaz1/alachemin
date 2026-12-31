using Alachemin.Core.Geometry;
using Alachemin.Core.Pipeline;

namespace Alachemin.Core.Tests;

public class SubtitleHistoryTests
{
    private static HistoryEntry E(int i) => new(new DateTime(2026, 1, 1).AddSeconds(i), i % 2 == 0 ? "Ali" : null, $"src {i}", $"çeviri {i}", "DeepL", 100 + i);

    private static string TempFile() => Path.Combine(Path.GetTempPath(), "alachemin-hist-" + Guid.NewGuid().ToString("N"), "history.json");

    [Fact]
    public void KeepsLast200_NewestFirst()
    {
        using var h = new SubtitleHistory();
        for (var i = 0; i < 250; i++) h.Add(E(i));
        var list = h.Snapshot();
        Assert.Equal(200, list.Count);
        Assert.Equal("src 249", list[0].Source);
        Assert.Equal("src 50", list[^1].Source);
    }

    [Fact]
    public void PersistsAndReloads()
    {
        var path = TempFile();
        try
        {
            using (var h = new SubtitleHistory(path))
            {
                h.Add(E(1)); h.Add(E(2));
                h.Flush();
            }
            using var again = new SubtitleHistory(path);
            var list = again.Snapshot();
            Assert.Equal(2, list.Count);
            Assert.Equal(E(2), list[0]);
            Assert.Equal(E(1), list[1]);
        }
        finally { Directory.Delete(Path.GetDirectoryName(path)!, true); }
    }

    [Fact]
    public void CorruptFile_StartsEmptyAndLogs()
    {
        var path = TempFile();
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "{ bozuk");
        var logs = new List<string>();
        try
        {
            using var h = new SubtitleHistory(path, logs.Add);
            Assert.Empty(h.Snapshot());
            Assert.Single(logs);
        }
        finally { Directory.Delete(Path.GetDirectoryName(path)!, true); }
    }

    [Fact]
    public void Clear_EmptiesAndPersists()
    {
        var path = TempFile();
        try
        {
            using (var h = new SubtitleHistory(path))
            {
                h.Add(E(1));
                h.Flush();
                h.Clear();
            }
            using var again = new SubtitleHistory(path);
            Assert.Empty(again.Snapshot());
        }
        finally { Directory.Delete(Path.GetDirectoryName(path)!, true); }
    }

    [Fact]
    public void AddRaisesEvent()
    {
        using var h = new SubtitleHistory();
        HistoryEntry? got = null;
        h.Added += e => got = e;
        h.Add(E(7));
        Assert.Equal(E(7), got);
    }

    [Fact]
    public void AreaPresets_AreValidAndLargeEnough()
    {
        foreach (var p in new[] { NormRect.BottomPreset, NormRect.TopPreset, NormRect.FullPreset })
        {
            Assert.Equal(p, p.Normalized());
            Assert.True(p.Width >= NormRect.MinSpan && p.Height >= NormRect.MinSpan);
        }
        Assert.True(NormRect.TopPreset.Bottom < NormRect.BottomPreset.Top);
        Assert.Equal(0.02, NormRect.FullPreset.Left, 3);
    }

    [Fact]
    public void TinyCustomArea_GrowsToFivePercent()
    {
        var n = new NormRect(0.5, 0.5, 0.51, 0.52).Normalized();
        Assert.True(n.Width >= 0.05 - 1e-9 && n.Height >= 0.05 - 1e-9);
    }
}

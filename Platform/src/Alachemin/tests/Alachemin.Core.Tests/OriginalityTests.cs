using System.Text.RegularExpressions;
using Xunit;

namespace Alachemin.Core.Tests;

/// <summary>
/// Özgünlük denetimi (02.12.2026): dağıtılan kod ve arayüz başka bir ürünün adını, ayırt edici menü etiketlerini
/// ya da ekran görüntüsünden alınmış renk değerini taşımamalı. Yayın penceresi tanıma listesi (oyun adı sanılmaması
/// gereken pencere adları) işlev gereği bu adları içerir; yalnız orada izin var.
/// </summary>
public class OriginalityTests
{
    private static readonly string Root = FindRoot();

    private static string FindRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Alachemin.slnx"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Depo kökü bulunamadı.");
    }

    /// <summary>İşlev gereği yayın uygulaması adlarını içeren dosyalar (pencere adı oyun sanılmasın diye).</summary>
    private static readonly string[] NameAllowed = ["GameGuess.cs", "GameDetector.cs"];

    private static IEnumerable<string> ShippedFiles() =>
        Directory.EnumerateFiles(Path.Combine(Root, "src"), "*.*", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}") && !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"))
            .Where(f => Path.GetExtension(f) is ".cs" or ".js" or ".html" or ".css" or ".json" or ".xaml");

    [Fact]
    public void No_other_product_names_in_shipped_code()
    {
        var hits = ShippedFiles()
            .Where(f => !NameAllowed.Contains(Path.GetFileName(f)))
            .SelectMany(f => File.ReadLines(f).Select((line, i) => (f, i, line)))
            .Where(x => Regex.IsMatch(x.line, "couch\\s?subs|veyra", RegexOptions.IgnoreCase))
            .Select(x => $"{Path.GetRelativePath(Root, x.f)}:{x.i + 1}")
            .ToList();
        Assert.True(hits.Count == 0, "Başka ürün adı: " + string.Join(", ", hits));
    }

    [Fact]
    public void No_borrowed_menu_labels_or_colors()
    {
        string[] banned = ["Türkçe seslendirme", "Oyun paketleri", "Hazır çeviriler", "Ekran yazıları", "Çıkış ekranları", "Konsol ve kaynak", "#F5B841"];
        var hits = ShippedFiles()
            .SelectMany(f => File.ReadLines(f).Select((line, i) => (f, i, line)))
            .SelectMany(x => banned.Where(b => x.line.Contains(b, StringComparison.OrdinalIgnoreCase)).Select(b => $"{Path.GetRelativePath(Root, x.f)}:{x.i + 1} \"{b}\""))
            .ToList();
        Assert.True(hits.Count == 0, "Ödünç etiket/renk: " + string.Join(", ", hits));
    }
}

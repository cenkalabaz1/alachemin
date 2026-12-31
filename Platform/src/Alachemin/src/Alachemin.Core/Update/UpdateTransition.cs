using System.Text.Json;
using Alachemin.Core.Settings;

namespace Alachemin.Core.Update;

/// <summary>
/// Geçiş notu: "Kur" basılınca <c>updates\gecis.json</c> = {from, to, notes} yazılır. Yeni sürüm açılınca kurulu sürüm
/// <see cref="To"/> ile aynıysa arayüz bir kez "Yenilikler (from → to)" penceresi gösterir; kapatınca dosya silinir.
/// </summary>
public sealed record UpdateTransition(string From, string To, string Notes)
{
    public const string FileName = "gecis.json";

    public string ToJson() => JsonSerializer.Serialize(this, AppSettings.JsonOptions);

    /// <summary>Okunamayan ya da sürümü geçersiz dosya null döner.</summary>
    public static UpdateTransition? Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json) || json.Length > UpdatePackage.MaxInfoBytes) return null;
        try
        {
            var t = JsonSerializer.Deserialize<UpdateTransition>(json, AppSettings.JsonOptions);
            if (t is null || UpdatePackage.ParseVersion(t.To) is null) return null;
            var notes = (t.Notes ?? "").Trim();
            return t with { From = (t.From ?? "").Trim(), To = t.To.Trim(), Notes = notes.Length > 2000 ? notes[..2000] : notes };
        }
        catch (JsonException) { return null; }
    }

    /// <summary>Kurulu sürüm geçişin hedefi mi (o zaman "Yenilikler" gösterilir)?</summary>
    public bool ShouldShow(string currentVersion) =>
        UpdatePackage.ParseVersion(currentVersion) is { } cur && UpdatePackage.ParseVersion(To) == cur;
}

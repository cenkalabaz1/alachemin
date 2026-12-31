using System.Text.Json.Nodes;

namespace Alachemin.App;

/// <summary>Hesap istekleri için küçük yardımcılar (parola yalnız sunucuya iletilir; günlüğe ve yanıta yazılmaz).</summary>
public sealed partial class UiBridge
{
    private static string Str(JsonNode? payload, string key) => payload?[key]?.GetValue<string>() ?? "";

    private static async Task<object?> Box<T>(Task<T> task) => await task;
}

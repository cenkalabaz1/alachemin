using System.Text.Json;

namespace Alachemin.Core.Support;

/// <summary>
/// Arayüze giden hata iletisi: uygulamanın kendi (Türkçe) iletisi aynen geçer, sistemden gelen yabancı dildeki ileti
/// yerine ne yapılacağını söyleyen kısa bir cümle konur. Asıl ileti günlüktedir.
/// </summary>
public static class UiError
{
    public static string Message(Exception e) => e switch
    {
        _ when e.GetType().Assembly == typeof(UiError).Assembly => e.Message,
        JsonException or FormatException or OverflowException => "Gelen veri okunamadı.",
        // Uygulamanın attığı bağımsız değişken ve durum hataları Türkçedir; türetilmişleri (ObjectDisposed, ArgumentNull) sistemindir.
        _ when e.GetType() == typeof(ArgumentException) || e.GetType() == typeof(InvalidOperationException) => e.Message,
        UnauthorizedAccessException => "Dosyaya erişim izni yok. Dosya başka bir programda açık olabilir.",
        HttpRequestException => "Adrese ulaşılamadı. İnternet bağlantısını denetle.",
        OperationCanceledException or TimeoutException => "Süre doldu, yanıt gelmedi. Yeniden dene.",
        IOException => "Dosya okunamadı ya da yazılamadı. Disk dolu ya da dosya başka bir programda açık olabilir.",
        _ => "İşlem yapılamadı. Ayrıntı günlük dosyasında.",
    };
}

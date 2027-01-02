namespace Alachemin.App;

/// <summary>Pencere, tepsi ve katmanın kendi yazıları; arayüzdeki TR | EN seçimine uyar. Oyun çevirisinin diliyle ilgisi yoktur.</summary>
internal static class Dil
{
    public static string T(string tr, string en) => App.Services?.Settings.UiLanguage == "en" ? en : tr;
}

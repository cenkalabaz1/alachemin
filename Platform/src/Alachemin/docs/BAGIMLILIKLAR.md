# Bağımlılıklar ve lisansları

| Bileşen | Sürüm | Lisans | Nerede |
|---|---|---|---|
| .NET 10 / WPF | 10.0 | MIT | tüm projeler |
| Microsoft.Web.WebView2 | 1.0.3537.50 | Microsoft (BSD-3 benzeri, yeniden dağıtılabilir) | Alachemin.App |
| System.Security.Cryptography.ProtectedData | 10.0.0 | MIT | Alachemin.Windows (DPAPI) |
| xUnit, Microsoft.NET.Test.Sdk, coverlet | şablon | Apache-2.0 / MIT | testler |
| Anthropic (NuGet) | 13.14.0 | Apache-2.0 | Claude çeviri motoru (resmî SDK) — A4 |
| Microsoft.ML.OnnxRuntime | 1.32.0 | MIT | çevrimdışı çeviri (A8) |
| Microsoft.ML.Tokenizers | 3.0.0 | MIT | SentencePiece belirteçleme (A8) |
| opus-mt-tc-big-en-tr (model, indirilir) | ce128ea8 | CC-BY-4.0 | çevrimdışı çeviri modeli; repoda yok |

.NET çalışma zamanı 1.0.1'den beri setup'ın içindedir. 1.0.1 yeni bağımlılık getirmedi.
Çalışma zamanı gereksinimi: Microsoft Edge WebView2 Runtime (Windows 11'de hazır gelir).

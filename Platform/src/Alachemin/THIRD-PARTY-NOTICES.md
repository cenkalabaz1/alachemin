# Üçüncü taraf bileşenler

Alachemin aşağıdaki açık kaynak bileşenleri kullanır. Her biri kendi lisansıyla dağıtılır.

| Bileşen | Sürüm | Lisans | Kaynak |
|---|---|---|---|
| .NET / WPF | 10 | MIT | https://github.com/dotnet |
| Microsoft.Web.WebView2 | 1.0.3537.50 | Microsoft WebView2 SDK lisansı (BSD-3 benzeri) | https://www.nuget.org/packages/Microsoft.Web.WebView2 |
| System.Security.Cryptography.ProtectedData | 10.0.0 | MIT | https://github.com/dotnet/runtime |
| Anthropic (C# SDK) | 13.14.0 | Apache-2.0 | https://github.com/anthropics/anthropic-sdk-csharp |
| Microsoft.Extensions.AI.Abstractions (Anthropic SDK bağımlılığı) | paketle gelen | MIT | https://github.com/dotnet/extensions |
| Microsoft.Windows.SDK.NET / WinRT.Runtime (CsWinRT) | .NET SDK ile | MIT | https://github.com/microsoft/CsWinRT |
| Microsoft.ML.OnnxRuntime | 1.32.0 | MIT | https://github.com/microsoft/onnxruntime |
| Microsoft.ML.Tokenizers | 3.0.0 | MIT | https://github.com/dotnet/machinelearning |
| LLamaSharp (+ Backend.Cpu, Backend.Vulkan.Windows) | 0.30.0 | MIT | https://github.com/SciSharp/LLamaSharp |
| llama.cpp / ggml (LLamaSharp içindeki yerel kütüphaneler) | LLamaSharp 0.30.0 ile | MIT | https://github.com/ggml-org/llama.cpp |

## Apache License 2.0 (Anthropic C# SDK)

Anthropic C# SDK, Apache License, Version 2.0 ile lisanslanmıştır. Lisansın tam metni:
https://www.apache.org/licenses/LICENSE-2.0 — paketle gelen LICENSE dosyası NuGet paketinin içindedir
(`anthropic.13.14.0.nupkg` → `LICENSE`). Bu bileşende değişiklik yapılmamıştır.

## Çalışma zamanında kullanılan Windows bileşenleri

Windows.Graphics.Capture, Windows.Media.Ocr, Windows.Media.SpeechSynthesis ve DPAPI işletim sisteminin
parçasıdır; uygulamayla dağıtılmaz.

## Dış hizmetler

DeepL, OpenAI uyumlu sunucular, Google Gemini ve Anthropic Claude yalnız kullanıcı kendi anahtarını girip
seçtiğinde ve yalnız çevrilecek altyazı metni (ve isteğe bağlı oyun adı, sözlük terimleri, önceki 3 satır)
için çağrılır. Uygulama telemetri göndermez.

## Lisans uyumu notu
Alachemin GPL-3.0-or-later ile dağıtılır. MIT ve Apache-2.0 bileşenler GPLv3 ile uyumludur.
Microsoft WebView2 SDK ve Windows bileşenleri Microsoft lisanslıdır; Windows'un sistem bileşeni
gibi kullanılırlar. Ticari dağıtımdan önce bir hukukçuya teyit ettirilmesi önerilir.

## Çevrimdışı çeviri modeli (uygulamayla dağıtılmaz, kullanıcı isteğiyle indirilir)
"opus-mt-tc-big-en-tr" — Helsinki-NLP, Language Technology Research Group, University of Helsinki
(OPUS-MT projesi), Creative Commons Attribution 4.0 (CC-BY-4.0). ONNX dönüşümü: onnx-community
(https://huggingface.co/onnx-community/opus-mt-tc-big-en-tr, revizyon ce128ea8). Modelde değişiklik yapılmamıştır.
Lisans: https://creativecommons.org/licenses/by/4.0/

"TranslateGemma 4B / 12B" — Google. Gemma Kullanım Koşulları (Gemma Terms of Use) ve Yasaklı Kullanım
Politikası geçerlidir: https://ai.google.dev/gemma/terms · https://ai.google.dev/gemma/prohibited_use_policy
GGUF (4 bit) dönüşümleri: 42ailab/TranslateGemma-4B-GGUF (revizyon ce9d22e1) ve anilb/translategemma-gguf
(revizyon b4a4747a). Modeller uygulamayla dağıtılmaz; kullanıcı Çeviri sayfasından isterse indirir ve
koşulları kendisi kabul etmiş olur. Modellerde değişiklik yapılmamıştır. Uygulama model ağırlıklarına
bağlanmaz, yalnız onları veri olarak okur; GPL-3.0 kodu ile Gemma koşulları birbirinden ayrıdır.

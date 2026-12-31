using System.Text;
using Alachemin.Core.Dubbing;
using Alachemin.Core.Output;
using Alachemin.Core.Pipeline;
using Alachemin.Core.Settings;

namespace Alachemin.Core.Tests;

// WP-I: çeviri hızı, görünüm ekleri (önceki satırlar), sayaçlar, geçmiş kaynağı, oyun tahmini, günlük kuyruğu, güvenlik duvarı,
// oyun sesi kısma, çevrimdışı iş parçacığı ayarı.

public class TranslationSpeedTests
{
    private static readonly DateTime T0 = new(2026, 11, 30, 20, 0, 0, DateTimeKind.Utc);
    private static DateTime At(int ms) => T0.AddMilliseconds(ms);

    [Fact]
    public void Balanced_IsExactlyTheOldFixedValues()
    {
        Assert.Equal(new SpeedTuning(2, 0.7, 0, 5), TranslationSpeed.Preset("balanced"));
        Assert.Equal(SpeedTuning.Balanced, new TranslationSpeed().Resolve());
        // Yeni kararlılaştırıcı/birleştirici varsayılanları da aynı sayılar.
        var s = new SubtitleStabilizer();
        Assert.Equal(SubtitleStabilizer.StableReads, s.Reads);
        Assert.Equal(SubtitleStabilizer.GarbledHold, s.GarbledWait);
        Assert.Equal(TimeSpan.Zero, s.IncompleteWait);
        Assert.Equal(TimeSpan.FromSeconds(5), new SentenceJoiner().Window);
        var applied = new SubtitleStabilizer();
        applied.Apply(SpeedTuning.Balanced);
        Assert.Equal(s.Reads, applied.Reads);
        Assert.Equal(s.GarbledWait, applied.GarbledWait);
        Assert.Equal(s.IncompleteWait, applied.IncompleteWait);
    }

    [Fact]
    public void Presets_AreOrdered_FastToAccurate()
    {
        var f = TranslationSpeed.Preset("fast");
        var b = TranslationSpeed.Preset("balanced");
        var a = TranslationSpeed.Preset("accurate");
        Assert.True(f.StableReads < b.StableReads && b.StableReads < a.StableReads);
        Assert.True(f.GarbledSeconds < b.GarbledSeconds && b.GarbledSeconds < a.GarbledSeconds);
        Assert.True(f.IncompleteSeconds <= b.IncompleteSeconds && b.IncompleteSeconds < a.IncompleteSeconds);
        Assert.True(f.JoinSeconds < b.JoinSeconds && b.JoinSeconds < a.JoinSeconds);
        Assert.Equal(b, TranslationSpeed.Preset("bilinmeyen"));
    }

    [Fact]
    public void CustomSliders_AreClamped_AndOnlyUsedWhenCustom()
    {
        var wild = new TranslationSpeed { Mode = "fast", Custom = true, StableReads = 99, GarbledSeconds = -5, IncompleteSeconds = 50, JoinSeconds = double.NaN };
        var t = wild.Resolve();
        Assert.Equal(4, t.StableReads);
        Assert.Equal(0.2, t.GarbledSeconds);
        Assert.Equal(1.5, t.IncompleteSeconds);
        Assert.Equal(5, t.JoinSeconds); // NaN → varsayılan

        // Özel değilken sürgü sayıları yok sayılır, mod geçerli olur.
        var notCustom = new TranslationSpeed { Mode = "accurate", Custom = false, StableReads = 1 };
        Assert.Equal(TranslationSpeed.Preset("accurate"), notCustom.Resolve());
        // Sanitized: sürgüler seçili modun değerlerini gösterir; geçersiz mod Dengeli olur.
        var s = new TranslationSpeed { Mode = "zzz", StableReads = 1 }.Sanitized();
        Assert.Equal("balanced", s.Mode);
        Assert.Equal(2, s.StableReads);
    }

    [Fact]
    public void AppSettings_Defaults_AndClampThreads()
    {
        var d = new AppSettings();
        Assert.Equal(4, d.OfflineThreads);
        Assert.Equal(SpeedTuning.Balanced, d.Speed.Resolve());
        Assert.Equal(1, (d with { OfflineThreads = 0 }).Sanitized().OfflineThreads);
        Assert.Equal(8, (d with { OfflineThreads = 99 }).Sanitized().OfflineThreads);
        Assert.Equal(6, (d with { OfflineThreads = 6 }).Sanitized().OfflineThreads);
        Assert.Equal("balanced", (d with { Speed = new TranslationSpeed { Mode = "x" } }).Sanitized().Speed.Mode);
    }

    [Fact]
    public void Fast_ShowsUnfinishedTextOnFirstRead()
    {
        var s = new SubtitleStabilizer();
        s.Apply(TranslationSpeed.Preset("fast"));
        Assert.Equal(StabilizerEventKind.Shown, Assert.Single(s.Observe("We have to leave before the", At(0), true)).Kind);
    }

    [Fact]
    public void Accurate_NeedsThreeReads_ForUnfinishedText_AndWaitsForSentence()
    {
        var s = new SubtitleStabilizer();
        s.Apply(TranslationSpeed.Preset("accurate")); // 3 okuma, 500 ms yarım cümle beklemesi
        const string half = "We have to leave before the";
        Assert.Empty(s.Observe(half, At(0), true));
        Assert.Empty(s.Observe(half, At(100), false));
        Assert.Empty(s.Observe(half, At(200), false)); // 3 okuma tamam ama 500 ms dolmadı
        Assert.Equal(StabilizerEventKind.Shown, Assert.Single(s.Observe(half, At(550), false)).Kind);
    }

    [Fact]
    public void Accurate_FinishedSentence_StillShownImmediately()
    {
        var s = new SubtitleStabilizer();
        s.Apply(TranslationSpeed.Preset("accurate"));
        Assert.Equal(StabilizerEventKind.Shown, Assert.Single(s.Observe("We have to leave before the storm hits.", At(0), true)).Kind);
    }

    [Fact]
    public void GarbledWait_FollowsSetting()
    {
        var s = new SubtitleStabilizer();
        s.Apply(new SpeedTuning(2, 1.5, 0, 5));
        const string junk = "Wh3re d1d th3y g0";
        Assert.Empty(s.Observe(junk, At(0), true));
        Assert.Empty(s.Observe(junk, At(100), false));
        Assert.Empty(s.Observe(junk, At(1000), false)); // 700 ms geçti ama ayar 1,5 sn
        Assert.Equal(StabilizerEventKind.Shown, Assert.Single(s.Observe(junk, At(1700), false)).Kind);
    }

    [Fact]
    public void JoinWindow_IsApplied()
    {
        var j = new SentenceJoiner();
        j.Apply(new SpeedTuning(2, 0.7, 0, 2));
        Assert.Equal(TimeSpan.FromSeconds(2), j.Window);
        var t = DateTime.UtcNow;
        j.Prepare(1, "I was going to tell you that", null, t);
        // 3 sn sonra gelen devam, 2 sn'lik pencerede kalmadığı için birleşmez.
        Assert.Equal("the bridge is out.", j.Prepare(2, "the bridge is out.", null, t.AddSeconds(3)));
    }
}

public class StyleExtrasTests
{
    [Fact]
    public void Defaults_KeepOldLook()
    {
        var st = new SubtitleStyle();
        Assert.False(st.BoxFullWidth);
        Assert.False(st.Bold);
        Assert.False(st.StackPrevious);
        Assert.Equal(2, st.StackCount);
    }

    [Fact]
    public void StackCount_IsClamped() =>
        Assert.Equal([1, 2], new[] { 0, 9 }.Select(n => (new SubtitleStyle { StackCount = n }).Sanitized().StackCount).ToArray());

    private static SubtitleState Ready(long id, string target, string? speaker = null) =>
        new(id, SubtitleStatus.Ready, "src", speaker, target, null, "e", 10, false);

    private static SubtitleState Translating(long id, string oldTarget) =>
        new(id, SubtitleStatus.Translating, "src", null, oldTarget, null, "e", 0, false);

    [Fact]
    public void ReplacedLines_BecomePrevious_OldestFirst_MaxTwo()
    {
        var t = DateTime.UtcNow;
        var st = new LineStack();
        Assert.Empty(st.Observe(Ready(1, "bir"), t));
        Assert.Empty(st.Observe(Translating(2, "bir"), t.AddSeconds(1))); // çevriliyor: eski metin taşınır, yeni satır sayılmaz
        Assert.Equal(["bir"], st.Observe(Ready(2, "iki"), t.AddSeconds(2)).Select(l => l.Text));
        Assert.Equal(["bir", "iki"], st.Observe(Ready(3, "üç"), t.AddSeconds(3)).Select(l => l.Text));
        Assert.Equal(["iki", "üç"], st.Observe(Ready(4, "dört"), t.AddSeconds(4)).Select(l => l.Text)); // en çok 2
    }

    [Fact]
    public void SameId_Revision_IsNotAPreviousLine()
    {
        var t = DateTime.UtcNow;
        var st = new LineStack();
        st.Observe(Ready(1, "ilk hali"), t);
        Assert.Empty(st.Observe(Ready(1, "düzeltilmiş hali"), t.AddSeconds(1)));
    }

    [Fact]
    public void Empty_ClearsStack_AndAgeExpires()
    {
        var t = DateTime.UtcNow;
        var st = new LineStack();
        st.Observe(Ready(1, "bir"), t);
        st.Observe(Ready(2, "iki"), t.AddSeconds(1));
        Assert.Empty(st.Observe(SubtitleState.Empty, t.AddSeconds(2)));
        Assert.Empty(st.Observe(Ready(3, "üç"), t.AddSeconds(3)));

        st.Observe(Ready(4, "dört"), t.AddSeconds(4)); // "üç" önceki oldu
        Assert.Empty(st.Observe(Translating(4, "dört"), t.AddSeconds(4) + LineStack.MaxAge + TimeSpan.FromSeconds(1)));
    }

    [Fact]
    public void Annotate_AddsOnlyRequestedCount_AndZeroMeansOff()
    {
        var t = DateTime.UtcNow;
        var st = new LineStack();
        st.Annotate(Ready(1, "bir"), t, 2);
        st.Annotate(Ready(2, "iki"), t.AddSeconds(1), 2);
        var one = st.Annotate(Ready(3, "üç"), t.AddSeconds(2), 1);
        Assert.Equal(["iki"], one.Previous!.Select(l => l.Text));
        Assert.Null(st.Annotate(Ready(4, "dört"), t.AddSeconds(3), 0).Previous); // kapalı: ekleme yok (yığın yine izler)
    }

    [Fact]
    public void Speaker_IsKeptOnPreviousLine()
    {
        var t = DateTime.UtcNow;
        var st = new LineStack();
        st.Observe(Ready(1, "selam", "ANYA"), t);
        var prev = st.Observe(Ready(2, "nasılsın", "MARCUS"), t.AddSeconds(1));
        Assert.Equal(new StackedLine("ANYA", "selam"), Assert.Single(prev));
    }
}

public class LiveStatsTests
{
    private static readonly DateTime T0 = new(2026, 11, 30, 20, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Empty_IsZero()
    {
        var s = new LiveStats().Snapshot(T0);
        Assert.Equal(new LiveStatsSnapshot(0, 0, 0, 0, 0), s);
    }

    [Fact]
    public void Rate_Average_Last_CacheHit()
    {
        var st = new LiveStats();
        st.Record(T0, 400, false);
        st.Record(T0.AddSeconds(10), 600, false);
        st.Record(T0.AddSeconds(20), 0, true);
        st.Record(T0.AddSeconds(30), 0, true);
        var s = st.Snapshot(T0.AddSeconds(31));
        Assert.Equal(4, s.Lines);
        Assert.Equal(0.8, s.LinesPerMinute); // 4 satır / 5 dk
        Assert.Equal(500, s.AverageMs);       // yalnız motorun çevirdikleri
        Assert.Equal(600, s.LastMs);
        Assert.Equal(50, s.CacheHitPercent);
    }

    [Fact]
    public void OldLines_LeaveTheWindow_ButLastLatencyStays()
    {
        var st = new LiveStats();
        st.Record(T0, 700, false);
        var s = st.Snapshot(T0 + TimeSpan.FromMinutes(6));
        Assert.Equal(0, s.Lines);
        Assert.Equal(0, s.LinesPerMinute);
        Assert.Equal(0, s.AverageMs);
        Assert.Equal(700, s.LastMs);
    }

    [Fact]
    public void CapacityIsBounded()
    {
        var st = new LiveStats { Window = TimeSpan.FromDays(1) };
        for (var i = 0; i < LiveStats.MaxEntries + 50; i++) st.Record(T0, 10, false);
        Assert.Equal(LiveStats.MaxEntries, st.Snapshot(T0).Lines);
    }

    [Fact]
    public void Reset_Clears()
    {
        var st = new LiveStats();
        st.Record(T0, 100, false);
        st.Reset();
        Assert.Equal(new LiveStatsSnapshot(0, 0, 0, 0, 0), st.Snapshot(T0));
    }
}

public class HistorySourceTests
{
    private static HistoryEntry E(string engine, long ms) => new(DateTime.Now, null, "a", "b", engine, ms);

    [Fact]
    public void Of_ClassifiesIdiomCacheAndEngine()
    {
        Assert.Equal("kalıp", HistorySource.Of(E("kalıp", 0)));
        Assert.Equal("önbellek", HistorySource.Of(E("deepl", 0)));
        Assert.Equal("deepl", HistorySource.Of(E("deepl", 220)));
        Assert.Equal("bilinmiyor", HistorySource.Of(E("", 50)));
    }

    [Fact]
    public void Distinct_AndFilter()
    {
        var all = new[] { E("deepl", 100), E("kalıp", 0), E("deepl", 0), E("claude:x", 300), E("deepl", 90) };
        Assert.Equal(["claude:x", "deepl", "kalıp", "önbellek"], HistorySource.Distinct(all));
        Assert.Equal(2, HistorySource.Filter(all, "deepl").Count());
        Assert.Single(HistorySource.Filter(all, "önbellek"));
        Assert.Equal(5, HistorySource.Filter(all, null).Count());
        Assert.Equal(5, HistorySource.Filter(all, "").Count());
        Assert.Empty(HistorySource.Filter(all, "yok"));
    }
}

public class GameGuessTests
{
    [Theory]
    [InlineData("Elden Ring™", "eldenring", "Elden Ring")]
    [InlineData("  Hades   II ", "Hades2", "Hades II")]
    [InlineData("", "ForzaHorizon5-Win64-Shipping", "Forza Horizon 5")]
    [InlineData("D:\\Games\\x.exe", "witcher3.exe", "witcher 3")]
    public void Suggests(string title, string process, string expected) => Assert.Equal(expected, GameGuess.Suggest(title, process));

    [Theory]
    [InlineData("Netflix - Google Chrome", "chrome")]
    [InlineData("PS Remote Play", "RemotePlay")]
    [InlineData("Program Manager", "explorer.exe")]
    [InlineData("OBS 30.0 - Profil: x", "obs64")]
    [InlineData("Veyra 2.2.2", "Veyra")]
    [InlineData("Moonlight", "moonlight.exe")]
    public void Not_Games_GetNoSuggestion(string title, string process) => Assert.Null(GameGuess.Suggest(title, process));

    [Fact]
    public void Empty_And_Long()
    {
        Assert.Null(GameGuess.Suggest(null, null));
        Assert.Null(GameGuess.Suggest("", ""));
        Assert.Equal(GameGuess.MaxLength, GameGuess.Suggest(new string('A', 200), "game")!.Length);
    }

    [Fact]
    public void Prettify() => Assert.Equal("Cyber punk 2077", GameGuess.Prettify("Cyber_punk_2077_x64"));
}

public class LogTailTests
{
    [Fact]
    public void Takes_LastLines_AndMasks()
    {
        var text = string.Join("\r\n", Enumerable.Range(1, 400).Select(i => $"satir {i}")) + "\r\n";
        var tail = LogTail.Last(text, 300).Split('\n');
        Assert.Equal(300, tail.Length);
        Assert.Equal("satir 101", tail[0]);
        Assert.Equal("satir 400", tail[^1]);

        var masked = LogTail.Last("istek ?key=SUPERGIZLIDEGER123 ve Bearer abcdefghijklmnop gitti\nmerhaba");
        Assert.DoesNotContain("SUPERGIZLIDEGER123", masked);
        Assert.DoesNotContain("abcdefghijklmnop", masked);
        Assert.EndsWith("merhaba", masked);
    }

    [Fact]
    public void KnownSecret_IsMasked()
    {
        SecretMasker.AddKnown("benim-ozel-anahtarim-xyz");
        Assert.DoesNotContain("benim-ozel-anahtarim-xyz", LogTail.Last("deneme benim-ozel-anahtarim-xyz sonu"));
    }

    [Fact]
    public void Empty_And_Join()
    {
        Assert.Equal("", LogTail.Last("", 300));
        Assert.Equal("", LogTail.Last("x", 0));
        Assert.Equal("b\nc", LogTail.Last("a\nb\n", "c\n", 2)); // eski + yeni dosya art arda, son 2 satır
        Assert.Equal("c", LogTail.Last("", "c\n", 5));
    }
}

public class FirewallRuleTests
{
    [Fact]
    public void AddArguments_PrivateProfileOnly_TcpPort()
    {
        var a = FirewallRule.AddArguments(47811);
        Assert.Equal("advfirewall firewall add rule name=\"Alachemin TV 47811\" dir=in action=allow protocol=TCP localport=47811 profile=private", a);
        Assert.DoesNotContain("public", a);
        Assert.DoesNotContain("any", a);
        Assert.Contains("show rule name=\"Alachemin TV 47811\"", FirewallRule.ShowArguments(47811));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(80)]
    [InlineData(70000)]
    public void InvalidPort_Rejected(int port)
    {
        Assert.Throws<ArgumentException>(() => FirewallRule.AddArguments(port));
        Assert.Throws<ArgumentException>(() => FirewallRule.ShowArguments(port));
    }
}

public class GameDuckerTests
{
    private sealed class Fake : IVolumeSessions
    {
        public Dictionary<string, float> Volumes { get; } = new() { ["a"] = 0.8f, ["b"] = 0.5f };
        public bool Throw;
        public IReadOnlyList<SessionVolume> Find() => Volumes.Select(p => new SessionVolume(p.Key, p.Value)).ToArray();
        public void Set(string id, float volume)
        {
            if (Throw) throw new InvalidOperationException("kapalı");
            Volumes[id] = volume;
        }
    }

    [Fact]
    public void Duck_Scales_ThenRestoresOriginal()
    {
        var f = new Fake();
        var d = new GameDucker(f);
        d.Duck(40);
        Assert.True(d.IsDucked);
        Assert.Equal(0.32f, f.Volumes["a"], 3);
        Assert.Equal(0.2f, f.Volumes["b"], 3);
        d.Duck(10); // zaten kısık: ikinci kısma yok
        Assert.Equal(0.32f, f.Volumes["a"], 3);
        d.Restore();
        Assert.False(d.IsDucked);
        Assert.Equal(0.8f, f.Volumes["a"], 3);
        Assert.Equal(0.5f, f.Volumes["b"], 3);
        d.Restore(); // ikinci geri yükleme zararsız
        Assert.Equal(0.8f, f.Volumes["a"], 3);
    }

    [Fact]
    public void Duck_100Percent_DoesNothing_AndNeverRaises()
    {
        var f = new Fake();
        var d = new GameDucker(f);
        d.Duck(100);
        Assert.False(d.IsDucked);
        Assert.Equal(0.8f, f.Volumes["a"], 3);
        d.Duck(250); // sınırlanır: 100
        Assert.False(d.IsDucked);
    }

    [Fact]
    public void Restore_LeavesUserChangedVolume_Alone()
    {
        var f = new Fake();
        var d = new GameDucker(f);
        d.Duck(50);
        f.Volumes["a"] = 0.9f; // kullanıcı karıştırıcıdan değiştirdi
        d.Restore();
        Assert.Equal(0.9f, f.Volumes["a"], 3);   // dokunulmadı
        Assert.Equal(0.5f, f.Volumes["b"], 3);   // kısılmış kalan geri yüklendi
    }

    [Fact]
    public void NoSessions_IsNotDucked_AndRetriesLater()
    {
        var f = new Fake();
        f.Volumes.Clear();
        var d = new GameDucker(f);
        d.Duck(40);
        Assert.False(d.IsDucked);
        f.Volumes["late"] = 1f; // oyun sonradan ses çıkarmaya başladı
        d.Duck(40);
        Assert.True(d.IsDucked);
        Assert.Equal(0.4f, f.Volumes["late"], 3);
    }

    [Fact]
    public void SetFailure_IsLogged_NotThrown()
    {
        var f = new Fake { Throw = true };
        var logs = new List<string>();
        var d = new GameDucker(f, null, logs.Add);
        d.Duck(40);
        Assert.False(d.IsDucked);
        Assert.NotEmpty(logs);
    }

    [Fact]
    public void CrashRecovery_FromDisk_RestoresVolume()
    {
        var path = Path.Combine(Path.GetTempPath(), "alachemin-duck-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            var f = new Fake();
            var first = new GameDucker(f, path);
            first.Duck(25);
            Assert.True(File.Exists(path));
            Assert.Equal(0.2f, f.Volumes["a"], 3);

            // "Çökme": ilk denetleyici geri yüklemeden gider; yenisi diskten toparlar.
            var second = new GameDucker(f, path);
            second.RecoverFromDisk();
            Assert.Equal(0.8f, f.Volumes["a"], 3);
            Assert.Equal(0.5f, f.Volumes["b"], 3);
            Assert.False(File.Exists(path));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void Restore_DeletesStateFile_AndCorruptFileIsIgnored()
    {
        var path = Path.Combine(Path.GetTempPath(), "alachemin-duck-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            var d = new GameDucker(new Fake(), path);
            d.Duck(40);
            Assert.True(File.Exists(path));
            d.Restore();
            Assert.False(File.Exists(path));

            File.WriteAllText(path, "{bozuk");
            var logs = new List<string>();
            new GameDucker(new Fake(), path, logs.Add).RecoverFromDisk();
            Assert.NotEmpty(logs);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void DubbingSettings_DuckDefaults_AndClamp()
    {
        var d = new DubbingSettings();
        Assert.False(d.DuckGame);
        Assert.Equal(40, d.DuckPercent);
        Assert.Equal(0, (d with { DuckPercent = -5 }).Sanitized().DuckPercent);
        Assert.Equal(100, (d with { DuckPercent = 500 }).Sanitized().DuckPercent);
    }
}

public class QrEncoderTests
{
    [Theory]
    [InlineData(1, 21)]
    [InlineData(2, 25)]
    [InlineData(7, 45)]
    [InlineData(10, 57)]
    public void Size_IsFourTimesVersionPlus17(int version, int size)
    {
        var payload = new string('a', QrEncoder.CapacityBytes(version));
        var qr = QrEncoder.Encode(payload);
        Assert.Equal(version, qr.Version);
        Assert.Equal(size, qr.Size);
    }

    [Fact]
    public void CapacityBytes_MatchTheSpecTable()
    {
        // Düzey M, bayt kipi: 14, 26, 42, 62, 84, 106, 122, 152, 180, 213 bayt (ISO/IEC 18004 Çizelge 7).
        Assert.Equal([14, 26, 42, 62, 84, 106, 122, 152, 180, 213], Enumerable.Range(1, 10).Select(QrEncoder.CapacityBytes).ToArray());
    }

    [Fact]
    public void VersionChoice_IsSmallestThatFits()
    {
        Assert.Equal(1, QrEncoder.Encode(new string('x', 14)).Version);
        Assert.Equal(2, QrEncoder.Encode(new string('x', 15)).Version);
        Assert.Equal(3, QrEncoder.Encode(new string('x', 27)).Version);
        Assert.Equal(10, QrEncoder.Encode(new string('x', 213)).Version);
        Assert.Throws<ArgumentException>(() => QrEncoder.Encode(new string('x', 214)));
    }

    [Theory]
    [InlineData("A")]
    [InlineData("HELLO")]
    [InlineData("http://192.168.1.23:47811/tv?k=AbCdEfGh1234567890")]
    public void FinderPatterns_TimingAndDarkModule(string text)
    {
        var q = QrEncoder.Encode(text);
        var n = q.Size;
        foreach (var (ox, oy) in new[] { (0, 0), (n - 7, 0), (0, n - 7) })
            for (var y = 0; y < 7; y++)
                for (var x = 0; x < 7; x++)
                {
                    var ring = Math.Max(Math.Abs(x - 3), Math.Abs(y - 3));
                    Assert.Equal(ring != 2, q[ox + x, oy + y]); // 7x7: koyu dış halka, açık, koyu 3x3 çekirdek
                }
        // Ayırıcılar (açık şerit).
        for (var i = 0; i < 8; i++)
        {
            Assert.False(q[7, i]); Assert.False(q[i, 7]);
            Assert.False(q[n - 8, i]); Assert.False(q[n - 1 - i, 7]);
            Assert.False(q[7, n - 1 - i]); Assert.False(q[i, n - 8]);
        }
        // Zamanlama deseni: 6. satır ve sütun sırayla koyu/açık.
        for (var i = 8; i < n - 8; i++)
        {
            Assert.Equal(i % 2 == 0, q[i, 6]);
            Assert.Equal(i % 2 == 0, q[6, i]);
        }
        Assert.True(q[8, n - 8]); // hep koyu modül
    }

    [Fact]
    public void AlignmentPattern_Version2()
    {
        var q = QrEncoder.Encode(new string('a', 20)); // v2: merkez (18,18)
        Assert.Equal(2, q.Version);
        for (var dy = -2; dy <= 2; dy++)
            for (var dx = -2; dx <= 2; dx++)
                Assert.Equal(Math.Max(Math.Abs(dx), Math.Abs(dy)) != 1, q[18 + dx, 18 + dy]);
    }

    [Fact]
    public void FormatBits_KnownValues_AndBchValid()
    {
        // Düzey M + maske 0..7 için standart biçim bilgisi dizileri (ISO/IEC 18004 Ek C).
        int[] expected = [0b101010000010010, 0b101000100100101, 0b101111001111100, 0b101101101001011,
                          0b100010111111001, 0b100000011001110, 0b100111110010111, 0b100101010100000];
        for (var m = 0; m < 8; m++)
        {
            Assert.Equal(expected[m], QrEncoder.FormatBits(m));
            Assert.Equal(0, Bch(QrEncoder.FormatBits(m) ^ 0x5412, 0x537)); // kalan sıfır: geçerli kod sözcüğü
        }
    }

    [Fact]
    public void VersionBits_KnownValues()
    {
        Assert.Equal(0b000111110010010100, QrEncoder.VersionBits(7)); // 0x07C94
        Assert.Equal(0b001000010110111100, QrEncoder.VersionBits(8)); // 0x085BC
        Assert.Equal(0, Bch(QrEncoder.VersionBits(10), 0x1F25));
    }

    private static int Bch(int value, int generator)
    {
        var gl = 31 - int.LeadingZeroCount(generator);
        for (var i = 31 - int.LeadingZeroCount(value); i >= gl; i--)
            if (((value >> i) & 1) != 0) value ^= generator << (i - gl);
        return value;
    }

    [Fact]
    public void FormatInfo_InMatrix_DecodesToChosenMask()
    {
        var q = QrEncoder.Encode("http://192.168.0.5:47811/obs?k=abc");
        var n = q.Size;
        // İlk kopya (sol üst bulucunun çevresi) ve ikinci kopya aynı 15 biti taşır.
        int First()
        {
            var bits = 0;
            for (var i = 0; i <= 5; i++) bits |= (q[8, i] ? 1 : 0) << i;
            bits |= (q[8, 7] ? 1 : 0) << 6;
            bits |= (q[8, 8] ? 1 : 0) << 7;
            bits |= (q[7, 8] ? 1 : 0) << 8;
            for (var i = 9; i < 15; i++) bits |= (q[14 - i, 8] ? 1 : 0) << i;
            return bits;
        }
        int Second()
        {
            var bits = 0;
            for (var i = 0; i < 8; i++) bits |= (q[n - 1 - i, 8] ? 1 : 0) << i;
            for (var i = 8; i < 15; i++) bits |= (q[8, n - 15 + i] ? 1 : 0) << i;
            return bits;
        }
        Assert.Equal(QrEncoder.FormatBits(q.Mask), First());
        Assert.Equal(First(), Second());
    }

    [Fact]
    public void ReedSolomon_KnownVector_HelloWorld_1M()
    {
        // Yaygın eğitim örneği: "HELLO WORLD" 1-M, 16 veri sözcüğü → 10 hata düzeltme sözcüğü.
        byte[] data = [32, 91, 11, 120, 209, 114, 220, 77, 67, 64, 236, 17, 236, 17, 236, 17];
        byte[] ec = [196, 35, 39, 119, 235, 215, 231, 226, 93, 23];
        Assert.Equal(ec, QrEncoder.Remainder(data, QrEncoder.Generator(10)));
    }

    [Theory]
    [InlineData(7)]
    [InlineData(18)]
    [InlineData(26)]
    public void ReedSolomon_CodewordHasZeroSyndromes(int degree)
    {
        var data = Enumerable.Range(0, 40).Select(i => (byte)(i * 37 + 11)).ToArray();
        var word = data.Concat(QrEncoder.Remainder(data, QrEncoder.Generator(degree))).ToArray();
        var root = 1; // α^i
        for (var i = 0; i < degree; i++)
        {
            var acc = 0;
            foreach (var c in word) acc = QrEncoder.Mul(acc, root) ^ c; // Horner
            Assert.Equal(0, acc);
            root = QrEncoder.Mul(root, 2);
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    [InlineData(8)]
    [InlineData(10)]
    public void Codewords_RoundTrip_ThroughTheMatrix(int version)
    {
        var text = new string(Enumerable.Range(0, QrEncoder.CapacityBytes(version)).Select(i => (char)('a' + i * 7 % 26)).ToArray());
        var q = QrEncoder.Encode(text);
        Assert.Equal(version, q.Version);
        var n = q.Size;

        // Matristen sözcükleri geri oku (maske kaldır, zikzak sırası) ve kodlayıcının ürettiğiyle karşılaştır.
        var bits = new List<bool>();
        for (var right = n - 1; right >= 1; right -= 2)
        {
            if (right == 6) right = 5;
            for (var vert = 0; vert < n; vert++)
                for (var j = 0; j < 2; j++)
                {
                    var x = right - j;
                    var y = ((right + 1) & 2) == 0 ? n - 1 - vert : vert;
                    if (q.IsFunction(x, y)) continue;
                    bits.Add(q[x, y] ^ QrEncoder.MaskApplies(q.Mask, x, y));
                }
        }
        var read = new byte[q.Codewords.Length];
        for (var i = 0; i < read.Length; i++)
            for (var b = 0; b < 8; b++) read[i] = (byte)((read[i] << 1) | (bits[i * 8 + b] ? 1 : 0));
        Assert.Equal(q.Codewords, read);
        Assert.True(bits.Count - read.Length * 8 < 8); // artan bit yalnız kalan modüller (0–7)

        // Blokları ayır, her blokta hata düzeltme kalanının tutarlı olduğunu ve veri baytlarının metni verdiğini doğrula.
        var l = QrEncoder.LayoutOf(version);
        var blocks = l.Blocks1 + l.Blocks2;
        var data = new List<byte>[blocks];
        for (var b = 0; b < blocks; b++) data[b] = [];
        var pos = 0;
        for (var i = 0; i < Math.Max(l.Data1, l.Data2); i++)
            for (var b = 0; b < blocks; b++)
                if (i < (b < l.Blocks1 ? l.Data1 : l.Data2)) data[b].Add(read[pos++]);
        var ecs = new List<byte>[blocks];
        for (var b = 0; b < blocks; b++) ecs[b] = [];
        for (var i = 0; i < l.EcPerBlock; i++)
            for (var b = 0; b < blocks; b++) ecs[b].Add(read[pos++]);
        var generator = QrEncoder.Generator(l.EcPerBlock);
        for (var b = 0; b < blocks; b++) Assert.Equal(ecs[b].ToArray(), QrEncoder.Remainder([.. data[b]], generator));

        var stream = data.SelectMany(d => d).ToArray();
        Assert.Equal(QrEncoder.BuildData(Encoding.UTF8.GetBytes(text), version), stream);
        // Veri akışı: 0100, uzunluk, baytlar.
        var headerBits = version >= 10 ? 16 : 8;
        var bitString = string.Concat(stream.Select(b => Convert.ToString(b, 2).PadLeft(8, '0')));
        Assert.Equal("0100", bitString[..4]);
        Assert.Equal(Encoding.UTF8.GetByteCount(text), Convert.ToInt32(bitString.Substring(4, headerBits), 2));
        var body = new byte[Encoding.UTF8.GetByteCount(text)];
        for (var i = 0; i < body.Length; i++) body[i] = Convert.ToByte(bitString.Substring(4 + headerBits + i * 8, 8), 2);
        Assert.Equal(text, Encoding.UTF8.GetString(body));
    }

    [Fact]
    public void Svg_ContainsNoPayload_AndHasQuietZone()
    {
        const string url = "http://10.0.0.5:47811/tv?k=GIZLIANAHTAR";
        var q = QrEncoder.Encode(url);
        var svg = q.ToSvg();
        Assert.StartsWith("<svg", svg);
        Assert.Contains($"viewBox=\"0 0 {q.Size + 8} {q.Size + 8}\"", svg);
        Assert.DoesNotContain("GIZLIANAHTAR", svg);
        Assert.DoesNotContain("http", svg.Replace("http://www.w3.org/2000/svg", ""));
        // Sessiz bölge: ilk koyu modül (0,0) sol üstten 4 birim içeride çizilir.
        Assert.Contains("M4 4h7", svg); // sol üst bulucunun ilk satırı: 7 koyu modül
    }

    [Fact]
    public void Deterministic()
    {
        var a = QrEncoder.Encode("http://192.168.1.2:47811/tv?k=xyz").ToSvg();
        var b = QrEncoder.Encode("http://192.168.1.2:47811/tv?k=xyz").ToSvg();
        Assert.Equal(a, b);
        Assert.NotEqual(a, QrEncoder.Encode("http://192.168.1.2:47811/tv?k=xyw").ToSvg());
    }
}

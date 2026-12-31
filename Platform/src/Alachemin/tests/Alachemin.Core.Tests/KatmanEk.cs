using System.Net;
using System.Net.Sockets;
using System.Text;
using Alachemin.Core.Geometry;
using Alachemin.Core.Output;
using Alachemin.Core.Pipeline;

namespace Alachemin.Core.Tests;

public class KatmanEk
{
    [Theory]
    [InlineData(2, 1.0)]  // zaten sığıyor
    [InlineData(3, 0.65)] // küçülünce sığar
    [InlineData(9, 0.6)]  // hiç sığmaz: en küçük boy
    public void UzunCeviri_SatirSayisinaSigacakKadarKuculur(int linesAtFull, double expected)
    {
        var used = 0.0;
        var k = LineFit.Scale(s => { used = s; return (int)Math.Ceiling(linesAtFull * s); }, 2);
        Assert.Equal(expected, k, 3);
        Assert.Equal(k, used); // yazıda kalan boy dönen boydur
    }

    [Fact]
    public void UzayanKutu_EkraninAltindanTasmaz()
    {
        var screen = new PixelRect(1920, 0, 1920, 1080); // ikinci ekran
        Assert.Equal(new PixelRect(2000, 100, 300, 200), LineFit.GrowDown(new PixelRect(2000, 100, 300, 40), 200, screen));
        Assert.Equal(new PixelRect(2000, 880, 300, 200), LineFit.GrowDown(new PixelRect(2000, 1030, 300, 40), 200, screen));
        Assert.Equal(new PixelRect(2000, 0, 300, 1080), LineFit.GrowDown(new PixelRect(2000, 500, 300, 40), 5000, screen));
    }

    private static SubtitleState Line(long id, string target) => new(id, SubtitleStatus.Ready, "x", null, target, null, "fake", 1, false);

    [Fact]
    public async Task OkumayanEkran_BirikmedenKapatilir()
    {
        await using var server = new LocalServer("k", 0, new Dictionary<string, StaticFile>());
        server.Start();
        using var tv = new TcpClient { ReceiveBufferSize = 4096 };
        await tv.ConnectAsync(IPAddress.Loopback, server.Port);
        await tv.GetStream().WriteAsync("GET /events?k=k HTTP/1.1\r\nHost: 127.0.0.1\r\n\r\n"u8.ToArray());
        for (var i = 0; i < 100 && server.ClientCount == 0; i++) await Task.Delay(20);
        Assert.Equal(1, server.ClientCount);

        var big = new string('a', 200_000); // ekran hiç okumuyor: arabellekler dolar
        for (var i = 0; i < 200 && server.ClientCount > 0; i++) server.Publish(Line(i, big));
        Assert.Equal(0, server.ClientCount);
    }

    [Fact]
    public async Task YayinSurerkenBaglananEkran_SonSatiriKacirmaz()
    {
        await using var server = new LocalServer("k", 0, new Dictionary<string, StaticFile>());
        server.Start();
        using var http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{server.Port}/"), Timeout = TimeSpan.FromSeconds(10) };
        for (var round = 0; round < 30; round++)
        {
            var get = http.GetAsync("events?k=k", HttpCompletionOption.ResponseHeadersRead);
            for (var i = 0; i < 20; i++) { server.Publish(Line(i, $"tur{round}-{i}")); await Task.Yield(); }
            server.Publish(Line(99, $"tur{round}-son"));
            using var response = await get;
            using var reader = new StreamReader(await response.Content.ReadAsStreamAsync(), Encoding.UTF8);
            while (!(await reader.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(5)))!.Contains($"tur{round}-son")) { }
        }
    }

    /// <summary>Arayüz ipliği gibi: devamlar yalnız bu iplik boşalınca çalışır, iplik beklerken hiç çalışmaz.</summary>
    private sealed class BlockedContext : SynchronizationContext
    {
        public override void Post(SendOrPostCallback d, object? state) { }
    }

    [Fact]
    public void ArayuzIpligindeBaslatilanSunucu_BeklenerekKapatilabilir()
    {
        var finished = false;
        var ui = new Thread(() =>
        {
            SynchronizationContext.SetSynchronizationContext(new BlockedContext());
            var server = new LocalServer("k", 0, new Dictionary<string, StaticFile>());
            server.Start();
            Thread.Sleep(100);
            finished = server.DisposeAsync().AsTask().Wait(TimeSpan.FromSeconds(5));
        }) { IsBackground = true };
        ui.Start();
        Assert.True(ui.Join(TimeSpan.FromSeconds(15)));
        Assert.True(finished, "Kapanış arayüz ipliğinde kilitlendi.");
    }
}

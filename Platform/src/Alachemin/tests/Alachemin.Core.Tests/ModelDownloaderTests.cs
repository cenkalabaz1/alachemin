using Alachemin.Core.Models;

namespace Alachemin.Core.Tests;

public class ModelDownloaderTests
{
    [Fact]
    public async Task Verify_GitBlobAndSha256()
    {
        var path = Path.Combine(Path.GetTempPath(), "alachemin-hash-" + Guid.NewGuid().ToString("N"));
        try
        {
            await File.WriteAllTextAsync(path, "hello\n");
            Assert.True(await ModelDownloader.VerifyAsync(path, new ModelFile("x", 6, HashKind.GitBlobSha1, "ce013625030ba8dba906f756967f9e9ca394464a"), default));
            Assert.True(await ModelDownloader.VerifyAsync(path, new ModelFile("x", 6, HashKind.Sha256, "5891b5b522d5df086d0ff0b110fbd9d21bb4fc7163af34d08286a2e846f6be03"), default));
            Assert.False(await ModelDownloader.VerifyAsync(path, new ModelFile("x", 6, HashKind.Sha256, new string('0', 64)), default));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void Spec_IsPinnedAndHttps()
    {
        var s = ModelSpec.OpusMtEnTr;
        Assert.StartsWith("https://huggingface.co/", s.BaseUrl);
        Assert.Contains("/resolve/ce128ea8", s.BaseUrl);
        Assert.InRange(s.TotalBytes, 500_000_000, 560_000_000);
    }
}

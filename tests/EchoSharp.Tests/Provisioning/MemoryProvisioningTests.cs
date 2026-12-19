// Licensed under the MIT license: https://opensource.org/licenses/MIT

using System.Security.Cryptography;
using System.Text;
using EchoSharp.Provisioning;
using EchoSharp.Provisioning.Hasher;
using EchoSharp.Provisioning.Unarchive;
using Xunit;

namespace EchoSharp.Tests.Provisioning;

public class MemoryProvisioningTests
{
    [Fact]
    public async Task DownloadModelAsync_VerifiesAndStoresSingleFileInMemory()
    {
        var bytes = "model data"u8.ToArray();
        using var memory = new MemoryModel();

        await DownloadAsync(memory, bytes, bytes);

        Assert.Equal(bytes, memory.GetModel(UnarchiverCopy.ModelName));
    }

    [Fact]
    public async Task DownloadModelAsync_RejectsEmptyFileIntegrityForNonEmptyModelAndCleansUp()
    {
        using var memory = new MemoryModel();

        await Assert.ThrowsAsync<HasherException>(() => DownloadAsync(memory, "model data"u8.ToArray(), []));
        Assert.Throws<KeyNotFoundException>(() => memory.GetModel(UnarchiverCopy.ModelName));
    }

    private static async Task DownloadAsync(MemoryModel memory, byte[] payload, byte[] expectedFile)
    {
        // Keep the archive hash valid in both tests to exercise the separate file integrity check.
        var archiveHash = Convert.ToBase64String(SHA512.HashData(payload));
        var fileHash = Convert.ToBase64String(SHA512.HashData(expectedFile));
        var manifest = Encoding.UTF8.GetBytes($"{UnarchiverCopy.ModelName}|{fileHash}");
        var model = new ProvisioningModel(
            new Uri("https://example.invalid/model.bin"),
            ProvisioningModel.ArchiveTypes.None,
            archiveHash,
            Convert.ToBase64String(SHA512.HashData(manifest)),
            payload.Length,
            payload.Length);

        using var client = new HttpClient(new ModelHandler(payload));
        await new ModelDownloader(client).DownloadModelAsync(
            model, new UnarchiverOptions(memory, model.MaxFileSize), Sha512Hasher.Instance,
            cancellationToken: TestContext.Current.CancellationToken);
    }

    private sealed class ModelHandler(byte[] payload) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            return Task.FromResult(new HttpResponseMessage { Content = new ByteArrayContent(payload) });
        }
    }
}

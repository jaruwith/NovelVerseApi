using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using NovelVerse.Application.Features.Media;
using NovelVerse.Infrastructure.Storage;

namespace NovelVerse.Api.Tests.Media;

public sealed class DeploymentMediaPersistenceTests
{
    [Fact]
    public async Task Mounted_filesystem_contract_survives_provider_replacement_and_supports_delete()
    {
        var root = Path.Combine(Path.GetTempPath(), $"novelverse-c3-media-{Guid.NewGuid():N}");
        try
        {
            var options = Options.Create(new MediaStorageOptions { LocalRoot = root });
            var firstRevision = new LocalMediaStorage(options, new StubEnvironment(root));
            var bytes = "representative-c3-media"u8.ToArray();
            await firstRevision.SaveAsync("2026/08/c3-persistence.bin", new MemoryStream(bytes), default);

            var replacementRevision = new LocalMediaStorage(options, new StubEnvironment(root));
            Assert.True(await replacementRevision.ExistsAsync("2026/08/c3-persistence.bin", default));
            await using (var stream = await replacementRevision.OpenReadAsync("2026/08/c3-persistence.bin", default))
            {
                using var copy = new MemoryStream();
                await stream.CopyToAsync(copy);
                Assert.Equal(bytes, copy.ToArray());
            }

            await replacementRevision.DeleteAsync("2026/08/c3-persistence.bin", default);
            Assert.False(await replacementRevision.ExistsAsync("2026/08/c3-persistence.bin", default));
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    private sealed class StubEnvironment(string root) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Production;
        public string ApplicationName { get; set; } = "NovelVerse.Api.Tests";
        public string ContentRootPath { get; set; } = root;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}

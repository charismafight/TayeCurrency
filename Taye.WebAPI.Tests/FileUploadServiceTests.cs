using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging.Abstractions;
using Taye.WebAPI.Services;
using Xunit;

namespace Taye.WebAPI.Tests;

public class FileUploadServiceTests : IDisposable
{
    private readonly string _webRoot;

    public FileUploadServiceTests()
    {
        _webRoot = Path.Combine(Path.GetTempPath(), "taye-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_webRoot);
    }

    public void Dispose()
    {
        if (Directory.Exists(_webRoot))
        {
            Directory.Delete(_webRoot, recursive: true);
        }
    }

    private FileUploadService CreateService() => new(new FakeWebHostEnvironment(_webRoot), NullLogger<FileUploadService>.Instance);

    private sealed class FakeWebHostEnvironment : IWebHostEnvironment
    {
        public FakeWebHostEnvironment(string webRoot)
        {
            WebRootPath = webRoot;
            WebRootFileProvider = new NullFileProvider();
        }

        public string ApplicationName { get; set; } = "Tests";
        public IFileProvider WebRootFileProvider { get; set; }
        public string WebRootPath { get; set; }
        public string EnvironmentName { get; set; } = "Development";
        public string ContentRootPath { get; set; } = "";
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    private sealed class FakeFormFile : IFormFile
    {
        private readonly byte[] _bytes;
        public FakeFormFile(string fileName, byte[] bytes)
        {
            FileName = fileName;
            _bytes = bytes;
        }
        public string ContentType => "application/octet-stream";
        public string ContentDisposition => "";
        public IHeaderDictionary Headers { get; } = new HeaderDictionary();
        public long Length => _bytes.Length;
        public string Name => "ImageFile";
        public string FileName { get; }
        public Stream OpenReadStream() => new MemoryStream(_bytes);
        public void CopyTo(Stream target) => target.Write(_bytes);
        public Task CopyToAsync(Stream target, CancellationToken cancellationToken = default)
        {
            target.Write(_bytes, 0, _bytes.Length);
            return Task.CompletedTask;
        }
    }

    [Fact]
    public async Task SaveImageAsync_RejectsFakeImageContent()
    {
        var service = CreateService();
        var file = new FakeFormFile("fake.jpg", System.Text.Encoding.UTF8.GetBytes("not an image"));

        await Assert.ThrowsAsync<InvalidOperationException>(() => service.SaveImageAsync(file, "star-images"));
    }

    [Fact]
    public async Task SaveImageAsync_AcceptsValidPng()
    {
        var service = CreateService();
        var bytes = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 0 };
        var file = new FakeFormFile("valid.png", bytes);

        var path = await service.SaveImageAsync(file, "star-images");

        Assert.NotNull(path);
        Assert.StartsWith("star-images/", path);
        Assert.True(File.Exists(Path.Combine(_webRoot, path!)));
    }

    [Fact]
    public void DeleteImage_DoesNotDeleteOutsideWebRoot()
    {
        var parent = Directory.GetParent(_webRoot)!.FullName;
        var outside = Path.Combine(parent, "outside-" + Guid.NewGuid().ToString("N") + ".jpg");
        File.WriteAllBytes(outside, new byte[] { 1 });
        try
        {
            var service = CreateService();

            service.DeleteImage("../" + Path.GetFileName(outside));

            Assert.True(File.Exists(outside));
        }
        finally
        {
            if (File.Exists(outside)) File.Delete(outside);
        }
    }
}

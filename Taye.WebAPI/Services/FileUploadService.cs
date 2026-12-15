namespace Taye.WebAPI.Services;

public interface IFileUploadService
{
    Task<string?> SaveImageAsync(IFormFile file, string subFolder = "images");
    void DeleteImage(string imagePath);
}

public class FileUploadService : IFileUploadService
{
    private readonly IWebHostEnvironment _environment;
    private readonly ILogger<FileUploadService> _logger;

    // 允许的图片格式：扩展名 + 文件头签名双重校验
    private static readonly Dictionary<string, byte[][]> AllowedSignatures = new(StringComparer.OrdinalIgnoreCase)
    {
        [".jpg"] = new[] { new byte[] { 0xFF, 0xD8, 0xFF } },
        [".jpeg"] = new[] { new byte[] { 0xFF, 0xD8, 0xFF } },
        [".png"] = new[] { new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A } },
        [".gif"] = new[] { new byte[] { 0x47, 0x49, 0x46, 0x38, 0x37, 0x61 }, new byte[] { 0x47, 0x49, 0x46, 0x38, 0x39, 0x61 } },
        [".bmp"] = new[] { new byte[] { 0x42, 0x4D } },
    };

    private const long MaxFileSize = 5 * 1024 * 1024; // 5MB

    public FileUploadService(IWebHostEnvironment environment, ILogger<FileUploadService> logger)
    {
        _environment = environment;
        _logger = logger;
    }

    public async Task<string?> SaveImageAsync(IFormFile file, string subFolder = "images")
    {
        if (file == null || file.Length == 0)
            return null;

        if (file.Length > MaxFileSize)
        {
            _logger.LogWarning("文件太大: {Size} bytes", file.Length);
            throw new InvalidOperationException($"文件大小不能超过 {MaxFileSize / 1024 / 1024}MB");
        }

        var extension = Path.GetExtension(Path.GetFileName(file.FileName)).ToLowerInvariant();
        if (!AllowedSignatures.ContainsKey(extension))
        {
            _logger.LogWarning("不支持的文件格式: {Extension}", extension);
            throw new InvalidOperationException($"不支持的文件格式，仅支持: {string.Join(", ", AllowedSignatures.Keys)}");
        }

        try
        {
            await using var source = file.OpenReadStream();
            if (!await HasValidSignatureAsync(source, extension))
            {
                _logger.LogWarning("文件内容与扩展名不匹配: {FileName}", file.FileName);
                throw new InvalidOperationException("文件内容不是有效的图片");
            }

            if (source.CanSeek)
            {
                source.Position = 0;
            }

            var webRoot = GetWebRootFullPath();
            var uploadPath = Path.GetFullPath(Path.Combine(webRoot, subFolder));
            if (!IsInsideRoot(uploadPath, webRoot) || string.Equals(uploadPath, webRoot, StringComparisonForPath))
            {
                throw new InvalidOperationException("非法的上传目录");
            }

            Directory.CreateDirectory(uploadPath);

            var fileName = $"{DateTime.UtcNow:yyyyMMddHHmmssfff}_{Guid.NewGuid():N}{extension}";
            var filePath = Path.Combine(uploadPath, fileName);
            var relativePath = $"{subFolder.Trim('/').Trim('\\').Replace('\\', '/')}/{fileName}";

            await using (var target = new FileStream(filePath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                await source.CopyToAsync(target);
            }

            _logger.LogInformation("图片保存成功: {Path}", relativePath);
            return relativePath;
        }
        catch (InvalidOperationException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "保存图片失败");
            throw;
        }
    }

    public void DeleteImage(string imagePath)
    {
        if (string.IsNullOrWhiteSpace(imagePath))
            return;

        try
        {
            var webRoot = GetWebRootFullPath();
            var fullPath = Path.GetFullPath(Path.Combine(webRoot, imagePath));
            if (!IsInsideRoot(fullPath, webRoot))
            {
                _logger.LogWarning("拒绝删除 wwwroot 之外的图片: {Path}", imagePath);
                return;
            }

            if (File.Exists(fullPath))
            {
                File.Delete(fullPath);
                _logger.LogInformation("图片删除成功: {Path}", imagePath);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "删除图片失败: {Path}", imagePath);
        }
    }

    private string GetWebRootFullPath()
        => Path.GetFullPath(_environment.WebRootPath ?? Path.Combine(AppContext.BaseDirectory, "wwwroot"));

    private static StringComparison StringComparisonForPath
        => OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    private static bool IsInsideRoot(string fullPath, string rootPath)
    {
        var normalizedRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(rootPath));
        var normalizedFull = Path.GetFullPath(fullPath);
        return normalizedFull.StartsWith(normalizedRoot + Path.DirectorySeparatorChar, StringComparisonForPath);
    }

    private static async Task<bool> HasValidSignatureAsync(Stream stream, string extension)
    {
        var header = new byte[8];
        var read = await stream.ReadAsync(header.AsMemory(0, header.Length));
        if (read == 0) return false;

        foreach (var signature in AllowedSignatures[extension])
        {
            if (read >= signature.Length && header.AsSpan(0, signature.Length).SequenceEqual(signature))
                return true;
        }

        return false;
    }
}

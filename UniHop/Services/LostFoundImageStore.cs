using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Hosting;

namespace UniHop.Services;

/// <summary>
/// Stores Lost & Found images privately outside wwwroot.
/// Only generated file keys are stored in the database.
/// </summary>
public sealed class LostFoundImageStore(IWebHostEnvironment environment)
{
    public const long MaxUploadBytes = 5L * 1024 * 1024;

    private string StorageDirectory =>
        Path.Combine(
            environment.ContentRootPath,
            "App_Data",
            "LostFoundImages");

    public async Task<string> SaveAsync(
        IFormFile file,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(file);

        if (file.Length <= 0)
        {
            throw new InvalidOperationException(
                "Please select an image to upload.");
        }

        if (file.Length > MaxUploadBytes)
        {
            throw new InvalidOperationException(
                "The image must not exceed 5 MB.");
        }

        Directory.CreateDirectory(StorageDirectory);

        // Read the file signature instead of trusting the file extension
        // or the Content-Type supplied by the browser.
        await using var input = file.OpenReadStream();

        byte[] header = new byte[12];
        int bytesRead = await input.ReadAsync(
            header.AsMemory(0, header.Length),
            cancellationToken);

        string extension = DetectExtension(header, bytesRead);

        if (extension.Length == 0)
        {
            throw new InvalidOperationException(
                "Only valid JPG, PNG and WebP images are allowed.");
        }

        // Rewind the uploaded stream before saving it.
        input.Position = 0;

        string key = Guid.NewGuid().ToString("N");
        string path = Path.Combine(
            StorageDirectory,
            key + extension);

        await using var output = new FileStream(
            path,
            FileMode.CreateNew,
            FileAccess.Write,
            FileShare.None,
            bufferSize: 81920,
            useAsync: true);

        await input.CopyToAsync(output, cancellationToken);

        return key;
    }

    public async Task<(byte[]? Data, string? ContentType)> GetAsync(
        string? key,
        CancellationToken cancellationToken = default)
    {
        if (!IsValidKey(key))
        {
            return (null, null);
        }

        string? path = FindImagePath(key!);

        if (path is null || !File.Exists(path))
        {
            return (null, null);
        }

        byte[] data = await File.ReadAllBytesAsync(
            path,
            cancellationToken);

        string contentType = Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".jpg" => "image/jpeg",
            ".png" => "image/png",
            ".webp" => "image/webp",
            _ => "application/octet-stream"
        };

        return (data, contentType);
    }

    public Task DeleteAsync(
        string? key,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (!IsValidKey(key))
        {
            return Task.CompletedTask;
        }

        string? path = FindImagePath(key!);

        if (path is not null && File.Exists(path))
        {
            File.Delete(path);
        }

        return Task.CompletedTask;
    }

    private string? FindImagePath(string key)
    {
        foreach (string extension in new[] { ".jpg", ".png", ".webp" })
        {
            string path = Path.Combine(
                StorageDirectory,
                key + extension);

            if (File.Exists(path))
            {
                return path;
            }
        }

        return null;
    }

    private static bool IsValidKey(string? key)
    {
        return !string.IsNullOrWhiteSpace(key)
            && key.Length == 32
            && key.All(Uri.IsHexDigit);
    }

    private static string DetectExtension(
        byte[] header,
        int length)
    {
        // JPEG signature: FF D8 FF
        if (length >= 3
            && header[0] == 0xFF
            && header[1] == 0xD8
            && header[2] == 0xFF)
        {
            return ".jpg";
        }

        // PNG signature.
        if (length >= 8
            && header[0] == 0x89
            && header[1] == 0x50
            && header[2] == 0x4E
            && header[3] == 0x47
            && header[4] == 0x0D
            && header[5] == 0x0A
            && header[6] == 0x1A
            && header[7] == 0x0A)
        {
            return ".png";
        }

        // WebP signature: RIFF....WEBP
        if (length >= 12
            && header[0] == 0x52
            && header[1] == 0x49
            && header[2] == 0x46
            && header[3] == 0x46
            && header[8] == 0x57
            && header[9] == 0x45
            && header[10] == 0x42
            && header[11] == 0x50)
        {
            return ".webp";
        }

        return "";
    }
}
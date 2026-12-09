using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;

namespace UniHop.Services;

/// <summary>
/// Stores Lost & Found images privately outside wwwroot.
/// Only a generated image key is stored in the database.
/// </summary>
public sealed class LostFoundImageStore(IWebHostEnvironment environment)
{
    public const long MaxUploadBytes = 5L * 1024 * 1024;

    private static readonly string[] AllowedExtensions =
    [
        ".jpg",
        ".png",
        ".webp"
    ];

    private string StorageDirectory => Path.Combine(
        environment.ContentRootPath,
        "App_Data",
        "LostFoundImages");

    /// <summary>
    /// Validates and saves an uploaded image. The returned key does not
    /// contain a file extension or user-controlled path information.
    /// </summary>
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

        cancellationToken.ThrowIfCancellationRequested();

        await using Stream input = file.OpenReadStream();

        if (!input.CanRead)
        {
            throw new InvalidOperationException(
                "The selected image could not be read.");
        }

        if (!input.CanSeek)
        {
            throw new InvalidOperationException(
                "The uploaded image stream cannot be processed.");
        }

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

        // Do not trust the browser-provided extension or Content-Type.
        input.Position = 0;

        string directory = StorageDirectory;
        Directory.CreateDirectory(directory);

        string key = Guid.NewGuid().ToString("N");
        string finalPath = Path.Combine(directory, key + extension);
        string temporaryPath = Path.Combine(
            directory,
            key + ".uploading");

        try
        {
            await using (var output = new FileStream(
                temporaryPath,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                bufferSize: 81920,
                options: FileOptions.Asynchronous | FileOptions.SequentialScan))
            {
                await input.CopyToAsync(output, cancellationToken);
                await output.FlushAsync(cancellationToken);
            }

            cancellationToken.ThrowIfCancellationRequested();

            // Re-check the actual saved length rather than relying only on
            // the length reported by the uploaded IFormFile.
            var savedInfo = new FileInfo(temporaryPath);

            if (savedInfo.Length <= 0 || savedInfo.Length > MaxUploadBytes)
            {
                throw new InvalidOperationException(
                    "The image must be greater than 0 bytes and must not exceed 5 MB.");
            }

            // Ensure the uploaded file did not change between the initial
            // signature check and the completed copy.
            await using (var verification = new FileStream(
                temporaryPath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read,
                bufferSize: 4096,
                options: FileOptions.Asynchronous | FileOptions.SequentialScan))
            {
                byte[] savedHeader = new byte[12];
                int savedHeaderLength = await verification.ReadAsync(
                    savedHeader.AsMemory(0, savedHeader.Length),
                    cancellationToken);

                if (!string.Equals(
                    DetectExtension(savedHeader, savedHeaderLength),
                    extension,
                    StringComparison.Ordinal))
                {
                    throw new InvalidOperationException(
                        "The uploaded image file is invalid or has changed during upload.");
                }
            }

            File.Move(temporaryPath, finalPath);
            return key;
        }
        catch
        {
            TryDeleteFile(temporaryPath);
            TryDeleteFile(finalPath);
            throw;
        }
    }

    /// <summary>
    /// Retrieves an image using its generated key.
    /// Returns null data when the key or file is unavailable.
    /// </summary>
    public async Task<(byte[]? Data, string? ContentType)> GetAsync(
        string? key,
        CancellationToken cancellationToken = default)
    {
        if (!IsValidKey(key))
        {
            return (null, null);
        }

        string? path = FindImagePath(key!);

        if (path is null)
        {
            return (null, null);
        }

        var info = new FileInfo(path);

        if (!info.Exists || info.Length <= 0 || info.Length > MaxUploadBytes)
        {
            return (null, null);
        }

        byte[] data = await File.ReadAllBytesAsync(
            path,
            cancellationToken);

        if (data.Length == 0 || data.LongLength > MaxUploadBytes)
        {
            return (null, null);
        }

        string extension = Path.GetExtension(path).ToLowerInvariant();
        string contentType = extension switch
        {
            ".jpg" => "image/jpeg",
            ".png" => "image/png",
            ".webp" => "image/webp",
            _ => "application/octet-stream"
        };

        return (data, contentType);
    }

    /// <summary>
    /// Deletes an image by its generated key. Invalid keys are ignored.
    /// </summary>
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

        if (path is not null)
        {
            cancellationToken.ThrowIfCancellationRequested();
            File.Delete(path);
        }

        return Task.CompletedTask;
    }

    private string? FindImagePath(string key)
    {
        if (!IsValidKey(key))
        {
            return null;
        }

        string directory = StorageDirectory;

        foreach (string extension in AllowedExtensions)
        {
            string path = Path.Combine(directory, key + extension);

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

    private static string DetectExtension(byte[] header, int length)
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

        return string.Empty;
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // Preserve the original upload exception. A leftover temporary
            // file is harmless and can be cleaned up separately.
        }
    }
}
using System.Security.Cryptography;

namespace UniHop.Services;

/// <summary>Private student ID card storage, never served by UseStaticFiles.</summary>
public sealed class StudentIdImageStore(IWebHostEnvironment environment)
{
    public const long MaxUploadBytes = 5L * 1024 * 1024;
    private string StorageDirectory => Path.Combine(environment.ContentRootPath, "App_Data", "StudentIdDocuments");

    public async Task<(byte[]? Data, string? Extension, string? ContentType, string? Error)> ValidateAsync(IFormFile? upload)
    {
        if (upload is null || upload.Length == 0)
            return (null, null, null, "Please upload a clear picture of your student ID card.");
        if (upload.Length > MaxUploadBytes)
            return (null, null, null, "Student ID picture must be 5 MB or smaller.");
        string extension = Path.GetExtension(upload.FileName).ToLowerInvariant();
        if (extension is not (".jpg" or ".jpeg" or ".png" or ".webp"))
            return (null, null, null, "Only JPG, PNG and WebP student ID pictures are accepted.");

        try
        {
            await using var input = upload.OpenReadStream();
            using var mem = new MemoryStream();
            await input.CopyToAsync(mem);
            var data = mem.ToArray();
            if (data.Length == 0 || data.Length > MaxUploadBytes)
                return (null, null, null, "Student ID picture must be between 1 byte and 5 MB.");

            bool jpeg = data.Length >= 4 && data[0] == 0xFF && data[1] == 0xD8 && data[2] == 0xFF;
            bool png = data.Length >= 8 && data.AsSpan(0, 8).SequenceEqual(new byte[] {137,80,78,71,13,10,26,10});
            bool webp = data.Length >= 12 && data.AsSpan(0, 4).SequenceEqual("RIFF"u8) && data.AsSpan(8, 4).SequenceEqual("WEBP"u8);
            if (((extension is ".jpg" or ".jpeg") && jpeg)) return (data, ".jpg", "image/jpeg", null);
            if (extension == ".png" && png) return (data, ".png", "image/png", null);
            if (extension == ".webp" && webp) return (data, ".webp", "image/webp", null);
            return (null, null, null, "The selected file does not contain a valid image of the selected type.");
        }
        catch (IOException)
        {
            return (null, null, null, "The student ID picture could not be read. Please try a different image.");
        }
    }

    public async Task<string> SaveAsync(byte[] data, string extension)
    {
        Directory.CreateDirectory(StorageDirectory);
        // Never use the original user filename as a storage location.
        string generatedKey = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant() + extension;
        string path = Path.Combine(StorageDirectory, generatedKey);
        await using var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true);
        await output.WriteAsync(data);
        return generatedKey;
    }

    public bool TryGetFile(string generatedKey, out string path)
    {
        path = "";
        if (string.IsNullOrEmpty(generatedKey) ||
            !System.Text.RegularExpressions.Regex.IsMatch(generatedKey, @"^[a-f0-9]{32}\.(?:jpg|png|webp)$")) return false;
        path = Path.Combine(StorageDirectory, generatedKey);
        return System.IO.File.Exists(path);
    }

    public void DeleteIfExists(string generatedKey)
    {
        if (TryGetFile(generatedKey, out var path)) System.IO.File.Delete(path);
    }
}

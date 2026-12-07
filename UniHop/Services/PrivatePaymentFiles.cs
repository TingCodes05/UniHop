using System.Text.Json;
using System.Text.RegularExpressions;

namespace UniHop.Services;

public sealed class DriverPayoutInfo
{
    public string BankName { get; set; } = "";
    public string AccountName { get; set; } = "";
    public string AccountNumber { get; set; } = "";
    public string QrFile { get; set; } = "";
}

public sealed class PrivatePaymentFiles(IWebHostEnvironment env)
{
    private string Root => Directory.CreateDirectory(Path.Combine(env.ContentRootPath, "App_Data", "ChinPayments")).FullName;
    private string PreviousRoot => Path.Combine(env.ContentRootPath, "App_Data", "Payments");

    private static string? ReadText(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            using var reader = new StreamReader(stream);
            return reader.ReadToEnd();
        }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
    }

    private static void WriteText(string path, string text)
    {
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temp, text);
            File.Move(temp, path, overwrite: true);
        }
        catch { File.Delete(temp); throw; }
    }

    private static DriverPayoutInfo? ReadProfile(string directory, int driverId)
    {
        var json = ReadText(Path.Combine(directory, $"driver-{driverId}.json"));
        if (json == null) return null;
        try { return JsonSerializer.Deserialize<DriverPayoutInfo>(json); }
        catch (JsonException) { return null; }
    }

    public DriverPayoutInfo GetDriver(int driverId)
    {
        var root = Root;
        var info = ReadProfile(root, driverId) ?? ReadProfile(PreviousRoot, driverId) ?? new DriverPayoutInfo();
        // Existing installations keep their original QR until the owner explicitly replaces it.
        var key = ReadText(Path.Combine(root, $"driver-{driverId}.qr-ref")) ?? info.QrFile;
        info.QrFile = FindImage(key) != null ? key : "";
        return info;
    }

    public void SaveDriver(int driverId, DriverPayoutInfo info) =>
        WriteText(Path.Combine(Root, $"driver-{driverId}.json"), JsonSerializer.Serialize(info));

    public async Task SaveDriverQrAsync(int driverId, IFormFile image)
    {
        var key = await SaveImage(image);
        try
        {
            // Bank details and QR updates have distinct destinations. A simultaneous bank edit
            // cannot replace a newly saved QR with the previous image.
            WriteText(Path.Combine(Root, $"driver-{driverId}.qr-ref"), key);
        }
        catch { File.Delete(Path.Combine(Root, key)); throw; }
    }

    public (byte[], string)? GetPlatformQr() => ReadImage(ReadText(Path.Combine(Root, "platform.qr-ref")));

    public async Task SavePlatformQrAsync(IFormFile image)
    {
        var key = await SaveImage(image);
        try { WriteText(Path.Combine(Root, "platform.qr-ref"), key); }
        catch { File.Delete(Path.Combine(Root, key)); throw; }
    }

    public async Task<string> SaveImage(IFormFile file)
    {
        const int limit = 3 * 1024 * 1024;
        if (file.Length <= 0 || file.Length > limit)
            throw new InvalidOperationException("Choose a PNG, JPG or WebP image up to 3 MB.");
        await using var source = file.OpenReadStream();
        using var data = new MemoryStream((int)file.Length);
        await source.CopyToAsync(data);
        var bytes = data.ToArray();
        if (bytes.Length > limit) throw new InvalidOperationException("The image is larger than 3 MB.");
        var extension = bytes.AsSpan().StartsWith(new byte[] {137,80,78,71,13,10,26,10}) ? ".png"
            : bytes.AsSpan().StartsWith(new byte[] {255,216,255}) ? ".jpg"
            : bytes.Length >= 12 && bytes.AsSpan(0, 4).SequenceEqual("RIFF"u8) &&
              bytes.AsSpan(8, 4).SequenceEqual("WEBP"u8) ? ".webp" : null;
        if (extension is null) throw new InvalidOperationException("Choose a valid PNG, JPG or WebP image.");

        var key = Guid.NewGuid().ToString("N") + extension;
        var path = Path.Combine(Root, key);
        try { await File.WriteAllBytesAsync(path, bytes); }
        catch { File.Delete(path); throw; }
        return key;
    }

    private static bool IsImageKey(string? key) =>
        key != null && Regex.IsMatch(key, @"\A[a-f0-9]{32}\.(png|jpg|webp)\z");

    private string? FindImage(string? key)
    {
        if (!IsImageKey(key)) return null;
        var path = Path.Combine(Root, key!);
        if (File.Exists(path)) return path;
        path = Path.Combine(PreviousRoot, key!);
        return File.Exists(path) ? path : null;
    }

    public (byte[], string)? ReadImage(string? key)
    {
        var path = FindImage(key);
        if (path == null) return null;
        var type = Path.GetExtension(path) switch { ".png" => "image/png", ".webp" => "image/webp", _ => "image/jpeg" };
        return (File.ReadAllBytes(path), type);
    }
}

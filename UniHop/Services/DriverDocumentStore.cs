using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace UniHop.Services;

/// <summary>Private upload store for Driver verification evidence. Never expose under wwwroot.</summary>
public sealed class DriverDocumentStore(IWebHostEnvironment environment)
{
    public const long MaxFileBytes = 5L * 1024 * 1024;
    private string DirectoryPath => Path.Combine(environment.ContentRootPath, "App_Data", "DriverDocuments");
    public async Task<(byte[]? Bytes, string? Extension, string? Mime, string? Error)> ValidateAsync(IFormFile? file, bool imageOnly)
    {
        if (file is null || file.Length == 0) return (null,null,null,"Please upload every required driver document.");
        if (file.Length > MaxFileBytes) return (null,null,null,"Each driver document must be 5 MB or smaller.");
        string ext=Path.GetExtension(file.FileName).ToLowerInvariant();
        if (ext is not (".jpg" or ".jpeg" or ".png" or ".webp" or ".pdf") || (imageOnly && ext==".pdf"))
            return (null,null,null,imageOnly?"Car photo must be JPG, PNG or WebP.":"Documents must be JPG, PNG, WebP or PDF.");
        try
        {
            await using var s=file.OpenReadStream();
            using var m=new MemoryStream();
            await s.CopyToAsync(m);
            byte[] bytes=m.ToArray();
            if (bytes.Length is 0 || bytes.Length>MaxFileBytes) return (null,null,null,"The upload is empty or exceeds 5 MB.");
            bool jpg=bytes.Length>=3 && bytes[0]==255 && bytes[1]==216 && bytes[2]==255;
            bool png=bytes.Length>=8 && bytes.AsSpan(0,8).SequenceEqual(new byte[]{137,80,78,71,13,10,26,10});
            bool webp=bytes.Length>=12 && bytes.AsSpan(0,4).SequenceEqual("RIFF"u8) && bytes.AsSpan(8,4).SequenceEqual("WEBP"u8);
            bool pdf=bytes.Length>=5 && bytes.AsSpan(0,5).SequenceEqual("%PDF-"u8);
            if ((ext is ".jpg" or ".jpeg") && jpg) return (bytes,".jpg","image/jpeg",null);
            if (ext==".png" && png) return (bytes,".png","image/png",null);
            if (ext==".webp" && webp) return (bytes,".webp","image/webp",null);
            if (ext==".pdf" && !imageOnly && pdf) return (bytes,".pdf","application/pdf",null);
            return (null,null,null,"File content does not match the selected JPG, PNG, WebP or PDF format.");
        }
        catch (IOException) { return (null,null,null,"Unable to read the selected document."); }
    }
    public async Task<string> SaveAsync(byte[] bytes,string extension)
    {
        Directory.CreateDirectory(DirectoryPath);
        var key=Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant()+extension;
        await using var stream=new FileStream(Path.Combine(DirectoryPath,key),FileMode.CreateNew,FileAccess.Write,FileShare.None,81920,true);
        await stream.WriteAsync(bytes);
        return key;
    }
    public bool TryGetFile(string key,out string path)
    {
        path="";
        if (!Regex.IsMatch(key??"",@"^[0-9a-f]{32}\.(?:jpg|png|webp|pdf)$")) return false;
        path=Path.Combine(DirectoryPath,key!);return File.Exists(path);
    }
    public void DeleteIfExists(string key)
    {
        if (TryGetFile(key,out string file)) File.Delete(file);
    }
}

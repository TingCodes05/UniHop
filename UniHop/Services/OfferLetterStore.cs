using System.Security.Cryptography;
namespace UniHop.Services;
public sealed class OfferLetterStore(IWebHostEnvironment environment)
{
    private string Folder=>Path.Combine(environment.ContentRootPath,"App_Data","OfferLetters");
    public async Task<(byte[]? Bytes,string? Ext,string? Mime,string? Error)> ValidateAsync(IFormFile? file)
    {
        if(file==null || file.Length==0)return(null,null,null,"Upload your university student offer letter.");
        if(file.Length>5*1024*1024)return(null,null,null,"Offer letter must be 5 MB or smaller.");
        var ext=Path.GetExtension(file.FileName).ToLowerInvariant();
        if(ext is not (".pdf" or ".jpg" or ".jpeg" or ".png"))return(null,null,null,"Offer letter must be PDF, JPG or PNG.");
        await using var stream=file.OpenReadStream();using var mem=new MemoryStream();await stream.CopyToAsync(mem);var bytes=mem.ToArray();
        bool pdf=bytes.Length>=5 && bytes.AsSpan(0,5).SequenceEqual("%PDF-"u8);
        bool jpg=bytes.Length>=3 && bytes[0]==255 && bytes[1]==216 && bytes[2]==255;
        bool png=bytes.Length>=8 && bytes.AsSpan(0,8).SequenceEqual(new byte[]{137,80,78,71,13,10,26,10});
        if(ext==".pdf" && pdf)return(bytes,".pdf","application/pdf",null);
        if(ext is ".jpg" or ".jpeg" && jpg)return(bytes,".jpg","image/jpeg",null);
        if(ext==".png" && png)return(bytes,".png","image/png",null);
        return(null,null,null,"The offer letter file type is invalid.");
    }
    public async Task<string> SaveAsync(byte[] bytes,string ext)
    {
        Directory.CreateDirectory(Folder);var key=Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant()+ext;
        await File.WriteAllBytesAsync(Path.Combine(Folder,key),bytes);return key;
    }
    public bool TryGetFile(string key,out string path)
    {
        path="";
        if(!System.Text.RegularExpressions.Regex.IsMatch(key??"",@"^[a-f0-9]{32}\.(pdf|jpg|png)$"))return false;
        path=Path.Combine(Folder,key);return File.Exists(path);
    }
    public void Delete(string key)
    {
        if(!System.Text.RegularExpressions.Regex.IsMatch(key,@"^[a-f0-9]{32}\.(pdf|jpg|png)$"))return;
        var file=Path.Combine(Folder,key);if(File.Exists(file))File.Delete(file);
    }
}

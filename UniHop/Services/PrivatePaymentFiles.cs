using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Hosting;

namespace UniHop.Services;

public sealed class DriverPayoutInfo
{
    public string BankName {get;set;}="";
    public string AccountName {get;set;}="";
    public string AccountNumber {get;set;}="";
    public string QrFile {get;set;}="";
}

// Files are stored in App_Data, not in publicly served wwwroot.
public sealed class PrivatePaymentFiles(IWebHostEnvironment env)
{
    private string Root {get {var p=Path.Combine(env.ContentRootPath,"App_Data","ChinPayments");Directory.CreateDirectory(p);return p;}}
    public DriverPayoutInfo GetDriver(int driverId)
    {
        var path=Path.Combine(Root,$"driver-{driverId}.json");
        try{return File.Exists(path)?JsonSerializer.Deserialize<DriverPayoutInfo>(File.ReadAllText(path))??new():new();}
        catch{return new();}
    }
    public void SaveDriver(int driverId, DriverPayoutInfo info)
    {
        File.WriteAllText(Path.Combine(Root,$"driver-{driverId}.json"),JsonSerializer.Serialize(info));
    }
    public async Task<string> SaveImage(IFormFile file)
    {
        if(file.Length==0 || file.Length>3*1024*1024)throw new InvalidOperationException("Image must be 1 byte to 3 MB.");
        if(file.ContentType is not ("image/png" or "image/jpeg" or "image/webp"))throw new InvalidOperationException("Use a PNG, JPEG or WebP image.");
        string ext=file.ContentType=="image/png"?".png":file.ContentType=="image/webp"?".webp":".jpg";
        var key=Guid.NewGuid().ToString("N")+ext;
        using(var source=file.OpenReadStream())using(var target=new FileStream(Path.Combine(Root,key),FileMode.CreateNew))await source.CopyToAsync(target);
        // Confirm signature, do not trust the extension/content type alone.
        byte[] signature=new byte[12];using(var s=File.OpenRead(Path.Combine(Root,key)))_ = s.Read(signature,0,signature.Length);
        bool valid=ext==".png" && signature.Take(8).SequenceEqual(new byte[]{137,80,78,71,13,10,26,10}) ||
                   ext==".jpg" && signature[0]==0xff && signature[1]==0xd8 && signature[2]==0xff ||
                   ext==".webp" && System.Text.Encoding.ASCII.GetString(signature,0,4)=="RIFF" && System.Text.Encoding.ASCII.GetString(signature,8,4)=="WEBP";
        if(!valid){File.Delete(Path.Combine(Root,key));throw new InvalidOperationException("Invalid image format.");}
        return key;
    }
    public (byte[],string)? ReadImage(string? key)
    {
        if(string.IsNullOrWhiteSpace(key)||key!=Path.GetFileName(key)||!System.Text.RegularExpressions.Regex.IsMatch(key,@"^[a-f0-9]{32}\.(png|jpg|webp)$"))return null;
        var path=Path.Combine(Root,key);if(!File.Exists(path))return null;
        return (File.ReadAllBytes(path),key.EndsWith(".png")?"image/png":key.EndsWith(".webp")?"image/webp":"image/jpeg");
    }
}

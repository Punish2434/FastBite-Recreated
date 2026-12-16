using FastBite.Data;
using Microsoft.EntityFrameworkCore;
using System.Text.RegularExpressions;

namespace FastBite.Services;
public class ImageService(IWebHostEnvironment environment, ApplicationDbContext db, ILogger<ImageService> logger) {
    public async Task RemoveIfUnusedAsync(string? url) {
        if(url==null || !Regex.IsMatch(url,@"\A/uploads/[a-f0-9]{32}\.(png|jpg)\z")) return;
        if(await db.Restaurants.AnyAsync(x=>x.ImageUrl==url) ||
           await db.MenuItems.AnyAsync(x=>x.ImageUrl==url)) return;
        try {
            File.Delete(Path.Combine(environment.WebRootPath,"uploads",Path.GetFileName(url)));
        } catch(Exception e) when(e is IOException or UnauthorizedAccessException) {
            logger.LogWarning(e,"Could not remove unused image {Url}",url);
        }
    }

    public static async Task<byte[]?> ReadImage(IFormFile? image) {
        if(image==null||image.Length==0) return null;
        if(image.Length>2*1024*1024) throw new InvalidOperationException("Image must be smaller than 2 MB.");
        await using var source=image.OpenReadStream();
        var bytes=new byte[(int)image.Length];
        await source.ReadExactlyAsync(bytes);
        _=Extension(bytes);
        return bytes;
    }
    public static string Extension(byte[] header) {
        var count=header.Length;
        string extension;
        if(count>=8&&header.AsSpan(0,8).SequenceEqual(new byte[]{137,80,78,71,13,10,26,10})) extension=".png";
        else if(count>=3&&header[0]==255&&header[1]==216&&header[2]==255) extension=".jpg";
        else throw new InvalidOperationException("Upload a PNG or JPEG image.");
        return extension;
    }
    public async Task<string?> Save(IFormFile? image) {
        var bytes=await ReadImage(image);
        if(bytes==null) return null;
        var extension=Extension(bytes);
        var directory=Path.Combine(environment.WebRootPath,"uploads");Directory.CreateDirectory(directory);
        var name=Guid.NewGuid().ToString("N")+extension;
        await using var destination=File.Create(Path.Combine(directory,name));
        await destination.WriteAsync(bytes);
        return "/uploads/"+name;
    }
}

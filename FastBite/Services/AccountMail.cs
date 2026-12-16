using System.Net;
using System.Net.Mail;
using FastBite.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.WebUtilities;

namespace FastBite.Services;

public class AccountMail(UserManager<ApplicationUser> users, IConfiguration config,
    IWebHostEnvironment env, ILogger<AccountMail> log)
{
    public async Task<bool> SendAsync(ApplicationUser user, bool reset=false, string? newEmail=null)
    {
        var token = newEmail!=null ? await users.GenerateChangeEmailTokenAsync(user,newEmail)
                          : reset ? await users.GeneratePasswordResetTokenAsync(user)
                          : await users.GenerateEmailConfirmationTokenAsync(user);
        var action = newEmail!=null ? "ConfirmEmailChange" : reset ? "ResetPassword" : "ConfirmEmail";
        var subject = newEmail!=null ? "Confirm your new FastBite email" : reset ? "Reset your FastBite password" : "Confirm your FastBite email";
        var origin = config["Mail:PublicUrl"] ?? (env.IsDevelopment() ? "http://localhost:5080" : null);
        if (!Uri.TryCreate(origin, UriKind.Absolute, out var url) ||
            (url.Scheme != "https" && !(env.IsDevelopment() && url.IsLoopback && url.Scheme=="http")))
        {
            log.LogError("Configure Mail:PublicUrl with the public HTTPS origin.");
            return false;
        }
        var link = QueryHelpers.AddQueryString($"{url.GetLeftPart(UriPartial.Authority)}/Identity/Account/{action}",
            new Dictionary<string,string?> { ["userId"]=user.Id, ["code"]=token, ["newEmail"]=newEmail });
        try
        {
            using var client = new SmtpClient();
            var host = config["Mail:Host"];
            if (string.IsNullOrWhiteSpace(host))
            {
                if (!env.IsDevelopment()) { log.LogError("Configure Mail:Host."); return false; }
                var folder=config["Mail:PickupDirectory"] ?? Path.Combine(env.ContentRootPath,"App_Data","Mail");
                Directory.CreateDirectory(folder);
                client.DeliveryMethod=SmtpDeliveryMethod.SpecifiedPickupDirectory;
                client.PickupDirectoryLocation=folder;
            }
            else
            {
                client.Host=host;
                client.Port=config.GetValue("Mail:Port",587);
                client.EnableSsl=!(env.IsDevelopment() && host=="127.0.0.1");
                if(config["Mail:Username"] is string username)
                    client.Credentials=new NetworkCredential(username,config["Mail:Password"]);
            }
            using var message = new MailMessage(config["Mail:From"]??"noreply@fastbite.local",newEmail??user.Email!,
                subject,$"{subject} within one hour:\n{link}\n\nIf you did not request this, ignore this message.");
            using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(15));
            await client.SendMailAsync(message,timeout.Token);
            return true;
        }
        catch(Exception e) when (e is SmtpException or FormatException or OperationCanceledException or IOException or InvalidOperationException or ArgumentException)
        {
            log.LogWarning("Account email failed ({Kind}).",e.GetType().Name);
            return false;
        }
    }
}

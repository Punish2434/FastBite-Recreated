using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;

namespace FastBite.Services;

public static class ExternalLogin
{
    public const string Provider="GitHub";

    public static void AddExternalLogin(this WebApplicationBuilder builder)
    {
        var settings=builder.Configuration.GetSection("GitHub");
        if(string.IsNullOrWhiteSpace(settings["ClientId"]) || string.IsNullOrWhiteSpace(settings["ClientSecret"])) return;
        var local=builder.Environment.IsDevelopment() &&
            Uri.TryCreate(settings["LocalProvider"],UriKind.Absolute,out var uri) &&
            uri.Scheme=="http" && uri.Host=="127.0.0.1" ? uri.GetLeftPart(UriPartial.Authority) : null;

        builder.Services.AddAuthentication().AddOAuth(Provider,Provider,o=>{
            o.SignInScheme=IdentityConstants.ExternalScheme;
            o.ClientId=settings["ClientId"]!;
            o.ClientSecret=settings["ClientSecret"]!;
            o.CallbackPath="/signin-github";
            o.AuthorizationEndpoint=(local??"https://github.com")+"/login/oauth/authorize";
            o.TokenEndpoint=(local??"https://github.com")+"/login/oauth/access_token";
            o.UserInformationEndpoint=(local??"https://api.github.com")+"/user";
            o.UsePkce=true;
            o.Events.OnCreatingTicket=async ctx=>{
                using var request=new HttpRequestMessage(HttpMethod.Get,o.UserInformationEndpoint);
                request.Headers.Authorization=new AuthenticationHeaderValue("Bearer",ctx.AccessToken);
                request.Headers.UserAgent.ParseAdd("FastBite/1.0");
                using var response=await ctx.Backchannel.SendAsync(request,ctx.HttpContext.RequestAborted);
                response.EnsureSuccessStatusCode();
                using var profile=JsonDocument.Parse(await response.Content.ReadAsStringAsync());
                var id=profile.RootElement.GetProperty("id").GetInt64();
                ctx.Identity!.AddClaim(new Claim(ClaimTypes.NameIdentifier,id.ToString(System.Globalization.CultureInfo.InvariantCulture)));
            };
            o.Events.OnRemoteFailure=ctx=>{
                ctx.HandleResponse();
                ctx.Response.Redirect("/Identity/Account/ExternalFailure");
                return Task.CompletedTask;
            };
        });
    }
}

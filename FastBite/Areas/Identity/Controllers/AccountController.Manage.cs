using FastBite.Data;
using Microsoft.AspNetCore.Identity;
using FastBite.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace FastBite.Areas.Identity.Controllers;

public partial class AccountController
{
    // Map the previous Razor Pages field names to existing validated actions.
    [Authorize, HttpPost("/Identity/Account/Manage/{page}")]
    [ResponseCache(NoStore=true, Location=ResponseCacheLocation.None)]
    public async Task<IActionResult> ManagePost([FromRoute]string page, [FromQuery]string? handler,
        [FromServices] ApplicationDbContext db,[FromServices] IUserStore<ApplicationUser> store)
    {
        if(!Request.HasFormContentType) return BadRequest();
        var form=await Request.ReadFormAsync();
        string Field(string name)=>form["Input."+name].FirstOrDefault()??form[name].FirstOrDefault()??"";
        var password=Field("CurrentPassword");
        if(password=="") password=Field("Password");
        var action=handler?.ToLowerInvariant();
        switch(page.ToLowerInvariant()) {
            case "index":
                var user=await users.GetUserAsync(User);
                if(user==null) return Challenge();
                var profile=new ProfileInput {Name=user.Name,Address=user.Address,PhoneNumber=Field("PhoneNumber")};
                TryValidateModel(profile);
                return await EditProfile(profile);
            case "email" when action=="sendverificationemail":
                return await ResendConfirmation();
            case "email":
                var email=new ChangeEmailInput {Email=Field("NewEmail"),CurrentPassword=password};
                TryValidateModel(email);
                return await ChangeEmail(email);
            case "changepassword":
                var change=new ChangePasswordInput {CurrentPassword=Field("OldPassword"),
                    NewPassword=Field("NewPassword"),ConfirmPassword=Field("ConfirmPassword")};
                TryValidateModel(change);
                return await ChangePassword(change);
            case "setpassword":
                var setup=new NewPasswordInput {NewPassword=Field("NewPassword"),ConfirmPassword=Field("ConfirmPassword")};
                TryValidateModel(setup);
                return await SetPassword(setup);
            case "downloadpersonaldata": return await DownloadPersonalData(password,db);
            case "deletepersonaldata": return await DeletePersonalData(password,Field("Confirmation"),db,Field("closeRestaurants")=="true");
            case "twofactorauthentication" when action is null or "forgetbrowser": return await ForgetBrowser();
            case "enableauthenticator" when Field("Code")!="": return await EnableAuthenticator(Field("Code"),db,store);
            case "enableauthenticator" when password!="": return await SetupAuthenticator(password);
            case "generaterecoverycodes" when password!="": return await GenerateRecoveryCodes(password);
            case "disable2fa" when password!="": return await Disable2fa(password);
            case "resetauthenticator" when password!="": return await ResetAuthenticator(password);
            case "externallogins" when password!="" && action=="linklogin" && Field("Provider")=="GitHub":
                return await LinkGitHub(password);
            case "externallogins" when password!="" && action=="removelogin" && Field("LoginProvider")=="GitHub":
                return await UnlinkGitHub(password);
            default: return ManagePage(page);
        }
    }
}

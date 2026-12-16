using FastBite.Models;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace FastBite.Areas.Identity.Controllers;

public partial class AccountController
{
    [Authorize,HttpGet]
    public async Task<IActionResult> EditProfile()
    {
        var user=await users.GetUserAsync(User);
        if(user==null) return Challenge();
        return View(new ProfileInput {Name=user.Name,Address=user.Address,PhoneNumber=user.PhoneNumber??""});
    }

    [Authorize,HttpPost]
    public async Task<IActionResult> EditProfile(ProfileInput input)
    {
        if(!ModelState.IsValid) return View(nameof(EditProfile),input);
        var user=await users.GetUserAsync(User);
        if(user==null) return Challenge();
        user.Name=input.Name.Trim();
        user.Address=input.Address.Trim();
        var phone=input.PhoneNumber.Trim();
        if(user.PhoneNumber!=phone) {
            user.PhoneNumber=phone;
            user.PhoneNumberConfirmed=false;
        }
        var result=await users.UpdateAsync(user);
        if(!result.Succeeded) {
            foreach(var error in result.Errors) ModelState.AddModelError("",error.Description);
            return View(nameof(EditProfile),input);
        }
        TempData["Success"]="Profile updated.";
        return RedirectToAction(nameof(Manage));
    }

    [Authorize,HttpGet]
    public IActionResult ChangePassword()=>View();

    [Authorize,HttpPost]
    public async Task<IActionResult> ChangePassword(ChangePasswordInput input)
    {
        if(!ModelState.IsValid) return View(nameof(ChangePassword),input);
        var user=await users.GetUserAsync(User);
        if(user==null) return Challenge();
        var result=await users.ChangePasswordAsync(user,input.CurrentPassword,input.NewPassword);
        if(!result.Succeeded) {
            foreach(var error in result.Errors) ModelState.AddModelError("",error.Description);
            return View(nameof(ChangePassword),input);
        }
        await signIn.RefreshSignInAsync(user);
        TempData["Success"]="Password changed.";
        return RedirectToAction(nameof(Manage));
    }

    [Authorize,HttpPost]
    public async Task<IActionResult> ResendConfirmation()
    {
        var user=await users.GetUserAsync(User);
        if(user==null) return Challenge();
        if(!user.EmailConfirmed) {
            if(await mail.SendAsync(user)) TempData["Success"]="Confirmation email sent.";
            else TempData["Error"]="Could not send confirmation. Please try later.";
        }
        return RedirectToAction(nameof(Manage));
    }

    // Legacy Razor Pages wrapped the Identity Base64 token in Base64Url.
    // Decode only that exact representation. Identity still verifies purpose, user and expiry.
    private static string? UnwrapToken(string? code)
    {
        if(string.IsNullOrEmpty(code) || code.Length>8192) return null;
        try {
            var bytes=WebEncoders.Base64UrlDecode(code);
            if(bytes.Length==0 || WebEncoders.Base64UrlEncode(bytes)!=code) return null;
            var token=System.Text.Encoding.ASCII.GetString(bytes);
            return Convert.ToBase64String(Convert.FromBase64String(token))==token ? token : null;
        } catch(FormatException) {return null;}
    }

    [HttpGet]
    public async Task<IActionResult> ConfirmEmail(string? userId,string? code)
    {
        Response.Headers.CacheControl="no-store";
        Response.Headers["Referrer-Policy"]="no-referrer";
        var user=string.IsNullOrEmpty(userId)?null:await users.FindByIdAsync(userId);
        if(user==null || user.EmailConfirmed || string.IsNullOrEmpty(code) ||
            !(await users.ConfirmEmailAsync(user,UnwrapToken(code)??code)).Succeeded)
            return View("Message","Confirmation link is invalid, expired or already used.");
        return View("Message","Your email is confirmed.");
    }

    [HttpGet]
    public IActionResult ForgotPassword()=>View();

    [HttpPost]
    public async Task<IActionResult> ForgotPassword(EmailInput input)
    {
        if(!ModelState.IsValid) return View(input);
        var user=await users.FindByEmailAsync(input.Email.Trim());
        if(user?.EmailConfirmed==true) await mail.SendAsync(user,reset:true);
        return RedirectToAction(nameof(ForgotPasswordConfirmation));
    }

    [HttpGet]
    public async Task<IActionResult> ResetPassword(string? userId,string? code)
    {
        Response.Headers.CacheControl="no-store";
        Response.Headers["Referrer-Policy"]="no-referrer";
        if(string.IsNullOrEmpty(userId)) {
            var token=UnwrapToken(code);
            // The hidden field must use the decoded value, not the original query string.
            ModelState.Remove(nameof(ResetPasswordInput.Code));
            return token==null ? View("Message","Reset link is invalid or expired.")
                : View(new ResetPasswordInput {Code=token});
        }
        var user=await users.FindByIdAsync(userId);
        if(user?.EmailConfirmed!=true || string.IsNullOrEmpty(code) ||
            !await users.VerifyUserTokenAsync(user,users.Options.Tokens.PasswordResetTokenProvider,
                Microsoft.AspNetCore.Identity.UserManager<ApplicationUser>.ResetPasswordTokenPurpose,code))
            return View("Message","Reset link is invalid or expired.");
        return View(new ResetPasswordInput {UserId=user.Id,Code=code});
    }

    [HttpPost,ResponseCache(NoStore=true,Location=ResponseCacheLocation.None)]
    public async Task<IActionResult> ResetPassword(ResetPasswordInput input)
    {
        Response.Headers["Referrer-Policy"]="no-referrer";
        if(string.IsNullOrEmpty(input.UserId) || !string.IsNullOrEmpty(input.Email)) {
            var account=string.IsNullOrWhiteSpace(input.Email)?null:await users.FindByEmailAsync(input.Email.Trim());
            if(account?.EmailConfirmed!=true || string.IsNullOrEmpty(input.Code) ||
               !await users.VerifyUserTokenAsync(account,users.Options.Tokens.PasswordResetTokenProvider,
                   Microsoft.AspNetCore.Identity.UserManager<ApplicationUser>.ResetPasswordTokenPurpose,input.Code))
                return View("Message","Reset link is invalid or expired.");
            input.UserId=account.Id;
            if(Request.HasFormContentType && Request.Form.ContainsKey("Input.Password"))
                input.NewPassword=Request.Form["Input.Password"].ToString();
            ModelState.Clear();
            TryValidateModel(input);
        }
        if(!ModelState.IsValid) return View(input);
        var user=await users.FindByIdAsync(input.UserId);
        if(user?.EmailConfirmed!=true) return View("Message","Reset link is invalid or expired.");
        var result=await users.ResetPasswordAsync(user,input.Code,input.NewPassword);
        if(!result.Succeeded) {
            foreach(var error in result.Errors) ModelState.AddModelError("",error.Description);
            return View(input);
        }
        await signIn.SignOutAsync();
        return RedirectToAction(nameof(ResetPasswordConfirmation));
    }

    [Authorize,HttpGet]
    public IActionResult ChangeEmail()=>View();

    [Authorize,HttpPost]
    public async Task<IActionResult> ChangeEmail(ChangeEmailInput input)
    {
        if(!ModelState.IsValid) return View(nameof(ChangeEmail),input);
        var user=await users.GetUserAsync(User);
        if(user==null) return Challenge();
        if(!await Reauthenticate(user,input.CurrentPassword)) return RedirectToAction(nameof(Manage));
        var email=input.Email.Trim();
        if(await users.FindByEmailAsync(email)!=null || await users.FindByNameAsync(email)!=null)
            ModelState.AddModelError("Email","Choose a different, available email.");
        else if(!await mail.SendAsync(user,newEmail:email))
            ModelState.AddModelError("","Could not send confirmation. Please try later.");
        else return View("Message","Check your new inbox to confirm the change.");
        return View(nameof(ChangeEmail),input);
    }

    [HttpGet,ResponseCache(NoStore=true,Location=ResponseCacheLocation.None)]
    public async Task<IActionResult> ConfirmEmailChange(string? userId,string? newEmail,string? code,string? email=null)
    {
        Response.Headers["Referrer-Policy"]="no-referrer";
        const string invalid="Email change link is invalid, expired or already used.";
        if(email!=null && newEmail!=null && email!=newEmail) return View("Message",invalid);
        newEmail??=email;
        if(string.IsNullOrEmpty(userId)||string.IsNullOrEmpty(newEmail)||string.IsNullOrEmpty(code))
            return View("Message",invalid);
        var user=await users.FindByIdAsync(userId);
        if(user==null) return View("Message",invalid);
        // Identity validates the token and persists both login name and email in one update.
        user.UserName=newEmail;
        if(!(await users.ChangeEmailAsync(user,newEmail,UnwrapToken(code)??code)).Succeeded)
            return View("Message",invalid);
        if(users.GetUserId(User)==user.Id) await signIn.RefreshSignInAsync(user);
        return View("Message","Email changed. Use your new address to log in.");
    }

    [Authorize,HttpGet]
    public async Task<IActionResult> SetPassword()
    {
        var user=await users.GetUserAsync(User);
        if(user==null) return Challenge();
        return await users.HasPasswordAsync(user) ? RedirectToAction(nameof(ChangePassword)) : View(new NewPasswordInput());
    }

    [Authorize,HttpPost]
    public async Task<IActionResult> SetPassword(NewPasswordInput input)
    {
        if(!ModelState.IsValid) return View(nameof(SetPassword),input);
        var user=await users.GetUserAsync(User);
        if(user==null) return Challenge();
        var result=await users.AddPasswordAsync(user,input.NewPassword);
        if(!result.Succeeded) {
            foreach(var error in result.Errors) ModelState.AddModelError("",error.Description);
            return View(nameof(SetPassword),input);
        }
        await signIn.RefreshSignInAsync(user);
        TempData["Success"]="Local password set.";
        return RedirectToAction(nameof(Manage));
    }

    [Authorize,HttpGet] public IActionResult RegisterConfirmation()=>View();

    [HttpGet] public IActionResult ForgotPasswordConfirmation()=>View();

    [HttpGet] public IActionResult ResetPasswordConfirmation()=>View();

    [HttpGet] public IActionResult Lockout()=>View();

    [Authorize,HttpGet("/Identity/Account/Manage/{page}")]
    public IActionResult ManagePage(string page) => page.ToLowerInvariant() switch {
        "index" => RedirectToAction(nameof(Manage)),
        "externallogins" => RedirectToAction(nameof(Manage),new {section="external"}),
        "email" => RedirectToAction(nameof(ChangeEmail)),
        "setpassword" => RedirectToAction(nameof(SetPassword)),
        "changepassword" => RedirectToAction(nameof(ChangePassword)),
        "personaldata" or "downloadpersonaldata" or "deletepersonaldata" => RedirectToAction(nameof(PersonalData),new {section=page.ToLowerInvariant()}),
        "twofactorauthentication" or "disable2fa" or "enableauthenticator" or "resetauthenticator"
            or "generaterecoverycodes" or "showrecoverycodes" => RedirectToAction(nameof(TwoFactorAuthentication),new {section=page.ToLowerInvariant()}),
        _ => NotFound()
    };

    [HttpGet] public IActionResult LoginWithRecoveryCode(string? returnUrl)=>
        RedirectToAction(nameof(LoginWith2fa),new {returnUrl,useRecovery=true});
    [Authorize,HttpGet,ActionName("Logout")] public IActionResult LogoutPrompt(string? returnUrl=null)=>View("Logout",model:LocalDestination(returnUrl));
}

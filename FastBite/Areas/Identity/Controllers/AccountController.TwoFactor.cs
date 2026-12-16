using FastBite.Models;
using FastBite.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;

namespace FastBite.Areas.Identity.Controllers;

public partial class AccountController
{
    const string PendingStamp="login:stamp";
    async Task<bool> Reauthenticate(ApplicationUser user,string? password)
    {
        if(!string.IsNullOrEmpty(password) && (await signIn.CheckPasswordSignInAsync(user,password,true)).Succeeded)
            return true;
        TempData["Error"]="Password check failed.";
        return false;
    }

    async Task<IActionResult> BeginSecondFactor(string? returnUrl,bool rememberMe)
    {
        var user=await signIn.GetTwoFactorAuthenticationUserAsync();
        if(user?.SecurityStamp==null) return RedirectToAction(nameof(Login));
        HttpContext.Session.SetString(PendingStamp,user.SecurityStamp);
        return RedirectToAction(nameof(LoginWith2fa),new {returnUrl,rememberMe});
    }

    [HttpGet]
    public async Task<IActionResult> LoginWith2fa(string? returnUrl,bool rememberMe)
    {
        if(await signIn.GetTwoFactorAuthenticationUserAsync()==null) return RedirectToAction(nameof(Login));
        ViewBag.ReturnUrl=returnUrl;
        ViewBag.Remember=rememberMe;
        return View();
    }

    [HttpPost]
    public Task<IActionResult> LoginWithRecoveryCode([FromForm(Name="Input.RecoveryCode")]string? recoveryCode,string? returnUrl)
        =>LoginWith2fa(recoveryCode,returnUrl,false,true,false);

    [HttpPost]
    public async Task<IActionResult> LoginWith2fa(string? code,string? returnUrl,bool rememberMe,bool recovery,bool rememberMachine)
    {
        var user=await signIn.GetTwoFactorAuthenticationUserAsync();
        if(user?.SecurityStamp==null || !user.TwoFactorEnabled ||
           user.SecurityStamp!=HttpContext.Session.GetString(PendingStamp))
            return RedirectToAction(nameof(Login));
        if(await users.IsLockedOutAsync(user)) return RedirectToAction(nameof(Lockout));
        if(Request.HasFormContentType && Request.Form.ContainsKey("Input.TwoFactorCode")) {
            code=Request.Form["Input.TwoFactorCode"].FirstOrDefault();
            rememberMachine=bool.TryParse(Request.Form["Input.RememberMachine"].FirstOrDefault(),out var remember) && remember;
        }
        code=(code??"").Replace(" ","");
        var result=recovery
            ? await signIn.TwoFactorRecoveryCodeSignInAsync(code)
            : await signIn.TwoFactorAuthenticatorSignInAsync(code.Replace("-",""),rememberMe,rememberMachine);
        if(result.Succeeded) {
            HttpContext.Session.Remove(PendingStamp);
            if(recovery) TempData["Success"]="Recovery code used. Review your security settings.";
            return LocalRedirect(Url.IsLocalUrl(returnUrl)?returnUrl!:"/");
        }
        if(recovery && !result.IsLockedOut) await users.AccessFailedAsync(user);
        if(result.IsLockedOut || await users.IsLockedOutAsync(user)) return RedirectToAction(nameof(Lockout));
        ModelState.AddModelError("","Invalid code or locked account.");
        return await LoginWith2fa(returnUrl,rememberMe);
    }

    [Authorize,HttpGet,ResponseCache(NoStore=true,Location=ResponseCacheLocation.None)]
    public async Task<IActionResult> TwoFactorAuthentication()
    {
        var user=await users.GetUserAsync(User);
        if(user==null) return Challenge();
        ViewBag.Trusted=await signIn.IsTwoFactorClientRememberedAsync(user);
        ViewBag.Remaining=await users.CountRecoveryCodesAsync(user);
        return View(user);
    }

    [Authorize,HttpPost,ResponseCache(NoStore=true,Location=ResponseCacheLocation.None)]
    public async Task<IActionResult> SetupAuthenticator(string password)
    {
        var user=await users.GetUserAsync(User);
        if(user==null) return Challenge();
        if(user.TwoFactorEnabled || !await Reauthenticate(user,password)) return RedirectToAction(nameof(TwoFactorAuthentication));
        if(!(await users.ResetAuthenticatorKeyAsync(user)).Succeeded) return BadRequest();
        await signIn.RefreshSignInAsync(user);
        var key=await users.GetAuthenticatorKeyAsync(user);
        return string.IsNullOrEmpty(key) ? BadRequest() : PairDevice(user,key);
    }

    const string Replacement="authenticator:replacement";

    [Authorize,HttpPost,ResponseCache(NoStore=true,Location=ResponseCacheLocation.None)]
    public async Task<IActionResult> ResetAuthenticator(string password)
    {
        var user=await users.GetUserAsync(User);
        if(user==null) return Challenge();
        if(!user.TwoFactorEnabled) return await SetupAuthenticator(password);
        if(!await Reauthenticate(user,password)) return RedirectToAction(nameof(TwoFactorAuthentication));
        // Keep the existing authenticator active until the new device proves possession.
        var key=users.GenerateNewAuthenticatorKey();
        HttpContext.Session.SetString(Replacement,System.Text.Json.JsonSerializer.Serialize(
            new PendingKey(user.Id,user.SecurityStamp,key,DateTimeOffset.UtcNow.AddMinutes(5))));
        ViewBag.Replacing=true;
        return PairDevice(user,key);
    }

    private record PendingKey(string UserId,string? Stamp,string Key,DateTimeOffset Expires);

    IActionResult PairDevice(ApplicationUser user,string key)
    {
        ViewBag.Email=user.Email;
        var label=Uri.EscapeDataString(user.Email!);
        var uri=$"otpauth://totp/FastBite:{label}?secret={key}&issuer=FastBite&digits=6&period=30";
        ViewBag.Qr=Convert.ToBase64String(QRCoder.PngByteQRCodeHelper.GetQRCode(uri,QRCoder.QRCodeGenerator.ECCLevel.M,6));
        return View("SetupAuthenticator",key);
    }

    [Authorize,HttpPost,ResponseCache(NoStore=true,Location=ResponseCacheLocation.None)]
    public async Task<IActionResult> EnableAuthenticator(string? code,[FromServices] ApplicationDbContext db,
        [FromServices] IUserStore<ApplicationUser> store)
    {
        var user=await users.GetUserAsync(User);
        if(user==null) return Challenge();
        if(user.TwoFactorEnabled) {
            var json=HttpContext.Session.GetString(Replacement);
            HttpContext.Session.Remove(Replacement);
            var pending=json==null ? null : System.Text.Json.JsonSerializer.Deserialize<PendingKey>(json);
            if(pending==null || pending.UserId!=user.Id || pending.Stamp!=user.SecurityStamp ||
               pending.Expires<=DateTimeOffset.UtcNow || store is not IUserAuthenticatorKeyStore<ApplicationUser> keys)
                return BadRequest();
            await using var tx=await db.Database.BeginTransactionAsync();
            await keys.SetAuthenticatorKeyAsync(user,pending.Key,HttpContext.RequestAborted);
            if(!await users.VerifyTwoFactorTokenAsync(user,users.Options.Tokens.AuthenticatorTokenProvider,code?.Trim()??"")) {
                TempData["Error"]="Invalid code. Your previous authenticator is still active. Restart the reset.";
                return RedirectToAction(nameof(TwoFactorAuthentication));
            }
            if(!(await users.UpdateSecurityStampAsync(user)).Succeeded) return BadRequest();
            var codes=await users.GenerateNewTwoFactorRecoveryCodesAsync(user,10);
            if(codes==null) return BadRequest();
            await tx.CommitAsync();
            await signIn.ForgetTwoFactorClientAsync();
            await signIn.RefreshSignInAsync(user);
            return View("RecoveryCodes",codes.ToArray());
        }
        if(await users.GetAuthenticatorKeyAsync(user)==null) return BadRequest();
        if(!await users.VerifyTwoFactorTokenAsync(user,users.Options.Tokens.AuthenticatorTokenProvider,code?.Trim()??"")) {
            TempData["Error"]="Invalid code. Start setup again.";
            return RedirectToAction(nameof(TwoFactorAuthentication));
        }
        if(!(await users.SetTwoFactorEnabledAsync(user,true)).Succeeded) return BadRequest();
        await signIn.RefreshSignInAsync(user);
        return await NewCodes(user);
    }

    async Task<IActionResult> NewCodes(ApplicationUser user)
    {
        var codes=await users.GenerateNewTwoFactorRecoveryCodesAsync(user,10);
        if(codes==null) return BadRequest();
        return View("RecoveryCodes",codes.ToArray());
    }

    [Authorize,HttpPost,ResponseCache(NoStore=true,Location=ResponseCacheLocation.None)]
    public async Task<IActionResult> GenerateRecoveryCodes(string password)
    {
        var user=await users.GetUserAsync(User);
        if(user==null) return Challenge();
        if(!user.TwoFactorEnabled || !await Reauthenticate(user,password)) return RedirectToAction(nameof(TwoFactorAuthentication));
        return await NewCodes(user);
    }

    [Authorize,HttpPost]
    public async Task<IActionResult> ForgetBrowser()
    {
        await signIn.ForgetTwoFactorClientAsync();
        return RedirectToAction(nameof(TwoFactorAuthentication));
    }

    [Authorize,HttpPost]
    public async Task<IActionResult> Disable2fa(string password)
    {
        var user=await users.GetUserAsync(User);
        if(user==null) return Challenge();
        if(!user.TwoFactorEnabled || !await Reauthenticate(user,password)) return RedirectToAction(nameof(TwoFactorAuthentication));
        if(!(await users.SetTwoFactorEnabledAsync(user,false)).Succeeded ||
           !(await users.ResetAuthenticatorKeyAsync(user)).Succeeded) return BadRequest();
        await signIn.RefreshSignInAsync(user);
        await signIn.ForgetTwoFactorClientAsync();
        TempData["Success"]="Two-step login disabled. Set it up again to pair a new device.";
        return RedirectToAction(nameof(TwoFactorAuthentication));
    }
}

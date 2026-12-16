using FastBite.Models;
using FastBite.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;

namespace FastBite.Areas.Identity.Controllers;

public partial class AccountController
{
    async Task<bool> GitHubEnabled() =>
        (await signIn.GetExternalAuthenticationSchemesAsync()).Any(s=>s.Name==ExternalLogin.Provider);

    [HttpGet]
    public IActionResult ExternalFailure()=>View("Message","GitHub sign-in failed. Sign in with your password and link GitHub from My profile.");

    [HttpPost]
    public async Task<IActionResult> GitHub(string? returnUrl)
    {
        if(!await GitHubEnabled()) return NotFound();
        var callback=Url.Action(nameof(GitHubCallback),new {returnUrl=Url.IsLocalUrl(returnUrl)?returnUrl:"/"});
        return Challenge(signIn.ConfigureExternalAuthenticationProperties(ExternalLogin.Provider,callback),ExternalLogin.Provider);
    }

    [HttpGet]
    public async Task<IActionResult> GitHubCallback(string? returnUrl)
    {
        var info=await signIn.GetExternalLoginInfoAsync();
        await HttpContext.SignOutAsync(IdentityConstants.ExternalScheme);
        if(info==null || info.LoginProvider!=ExternalLogin.Provider || !await GitHubEnabled()) return ExternalFailure();
        return await SignInExternal(info,returnUrl);
    }

    async Task<IActionResult> SignInExternal(ExternalLoginInfo info,string? returnUrl)
    {
        var result=await signIn.ExternalLoginSignInAsync(info.LoginProvider,info.ProviderKey,false,bypassTwoFactor:false);
        if(result.IsLockedOut) return RedirectToAction(nameof(Lockout));
        if(result.RequiresTwoFactor) return await BeginSecondFactor(returnUrl,false);
        if(!result.Succeeded) return ExternalFailure();
        return LocalRedirect(Url.IsLocalUrl(returnUrl)?returnUrl!:"/");
    }

    [Authorize,HttpPost]
    public async Task<IActionResult> LinkGitHub(string password)
    {
        if(!await GitHubEnabled()) return NotFound();
        var user=await users.GetUserAsync(User);
        if(user==null) return Challenge();
        if(!await Reauthenticate(user,password)) return RedirectToAction(nameof(Manage));
        await HttpContext.SignOutAsync(IdentityConstants.ExternalScheme);
        var props=signIn.ConfigureExternalAuthenticationProperties(ExternalLogin.Provider,
            Url.Action(nameof(LinkGitHubCallback)),user.Id);
        return Challenge(props,ExternalLogin.Provider);
    }

    [Authorize,HttpGet]
    public async Task<IActionResult> LinkGitHubCallback()
    {
        var user=await users.GetUserAsync(User);
        if(user==null) return Challenge();
        var info=await signIn.GetExternalLoginInfoAsync(user.Id);
        await HttpContext.SignOutAsync(IdentityConstants.ExternalScheme);
        if(info==null || info.LoginProvider!=ExternalLogin.Provider || !await GitHubEnabled()) return ExternalFailure();
        if((await users.AddLoginAsync(user,info)).Succeeded) TempData["Success"]="GitHub linked.";
        else TempData["Error"]="Cannot link this GitHub account.";
        return RedirectToAction(nameof(Manage));
    }

    [Authorize,HttpPost]
    public async Task<IActionResult> UnlinkGitHub(string password)
    {
        var user=await users.GetUserAsync(User);
        if(user==null) return Challenge();
        if(!await Reauthenticate(user,password)) return RedirectToAction(nameof(Manage));
        var login=(await users.GetLoginsAsync(user)).FirstOrDefault(l=>l.LoginProvider==ExternalLogin.Provider);
        if(login==null) return NotFound();
        if(!(await users.RemoveLoginAsync(user,login.LoginProvider,login.ProviderKey)).Succeeded)
            return BadRequest();
        await signIn.RefreshSignInAsync(user);
        TempData["Success"]="GitHub disconnected.";
        return RedirectToAction(nameof(Manage));
    }

    const string RegistrationKey="github:register";

    [HttpPost,ActionName("ExternalLogin")]
    public async Task<IActionResult> LegacyExternalPost([FromQuery]string? handler,string? provider,
        string? returnUrl,ExternalRegisterInput input,[FromServices] FastBite.Data.ApplicationDbContext db)
    {
        if(string.Equals(handler,"Confirmation",StringComparison.OrdinalIgnoreCase))
            return await ExternalRegister(input,db,returnUrl);
        if(!string.IsNullOrEmpty(handler) || provider!=ExternalLogin.Provider) return BadRequest();
        return await BeginRegistration(returnUrl,true);
    }

    [HttpGet,ActionName("ExternalLogin")]
    public async Task<IActionResult> LegacyExternalCallback(string? handler,string? returnUrl,string? remoteError)
    {
        if(string.IsNullOrEmpty(handler)) return RedirectToAction(nameof(Login),new {returnUrl=LocalDestination(returnUrl)});
        if(!string.Equals(handler,"Callback",StringComparison.OrdinalIgnoreCase) || remoteError!=null)
            return ExternalFailure();
        var info=await PendingExternalLogin();
        if(info==null) return ExternalFailure();
        if(await users.FindByLoginAsync(info.LoginProvider,info.ProviderKey)==null)
            return RedirectToAction(nameof(ExternalRegister),new {returnUrl=LocalDestination(returnUrl)});
        HttpContext.Session.Remove(RegistrationKey);
        await HttpContext.SignOutAsync(IdentityConstants.ExternalScheme);
        return await SignInExternal(info,returnUrl);
    }

    [HttpPost]
    public Task<IActionResult> RegisterGitHub(string? returnUrl=null) => BeginRegistration(returnUrl,false);

    async Task<IActionResult> BeginRegistration(string? returnUrl,bool legacy)
    {
        if(User.Identity?.IsAuthenticated==true || !await GitHubEnabled()) return BadRequest();
        await HttpContext.SignOutAsync(IdentityConstants.ExternalScheme);
        var nonce=Guid.NewGuid().ToString("N");
        HttpContext.Session.SetString(RegistrationKey,nonce);
        returnUrl=LocalDestination(returnUrl);
        var callback=legacy ? Url.Action("ExternalLogin",new {handler="Callback",returnUrl})
            : Url.Action(nameof(ExternalRegister),new {returnUrl});
        return Challenge(signIn.ConfigureExternalAuthenticationProperties(ExternalLogin.Provider,callback,nonce),ExternalLogin.Provider);
    }

    async Task<ExternalLoginInfo?> PendingExternalLogin()
    {
        var nonce=HttpContext.Session.GetString(RegistrationKey);
        if(nonce==null || User.Identity?.IsAuthenticated==true || !await GitHubEnabled()) return null;
        var info=await signIn.GetExternalLoginInfoAsync(nonce);
        return info?.LoginProvider==ExternalLogin.Provider ? info : null;
    }

    async Task<ExternalLoginInfo?> RegistrationLogin()
    {
        var info=await PendingExternalLogin();
        return info!=null && await users.FindByLoginAsync(info.LoginProvider,info.ProviderKey)==null ? info : null;
    }

    [HttpGet]
    public async Task<IActionResult> ExternalRegister(string? returnUrl=null) {
        ViewBag.ReturnUrl=LocalDestination(returnUrl);
        return await RegistrationLogin()==null ? ExternalFailure() : View(new ExternalRegisterInput());
    }

    [HttpPost]
    public async Task<IActionResult> ExternalRegister(ExternalRegisterInput input,
        [FromServices] FastBite.Data.ApplicationDbContext db,string? returnUrl=null)
    {
        ViewBag.ReturnUrl=LocalDestination(returnUrl);
        var info=await RegistrationLogin();
        if(info==null) return ExternalFailure();
        if(!ModelState.IsValid) return View(nameof(ExternalRegister),input);
        var user=new ApplicationUser {Name=input.Name.Trim(),Address=input.Address.Trim(),
            PhoneNumber=input.PhoneNumber.Trim(),Email=input.Email.Trim(),UserName=input.Email.Trim()};
        await using(var transaction=await db.Database.BeginTransactionAsync()) {
            var result=await users.CreateAsync(user);
            if(result.Succeeded) result=await users.AddToRoleAsync(user,Roles.Customer);
            if(result.Succeeded) result=await users.AddLoginAsync(user,info);
            if(!result.Succeeded) {
                foreach(var error in result.Errors) ModelState.AddModelError("",error.Description);
                return View(nameof(ExternalRegister),input);
            }
            await transaction.CommitAsync();
        }
        HttpContext.Session.Remove(RegistrationKey);
        await HttpContext.SignOutAsync(IdentityConstants.ExternalScheme);
        await signIn.SignInAsync(user,false);
        if(!await mail.SendAsync(user)) TempData["Error"]="Account created. Resend confirmation from My profile.";
        if(LocalDestination(returnUrl) is string destination) return LocalRedirect(destination);
        return RedirectToAction(nameof(Manage));
    }
}

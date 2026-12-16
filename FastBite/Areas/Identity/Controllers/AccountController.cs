using FastBite.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
namespace FastBite.Areas.Identity.Controllers;
[Area("Identity")]
public partial class AccountController(FastBite.Services.AccountMail mail,UserManager<ApplicationUser> users,SignInManager<ApplicationUser> signIn,IWebHostEnvironment env) : Controller {
    [HttpGet] public IActionResult Register(string? returnUrl=null) {ViewBag.ReturnUrl=LocalDestination(returnUrl);ViewBag.Demo=env.IsDevelopment();return View(new RegisterInput());}
    [HttpPost] public async Task<IActionResult> Register(RegisterInput input,[FromForm] string? rdUserRole,string? returnUrl=null) {
        ViewBag.ReturnUrl=LocalDestination(returnUrl);
        // MVC already binds both Input.Email and Email to the input parameter.
        if(!string.IsNullOrWhiteSpace(rdUserRole)) input.Role=rdUserRole;
        ViewBag.Demo=env.IsDevelopment();
        if(!Roles.All.Contains(input.Role)||(!env.IsDevelopment()&&input.Role!=Roles.Customer)) ModelState.AddModelError("Role","This role cannot be self-registered.");
        if(!ModelState.IsValid) return View(input);
        var user=new ApplicationUser {UserName=input.Email.Trim(),Email=input.Email.Trim(),Name=input.Name.Trim(),Address=input.Address.Trim(),PhoneNumber=input.PhoneNumber};
        var result=await users.CreateAsync(user,input.Password);
        if(result.Succeeded) {
            var role=await users.AddToRoleAsync(user,input.Role);
            if(role.Succeeded) {
                await signIn.SignInAsync(user,false);
                if(!await mail.SendAsync(user)) TempData["Error"]="Account created. Resend confirmation from My profile.";
                if(LocalDestination(returnUrl) is string destination) return LocalRedirect(destination);
                return RedirectToAction(nameof(RegisterConfirmation));
            }
            await users.DeleteAsync(user);result=role;
        }
        foreach(var error in result.Errors) ModelState.AddModelError("",error.Description);
        return View(input);
    }
    [HttpGet] public IActionResult Login(string? returnUrl=null) {ViewBag.ReturnUrl=LocalDestination(returnUrl);return View(new LoginInput());}
    [HttpPost] public async Task<IActionResult> Login(LoginInput input,string? returnUrl=null) {
        ViewBag.ReturnUrl=LocalDestination(returnUrl);
        if(!ModelState.IsValid) return View(input);
        var result=await signIn.PasswordSignInAsync(input.Email.Trim(),input.Password,input.RememberMe,true);
        if(result.RequiresTwoFactor) return await BeginSecondFactor(returnUrl,input.RememberMe);
        if(result.Succeeded) return LocalRedirect(Url.IsLocalUrl(returnUrl)?returnUrl!:"/");
        if(result.IsLockedOut)return RedirectToAction(nameof(Lockout));
        ModelState.AddModelError("","Invalid email or password.");return View(input);
    }
    private string? LocalDestination(string? returnUrl) => Url.IsLocalUrl(returnUrl) ? returnUrl : null;

    [Authorize,HttpPost] public async Task<IActionResult> Logout(string? returnUrl=null) {
        HttpContext.Session.Clear();
        await signIn.SignOutAsync();
        return LocalRedirect(LocalDestination(returnUrl)??"~/");
    }
    [Authorize,HttpGet] public async Task<IActionResult> Manage() => View(await users.GetUserAsync(User));
    [HttpGet] public IActionResult AccessDenied() {Response.StatusCode=403;return View("Message","You do not have access to this page.");}
    [HttpGet] public IActionResult Error() {Response.StatusCode=500;return View("Message","Something went wrong. Please try again.");}
}

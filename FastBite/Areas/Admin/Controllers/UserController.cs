using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.Extensions.Caching.Memory;
using FastBite.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
namespace FastBite.Areas.Admin.Controllers;
[Area("Admin"),Authorize(Roles=Roles.Admin)]
public class UserController(UserManager<ApplicationUser> users,IAntiforgery antiforgery,IMemoryCache cache):Controller {
    private sealed record LockState(string? Stamp,bool Locked);
    private string LockKey(string token)=>"user-lock:"+User.FindFirstValue(ClaimTypes.NameIdentifier)+":"+
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    [ResponseCache(NoStore=true)]
    public async Task<IActionResult> Index() {
        var accounts=await users.Users.OrderBy(x=>x.Email).ToListAsync();
        // Legacy ToggleLock posts only an ID. Bind it to the version shown on this form.
        var token=antiforgery.GetAndStoreTokens(HttpContext).RequestToken!;
        var now=DateTimeOffset.UtcNow;
        cache.Set(LockKey(token),accounts.ToDictionary(x=>x.Id,
            x=>new LockState(x.ConcurrencyStamp,x.LockoutEnabled && x.LockoutEnd>now)),TimeSpan.FromMinutes(10));
        return View(accounts);
    }
    [HttpGet] public IActionResult Create() { ViewBag.Demo=true; return View("~/Areas/Identity/Views/Account/Register.cshtml",new RegisterInput()); }
    [HttpPost] public async Task<IActionResult> Create(RegisterInput input) {
        ViewBag.Demo=true;
        if(!Roles.All.Contains(input.Role))ModelState.AddModelError("Role","Invalid role.");
        if(ModelState.IsValid) {
            var user=new ApplicationUser {UserName=input.Email.Trim(),Email=input.Email.Trim(),Name=input.Name.Trim(),Address=input.Address.Trim(),PhoneNumber=input.PhoneNumber};
            var result=await users.CreateAsync(user,input.Password);
            if(result.Succeeded) {
                result=await users.AddToRoleAsync(user,input.Role);
                if(result.Succeeded){TempData["Success"]="Account created.";return RedirectToAction(nameof(Index));}
                await users.DeleteAsync(user);
            }
            foreach(var e in result.Errors)ModelState.AddModelError("",e.Description);
        }
        return View("~/Areas/Identity/Views/Account/Register.cshtml",input);
    }
    [HttpPost] public Task<IActionResult> ToggleLock(string id)=>ApplyLock(id,null);
    [HttpPost] public Task<IActionResult> SetLock(string id,[FromForm] bool? locked) {
        if(!ModelState.IsValid || locked==null || Request.Form["locked"].Count!=1)
            return Task.FromResult<IActionResult>(BadRequest());
        return ApplyLock(id,locked);
    }
    async Task<IActionResult> ApplyLock(string id,bool? desired) {
        IActionResult LockError(string message) {
            if(desired.HasValue) return BadRequest(message);
            TempData["Error"]=message;
            return RedirectToAction(nameof(Index));
        }
        if(string.IsNullOrWhiteSpace(id))return BadRequest();
        if(id==User.FindFirstValue(ClaimTypes.NameIdentifier))return LockError("You cannot lock your own account.");
        var user=await users.FindByIdAsync(id);if(user==null)return NotFound();
        var locked=await users.IsLockedOutAsync(user);
        if(!desired.HasValue) {
            var token=Request.HasFormContentType ? Request.Form["__RequestVerificationToken"].ToString() : "";
            var states=cache.Get<Dictionary<string,LockState>>(LockKey(token));
            if(states==null || !states.TryGetValue(id,out var state) ||
               state.Stamp!=user.ConcurrencyStamp || state.Locked!=locked)
                return Conflict("This form is stale. Refresh the user list.");
        }
        var shouldLock=desired ?? !locked;
        if(shouldLock && user.HasAdminLock(users.Options.Lockout.DefaultLockoutTimeSpan))return RedirectToAction(nameof(Index));
        if(!shouldLock && !locked && user.AccessFailedCount==0)return RedirectToAction(nameof(Index));

        // Persist the lock state and invalidate existing sessions in one Identity update.
        user.LockoutEnabled=true;
        user.LockoutEnd=shouldLock ? DateTimeOffset.UtcNow.AddYears(100) : null;
        if(!shouldLock)user.AccessFailedCount=0;
        var result=await users.UpdateSecurityStampAsync(user);
        if(!result.Succeeded)return LockError("Unable to update user.");
        return RedirectToAction(nameof(Index));
    }
}

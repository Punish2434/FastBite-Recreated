using System.Text.Json;
using FastBite.Data;
using FastBite.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using FastBite.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace FastBite.Areas.Identity.Controllers;

public partial class AccountController
{
    const string DataNonce="personal-data:challenge";

    [Authorize,HttpPost]
    public async Task<IActionResult> VerifyDataGitHub()
    {
        var user=await users.GetUserAsync(User);
        if(user==null) return Challenge();
        if(await users.HasPasswordAsync(user) || !await GitHubEnabled()) return BadRequest();
        await HttpContext.SignOutAsync(IdentityConstants.ExternalScheme);
        var nonce=Guid.NewGuid().ToString("N");
        HttpContext.Session.SetString(DataNonce,nonce);
        var props=signIn.ConfigureExternalAuthenticationProperties(ExternalLogin.Provider,
            Url.Action(nameof(PersonalData)),user.Id+":"+nonce);
        props.ExpiresUtc=DateTimeOffset.UtcNow.AddMinutes(5);
        return Challenge(props,ExternalLogin.Provider);
    }

    async Task<bool> VerifiedGitHub(ApplicationUser user)
    {
        var nonce=HttpContext.Session.GetString(DataNonce);
        if(nonce==null || !await GitHubEnabled()) return false;
        var info=await signIn.GetExternalLoginInfoAsync(user.Id+":"+nonce);
        return info?.LoginProvider==ExternalLogin.Provider &&
            (await users.FindByLoginAsync(info.LoginProvider,info.ProviderKey))?.Id==user.Id;
    }

    [Authorize,HttpGet,ResponseCache(NoStore=true,Location=ResponseCacheLocation.None)]
    public async Task<IActionResult> PersonalData()
    {
        var user=await users.GetUserAsync(User);
        if(user==null) return Challenge();
        ViewBag.HasPassword=await users.HasPasswordAsync(user);
        ViewBag.GitHubAvailable=await GitHubEnabled();
        ViewBag.Verified=await VerifiedGitHub(user);
        return View();
    }

    async Task<bool> VerifyDataAccess(ApplicationUser user,string? password)
    {
        if(await users.HasPasswordAsync(user)) return await Reauthenticate(user,password);
        var verified=await VerifiedGitHub(user);
        HttpContext.Session.Remove(DataNonce);
        await HttpContext.SignOutAsync(IdentityConstants.ExternalScheme);
        if(!verified) TempData["Error"]="Verify your linked GitHub account first.";
        return verified;
    }

    [Authorize,HttpPost,ResponseCache(NoStore=true,Location=ResponseCacheLocation.None)]
    public async Task<IActionResult> DownloadPersonalData(string? password,[FromServices] ApplicationDbContext db)
    {
        var user=await users.GetUserAsync(User);
        if(user==null) return Challenge();
        if(!await VerifyDataAccess(user,password)) return RedirectToAction(nameof(PersonalData));
        // Export only the caller's data. Never serialize Identity entities or tokens.
        var data=new {
            user.Id,user.Name,user.Address,user.Email,user.EmailConfirmed,user.PhoneNumber,
            user.PhoneNumberConfirmed,user.TwoFactorEnabled,
            Roles=await users.GetRolesAsync(user),
            Providers=(await users.GetLoginsAsync(user)).Select(l=>l.LoginProvider),
            Restaurants=await db.Restaurants.Where(r=>r.OwnerId==user.Id)
                .Select(r=>new {r.Id,r.Name,r.Address}).ToListAsync(),
            Cart=await db.CartItems.Where(c=>c.UserId==user.Id)
                .Select(c=>new {c.MenuItemId,c.MenuItem.Name,c.Quantity}).ToListAsync(),
            Orders=await db.Orders.Where(o=>o.UserId==user.Id)
                .Select(o=>new {o.Id,o.RestaurantId,o.CreatedUtc,o.Status,o.Name,o.Email,o.Phone,o.Address,
                    o.OfferCode,o.SubtotalInPaise,o.DiscountInPaise,
                    Items=o.Lines.Select(l=>new {l.MenuItemId,l.Name,l.Description,l.Quantity,l.UnitPriceInPaise}).ToList()}).ToListAsync(),
            Deliveries=await db.Orders.Where(o=>o.DeliveryPersonId==user.Id)
                .Select(o=>new {o.Id,o.Status,o.CreatedUtc}).ToListAsync()
        };
        return File(JsonSerializer.SerializeToUtf8Bytes(data,new JsonSerializerOptions {WriteIndented=true}),
            "application/json","FastBite-personal-data.json");
    }

    [Authorize,HttpPost]
    public async Task<IActionResult> DeletePersonalData(string? password,string confirmation,[FromServices] ApplicationDbContext db,[FromForm] bool closeRestaurants=false)
    {
        var user=await users.GetUserAsync(User);
        if(user==null) return Challenge();
        if(confirmation!="DELETE") {
            TempData["Error"]="Type DELETE to confirm.";
            return RedirectToAction(nameof(PersonalData));
        }
        if(!await VerifyDataAccess(user,password)) return RedirectToAction(nameof(PersonalData));
        await using var transaction=await db.Database.BeginTransactionAsync();
        var owned=db.Restaurants.Where(r=>r.OwnerId==user.Id);
        var hasRestaurants=await owned.AnyAsync();
        if((hasRestaurants && (!closeRestaurants || !User.IsInRole(Roles.Owner))) ||
           await db.Orders.AnyAsync(o=>(o.UserId==user.Id || o.DeliveryPersonId==user.Id || o.Restaurant.OwnerId==user.Id)
              && o.Status!=Statuses.Delivered && o.Status!=Statuses.Cancelled)) {
            TempData["Error"]="Resolve restaurant ownership and active orders or deliveries first.";
            return RedirectToAction(nameof(PersonalData));
        }
        if(hasRestaurants) {
            // Keep historical order links, but retire the entire menu before detaching the owner.
            await db.MenuItems.Where(i=>i.Restaurant!.OwnerId==user.Id)
                .ExecuteUpdateAsync(s=>s.SetProperty(i=>i.IsAvailable,false));
            await owned.ExecuteUpdateAsync(s=>s.SetProperty(r=>r.OwnerId,(string?)null));
        }
        await db.CartItems.Where(i=>i.UserId==user.Id).ExecuteDeleteAsync();
        await db.Orders.Where(o=>o.UserId==user.Id).ExecuteUpdateAsync(set=>set
            .SetProperty(o=>o.UserId,"").SetProperty(o=>o.Name,"Deleted customer")
            .SetProperty(o=>o.Address,"").SetProperty(o=>o.Phone,"").SetProperty(o=>o.Email,(string?)null));
        await db.Orders.Where(o=>o.DeliveryPersonId==user.Id)
            .ExecuteUpdateAsync(set=>set.SetProperty(o=>o.DeliveryPersonId,(string?)null));
        if(!(await users.DeleteAsync(user)).Succeeded) return Conflict("Account changed. Please retry.");
        await transaction.CommitAsync();
        HttpContext.Session.Clear();
        await signIn.SignOutAsync();
        return Redirect("/");
    }
}

using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.Extensions.Caching.Distributed;
using FastBite.Data;
using FastBite.Models;
using FastBite.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
namespace FastBite.Areas.Customer.Controllers;
[Area("Customer"),Authorize]
public class CartController(ApplicationDbContext db,ShopService shop,UserManager<ApplicationUser> users,IAntiforgery antiforgery,IDistributedCache reviews):Controller {
    string UserId=>User.FindFirstValue(ClaimTypes.NameIdentifier)!;
    // Legacy forms lack a cart hash. Bind each review to its own form token, not the last tab.
    string ReviewId(string token)=>"cart:review:"+UserId+":"+Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
    Task RememberReview(string key) {
        var token=antiforgery.GetAndStoreTokens(HttpContext).RequestToken!;
        return reviews.SetStringAsync(ReviewId(token),key,new DistributedCacheEntryOptions {
            AbsoluteExpirationRelativeToNow=TimeSpan.FromMinutes(20)
        });
    }
    Task<string?> ReviewedKey()=>reviews.GetStringAsync(ReviewId(Request.Form["__RequestVerificationToken"].ToString()));

    string CouponKey=>"cart:coupon:"+UserId;
    string? CurrentCoupon=>HttpContext.Session.GetString(CouponKey);
    void ClearCoupon()=>HttpContext.Session.Remove(CouponKey);

    [HttpPost] public async Task<IActionResult> Coupon(string? offercode,string operation) {
        if(operation=="remove") ClearCoupon();
        else {
            var code=offercode?.Trim().ToUpperInvariant();
            if(string.IsNullOrEmpty(code)) TempData["Error"]="Enter a coupon code.";
            else try {
                var cart=await shop.GetCart(UserId,code);
                if(cart.Items.Count>0) HttpContext.Session.SetString(CouponKey,code);
            } catch(InvalidOperationException e) { TempData["Error"]=e.Message; }
        }
        return RedirectToAction(nameof(PlaceOrder));
    }
    [HttpGet] public Task<IActionResult> PlaceOrder()=>Index();
    [HttpGet] public async Task<IActionResult> Index(string? coupon=null) {
        CartPage cart;
        try {cart=await shop.GetCart(UserId,coupon??CurrentCoupon);}
        catch(InvalidOperationException e){
            if(coupon==null) ClearCoupon();
            ModelState.AddModelError("",e.Message);
            cart=await shop.GetCart(UserId);
        }
        if(cart.Items.Count>0) {
            var key=ShopService.CheckoutKey(UserId,cart);
            ViewBag.CheckoutKey=key;
            await RememberReview(key);
        }
        return View("Index",cart);
    }
    [HttpGet] public IActionResult ReviewItem(int id,int quantity) {
        if(!ModelState.IsValid || id<1 || quantity<1) return BadRequest();
        return RedirectToAction("Details","Home",new {id,quantity});
    }
    [HttpPost] public Task<IActionResult> Add(int id,int quantity=1,bool returnToMenu=false)
        =>AddCore(id,quantity,returnToMenu,false);

    private async Task<IActionResult> AddCore(int id,int quantity,bool returnToMenu,bool legacy) {
        if(!ModelState.IsValid)
            return legacy ? await QuantityError(id,"Quantity must be between 1 and 2147483647.") : BadRequest();
        try {
            var result=await shop.Add(UserId,id,quantity);
            if(result.Replaced) ClearCoupon();
            if(returnToMenu) return RedirectToAction("MenuItems","Home",new {restid=result.RestaurantId});
           TempData["Success"]="Cart updated. A cart contains items from one restaurant.";}
        catch(InvalidOperationException e){
            if(legacy) return await QuantityError(id,e.Message,quantity);
            TempData["Error"]=e.Message;
        }
        return RedirectToAction(nameof(Index));
    }
    private async Task<IActionResult> QuantityError(int id,string message,int quantity=1) {
        var item=await db.MenuItems.Include(x=>x.Restaurant).SingleOrDefaultAsync(x=>x.Id==id && x.IsAvailable);
        if(item==null)return NotFound();
        ViewBag.Quantity=Math.Max(1,quantity);
        ViewBag.QuantityError=message;
        return View("~/Areas/Customer/Views/Home/Details.cshtml",item);
    }
    [HttpPost] public async Task<IActionResult> Update(int id,int quantity) {
        var line=db.CartItems.Where(x=>x.Id==id&&x.UserId==UserId);
        if(quantity<1||!ModelState.IsValid) {TempData["Error"]="Quantity must be between 1 and 2147483647.";return RedirectToAction(nameof(Index));}
        if(await line.ExecuteUpdateAsync(s=>s.SetProperty(x=>x.Quantity,quantity))==0)return NotFound();
        return RedirectToAction(nameof(Index));
    }
    [HttpPost] public async Task<IActionResult> Remove(int id) {
        if(await db.CartItems.Where(x=>x.Id==id&&x.UserId==UserId).ExecuteDeleteAsync()==0)return NotFound();
        if(!await db.CartItems.AnyAsync(x=>x.UserId==UserId)) ClearCoupon();
        return RedirectToAction(nameof(Index));
    }
    [HttpGet] public async Task<IActionResult> Checkout(string? coupon=null) {
        coupon??=CurrentCoupon;
        try {ViewBag.Cart=await shop.GetCart(UserId,coupon);}
        catch(InvalidOperationException e){TempData["Error"]=e.Message;return RedirectToAction(nameof(Index));}
        if(((CartPage)ViewBag.Cart).TotalTooLarge || ((CartPage)ViewBag.Cart).Items.Count==0)return RedirectToAction(nameof(Index));
        var user=(await users.GetUserAsync(User))!;
        var key=ShopService.CheckoutKey(UserId,(CartPage)ViewBag.Cart);
        await RememberReview(key);
        return View(new CheckoutInput {Name=user.Name,Phone=user.PhoneNumber??"",Address=user.Address,Coupon=coupon,CheckoutKey=key});
    }
    [HttpPost] public async Task<IActionResult> PlaceOrder(string? checkoutKey,string? coupon) {
        // The original form only sent the antiforgery token.
        if(!Request.Form.ContainsKey("checkoutKey")) {
            checkoutKey=await ReviewedKey();
            coupon=CurrentCoupon;
        }
        var user=(await users.GetUserAsync(User))!;
        var input=new CheckoutInput {Name=user.Name,Phone=user.PhoneNumber??"",Address=user.Address,
            Coupon=coupon,CheckoutKey=checkoutKey??""};
        TryValidateModel(input);
        return await Checkout(input);
    }
    [HttpPost] public async Task<IActionResult> Checkout(CheckoutInput input) {
        if(ModelState.IsValid) {
            try {
                var review=Guid.TryParse(input.CheckoutKey,out _)?await ReviewedKey():null;
                var order=await shop.Checkout(UserId,input,review);
                ClearCoupon();
                return RedirectToAction("Details","Order",new {id=order.Id});
            }
            catch(InvalidOperationException e){ModelState.AddModelError("",e.Message);}
            catch(DbUpdateException){ModelState.AddModelError("","Your cart changed. Review your order history before trying again.");}
        }
        try { ViewBag.Cart=await shop.GetCart(UserId,input.Coupon); }
        catch(InvalidOperationException e) when(!string.IsNullOrWhiteSpace(input.Coupon)) {
            // A coupon can expire or fall below its minimum while the form is open.
            if(!ModelState.Values.Any(v=>v.Errors.Any(error=>error.ErrorMessage==e.Message)))
                ModelState.AddModelError("",e.Message);
            if(input.Coupon==CurrentCoupon) ClearCoupon();
            input.Coupon=null;
            ModelState.Remove(nameof(input.Coupon));
            ViewBag.Cart=await shop.GetCart(UserId);
        }
        var cart=(CartPage)ViewBag.Cart;
        if(cart.TotalTooLarge) return RedirectToAction(nameof(Index));
        if(cart.Items.Count>0) {
            input.CheckoutKey=ShopService.CheckoutKey(UserId,cart);
            ModelState.Remove(nameof(input.CheckoutKey));
            await RememberReview(input.CheckoutKey);
        }
        return View("Checkout",input);
    }

    [HttpPost("/Customer/CartItem/AddToCart/{id?}")]
    public Task<IActionResult> AddItem(int menuItemId,int count)=>AddCore(menuItemId,count,true,true);

    [HttpPost] public async Task<IActionResult> Change(int id,string operation) {
        await using var transaction=await db.Database.BeginTransactionAsync();
        var item=await db.CartItems.SingleOrDefaultAsync(x=>x.Id==id && x.UserId==UserId);
        if(item==null)return NotFound();
        var result=operation switch {
            "add" when item.Quantity<int.MaxValue=>await Update(id,item.Quantity+1),
            "minus" when item.Quantity>1=>await Update(id,item.Quantity-1),
            "minus" or "delete"=>await Remove(id),
            _=>BadRequest()
        };
        await transaction.CommitAsync();
        return result;
    }
}

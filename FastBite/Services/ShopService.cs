using System.Security.Cryptography;
using System.Text.Json;
using FastBite.Data;
using FastBite.Models;
using Microsoft.EntityFrameworkCore;
namespace FastBite.Services;
public class ShopService(ApplicationDbContext db, OrderMonitoring? monitor = null) {
    public Task<List<CartItem>> Items(string user) => db.CartItems.Include(x=>x.MenuItem).ThenInclude(x=>x.Restaurant).Where(x=>x.UserId==user).OrderBy(x=>x.Id).ToListAsync();
    public async Task<(bool Replaced,int RestaurantId)> Add(string user,int itemId,int quantity) {
        if(quantity<1) throw new InvalidOperationException("Quantity must be at least 1.");
        await using var transaction=await db.Database.BeginTransactionAsync();
        var item=await db.MenuItems.SingleOrDefaultAsync(x=>x.Id==itemId&&x.IsAvailable) ?? throw new InvalidOperationException("This item is unavailable.");
        var cart=await Items(user);
        var replaced=cart.Any(x=>x.MenuItem.RestaurantId!=item.RestaurantId);
        if(replaced) {db.CartItems.RemoveRange(cart);cart=[];}
        var line=cart.SingleOrDefault(x=>x.MenuItemId==itemId);
        if(line==null) db.CartItems.Add(new CartItem {UserId=user,MenuItemId=itemId,Quantity=quantity});
        else {if(line.Quantity>int.MaxValue-quantity) throw new InvalidOperationException("Maximum quantity is 2147483647.");line.Quantity+=quantity;}
        await db.SaveChangesAsync(); await transaction.CommitAsync();
        return (replaced,item.RestaurantId);
    }
    public async Task<long> Discount(string? code,long subtotal) {
        if(string.IsNullOrWhiteSpace(code)) return 0;
        code=code.Trim().ToUpperInvariant();
        var offer=await db.Offers.Where(x=>x.Code==code&&x.IsActive)
            .Select(x=>new {x.MinimumInPaise,x.Value,x.IsPercentage}).SingleOrDefaultAsync() ?? throw new InvalidOperationException("Coupon is invalid or inactive.");
        if(subtotal<offer.MinimumInPaise) throw new InvalidOperationException($"Minimum order for this coupon is ₹{offer.MinimumInPaise/100m:0.00}.");
        return CalculateDiscount(subtotal,offer.Value,offer.IsPercentage);
    }
    public static long CalculateDiscount(long subtotal,decimal value,bool percentage) {
        if(subtotal<0||value<0||(percentage&&value>100)) throw new InvalidOperationException("Invalid discount.");
        // Round the discount once, in paise, before subtracting it from the total.
        var amount=percentage ? subtotal*value/100m : value;
        return Math.Min(subtotal,decimal.ToInt64(decimal.Round(amount,0,MidpointRounding.ToEven)));
    }
    public async Task<CartPage> GetCart(string user,string? code=null) {
        var items=await Items(user);
        var sum=items.Sum(x=>(decimal)x.Quantity*x.MenuItem.PriceInPaise);
        if(sum>long.MaxValue) return new CartPage(items,0,0,null){TotalTooLarge=true};
        var subtotal=(long)sum;
        return new(items,subtotal,await Discount(code,subtotal),code);
    }
    // SQLite gives each new line a fresh ID, even when a customer repeats the same order.
    public static string CheckoutKey(string user,CartPage cart) {
        // Structured fields keep punctuation in dish names and descriptions unambiguous.
        var lines=cart.Items.OrderBy(x=>x.Id).Select(x=>new {
            x.Id,x.MenuItemId,x.Quantity,x.MenuItem.PriceInPaise,x.MenuItem.Name,x.MenuItem.Description
        });
        var coupon=cart.Coupon?.Trim().ToUpperInvariant();
        var snapshot=JsonSerializer.SerializeToUtf8Bytes(new {user,lines,cart.Discount,cart.Total,coupon});
        return "cart-"+Convert.ToHexString(SHA256.HashData(snapshot));
    }

    public async Task<Order> Checkout(string user,CheckoutInput input,string? reviewedKey) {
        // Older clients also submit independent GUIDs as idempotency keys.
        var versioned=input.CheckoutKey.StartsWith("cart-",StringComparison.Ordinal);
        if(!versioned && !Guid.TryParse(input.CheckoutKey,out _)) throw new InvalidOperationException("Please reopen checkout.");
        await using var transaction=await db.Database.BeginTransactionAsync();
        var existing=await db.Orders.SingleOrDefaultAsync(x=>x.CheckoutKey==input.CheckoutKey);
        if(existing!=null) {
            if(existing.UserId!=user) throw new InvalidOperationException("Invalid checkout request.");
            if(await db.CartItems.AnyAsync(x=>x.UserId==user))
                throw new InvalidOperationException("Your cart changed. Review it before ordering again.");
            return existing;
        }
        var cart=await GetCart(user,input.Coupon);
        if((versioned ? input.CheckoutKey : reviewedKey)!=CheckoutKey(user,cart))
            throw new InvalidOperationException("Your cart changed. Review the current items and total before ordering.");
        if(cart.TotalTooLarge) throw new InvalidOperationException("Reduce quantities before checkout.");
        if(cart.Items.Count==0) throw new InvalidOperationException("Your cart is empty.");
        if(cart.HasUnavailableItems||cart.Items.Select(x=>x.MenuItem.RestaurantId).Distinct().Count()!=1) throw new InvalidOperationException("Your cart has changed. Please review it.");
        var email=await db.Users.Where(u=>u.Id==user).Select(u=>u.Email).SingleAsync();
        var order=new Order {UserId=user,Email=email,RestaurantId=cart.Items[0].MenuItem.RestaurantId,Name=input.Name.Trim(),Phone=input.Phone.Trim(),Address=input.Address.Trim(),SubtotalInPaise=cart.Subtotal,DiscountInPaise=cart.Discount,OfferCode=input.Coupon?.Trim().ToUpperInvariant(),CheckoutKey=input.CheckoutKey,
            Lines=cart.Items.Select(x=>new OrderLine {MenuItemId=x.MenuItemId,Description=x.MenuItem.Description,Name=x.MenuItem.Name,Quantity=x.Quantity,UnitPriceInPaise=x.MenuItem.PriceInPaise}).ToList()};
        db.Orders.Add(order);db.CartItems.RemoveRange(cart.Items);
        await db.SaveChangesAsync();await transaction.CommitAsync();
        monitor?.Committed(order);
        return order;
    }
    public static bool OwnerTransition(string from,string to) =>
        (from==Statuses.Pending&&to==Statuses.Approved)||(from==Statuses.Approved&&to==Statuses.Ready)||((from==Statuses.Pending||from==Statuses.Approved)&&to==Statuses.Cancelled);
}

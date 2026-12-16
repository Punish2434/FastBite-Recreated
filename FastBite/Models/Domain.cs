using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Identity;
namespace FastBite.Models;
public static class Roles {
    public const string Admin="ADMIN", Customer="Customer", Owner="RestaurantOwner", Delivery="DeliveryPerson";
    public static readonly string[] All = [Admin, Customer, Owner, Delivery];
}
public static class Statuses {
    internal const string LegacyPending="Order Placed and  Pending Confirmation at Restaurant";
    internal const string LegacyPickedUp="Order Picked by delivery Person";
    internal static string Normalize(string status) => status switch {
        LegacyPending => Pending,
        LegacyPickedUp => PickedUp,
        _ => status
    };
    public const string Pending="Order Placed and Pending Confirmation at Restaurant", Approved="Order Approved and Food is being Prepared", Ready="Order Ready for Pickup", Assigned="Delivery Person Assigned", PickedUp="Order Picked by Delivery Person", Delivered="Order Delivered", Cancelled="Order Cancelled";
}
public class ApplicationUser : IdentityUser {
    public bool HasAdminLock(TimeSpan temporaryDuration) =>
        LockoutEnabled && LockoutEnd>DateTimeOffset.UtcNow.Add(temporaryDuration);
    [Required, StringLength(100)] public string Name {get;set;}="";
    [StringLength(300)] public string Address {get;set;}="";
}
public class Category {
    public int Id {get;set;}
    [Required, StringLength(80)] public string Name {get;set;}="";
}
public class SubCategory {
    public int Id {get;set;}
    [Required, StringLength(80)] public string Name {get;set;}="";
    [Range(1,int.MaxValue)] public int CategoryId {get;set;}
    public Category? Category {get;set;}
}
public class Restaurant {
    public int Id {get;set;}
    [Required, StringLength(100)] public string Name {get;set;}="";
    [Required, StringLength(300)] public string Address {get;set;}="";
    public string? OwnerId {get;set;} // Null only for a closed restaurant retained for order history.
    public ApplicationUser? Owner {get;set;}
    public string ImageUrl {get;set;}="/images/food.svg";
}
public class MenuItem {
    public int Id {get;set;}
    [Required, StringLength(100)] public string Name {get;set;}="";
    [StringLength(1000)] public string Description {get;set;}="";
    [Range(1,10000000)] public int PriceInPaise {get;set;}
    public int RestaurantId {get;set;}
    public Restaurant? Restaurant {get;set;}
    public int CategoryId {get;set;}
    public Category? Category {get;set;}
    public int SubCategoryId {get;set;}
    public SubCategory? SubCategory {get;set;}
    public string ImageUrl {get;set;}="/images/food.svg";
    public bool IsAvailable {get;set;}=true;
}
public class Offer {
    public byte[]? Picture {get;set;}
    public int Id {get;set;}
    [Required] public string Code {get;set;}="";
    public bool IsPercentage {get;set;}
    [Range(typeof(decimal),"0.01","10000000")] public decimal Value {get;set;}
    [Range(0,100000000)] public int MinimumInPaise {get;set;}
    public bool IsActive {get;set;}=true;
}
public class CartItem {
    public int Id {get;set;}
    public string UserId {get;set;}="";
    public int MenuItemId {get;set;}
    public MenuItem MenuItem {get;set;}=null!;
    [Range(1,int.MaxValue)] public int Quantity {get;set;}
}
public class Order {
    public int Id {get;set;}
    public string UserId {get;set;}="";
    public int RestaurantId {get;set;}
    public Restaurant Restaurant {get;set;}=null!;
    public string? DeliveryPersonId {get;set;}
    public string Status {get;set;}=Statuses.Pending;
    public DateTime CreatedUtc {get;set;}=DateTime.UtcNow;
    public string Name {get;set;}="";
    public string Phone {get;set;}="";
    public string Address {get;set;}="";
    public string? Email {get;set;}
    public long SubtotalInPaise {get;set;}
    public long DiscountInPaise {get;set;}
    public long TotalInPaise => SubtotalInPaise-DiscountInPaise;
    public string? OfferCode {get;set;}
    public string CheckoutKey {get;set;}="";
    public int Version {get;set;}
    public List<OrderLine> Lines {get;set;}=[];
}
public class OrderLine {
    public int Id {get;set;}
    public int OrderId {get;set;}
    // Historical values remain available even if the menu item is later removed.
    public int? MenuItemId {get;set;}
    public string? Description {get;set;}
    public string Name {get;set;}="";
    public int UnitPriceInPaise {get;set;}
    public int Quantity {get;set;}
}

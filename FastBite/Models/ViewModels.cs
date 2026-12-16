using System.ComponentModel.DataAnnotations;
namespace FastBite.Models;
public class RegisterInput {
    [Required,StringLength(100)] public string Name {get;set;}="";
    [Required,EmailAddress] public string Email {get;set;}="";
    [Required(ErrorMessage="Enter a phone number to complete registration."),Phone] public string PhoneNumber {get;set;}="";
    [Required(ErrorMessage="Enter an address to complete registration."),StringLength(300)] public string Address {get;set;}="";
    [Required,MinLength(8,ErrorMessage="Choose a password of at least 8 characters."),DataType(DataType.Password)] public string Password {get;set;}="";
    [Compare(nameof(Password)),DataType(DataType.Password)] public string ConfirmPassword {get;set;}="";
    public string Role {get;set;}=Roles.Customer;
}
public class LoginInput {
    [Required,EmailAddress] public string Email {get;set;}="";
    [Required,DataType(DataType.Password)] public string Password {get;set;}="";
    public bool RememberMe {get;set;}
}
public class CheckoutInput {
    [Required,StringLength(100)] public string Name {get;set;}="";
    [Required,Phone] public string Phone {get;set;}="";
    [Required,StringLength(300)] public string Address {get;set;}="";
    public string? Coupon {get;set;}
    [Required] public string CheckoutKey {get;set;}="";
}
public record CartPage(List<CartItem> Items,long Subtotal,long Discount,string? Coupon) {
    public bool TotalTooLarge {get;init;}
    public long Total=>Subtotal-Discount;
    public bool HasUnavailableItems=>Items.Any(line=>!line.MenuItem.IsAvailable);
}
public record DeliveryRow(int Id,int Version,string Status,string RestaurantName,string Pickup,
    string? Name,string? Address,string? Phone);
public record MenuPage(Restaurant Restaurant,List<MenuItem> Items,List<Category> Categories,int? CategoryId);
public record Field(string Name,string Label,string Value="",string Type="text",List<Choice>? Choices=null,string? HtmlId=null,string? Min=null,string? Max=null);
public record Choice(string Value,string Text) { public int? CategoryId {get;init;} }
public record EditPage(string Title,string Action,List<Field> Fields,string BackUrl,bool Upload=false,string? PreviewUrl=null);
public record TableRow(int Id,List<string> Cells);
public record TablePage(string Title,List<string> Headers,List<TableRow> Rows,string CreateUrl,string EditBase,string DeleteUrl);

public record DeletePage(int Id,string Name,string Root);

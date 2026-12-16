using System.Security.Claims;
using System.ComponentModel.DataAnnotations;
using System.Globalization;
using FastBite.Data;
using FastBite.Models;
using FastBite.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
namespace FastBite.Areas.Admin.Controllers;
public class MenuInput {
    public int Id {get;set;} public int RestaurantId {get;set;}
    [Required,StringLength(100)] public string Name {get;set;}="";
    [StringLength(1000)] public string? Description {get;set;}
    public const string MinPrice="0.01", MaxPrice="100000";
    [Range(typeof(decimal),MinPrice,MaxPrice)] public decimal Price {get;set;}
    public int CategoryId {get;set;} public int SubCategoryId {get;set;}
    public bool? IsAvailable {get;set;}
}
[Area("Admin"),Authorize(Roles=Roles.Owner)]
public class MenuItemController(ApplicationDbContext db,ImageService images):AdminBase {
    string UserId=>User.FindFirstValue(ClaimTypes.NameIdentifier)!;
    const string Root="/Admin/MenuItem";
    Task<bool> Owns(int id)=>db.Restaurants.AnyAsync(x=>x.Id==id&&x.OwnerId==UserId);
    public async Task<IActionResult> Index(int restaurantId,int? restid=null) {
        restaurantId=restid??restaurantId;
        if(!await Owns(restaurantId))return NotFound();
        var items=await db.MenuItems.Where(x=>x.RestaurantId==restaurantId).OrderBy(x=>x.Id).ToListAsync();
        return Table(new("Menu items",["Name","Price","Available"],items.Select(x=>new TableRow(x.Id,[x.Name,$"₹{x.PriceInPaise/100m:0.00}",x.IsAvailable?"Yes":"No"])).ToList(),Root+"/Create?restaurantId="+restaurantId,Root+"/Edit/",Root+"/Delete"));
    }
    public async Task<IActionResult> Create(int restaurantId,int? restid=null) {
        restaurantId=restid??restaurantId;
        return !await Owns(restaurantId)?NotFound():Editor(await Form(new(){RestaurantId=restaurantId}));
    }
    public async Task<IActionResult> Edit(int id) {
        var x=await db.MenuItems.FindAsync(id);if(x==null||!await Owns(x.RestaurantId))return NotFound();
        return Editor(await Form(new(){Id=x.Id,RestaurantId=x.RestaurantId,Name=x.Name,Description=x.Description,Price=x.PriceInPaise/100m,CategoryId=x.CategoryId,SubCategoryId=x.SubCategoryId,IsAvailable=x.IsAvailable}));
    }
    async Task<EditPage> Form(MenuInput x)=>new("Menu item",Root+"/Save",[
        new("Id","",x.Id.ToString(),"hidden"),new("RestaurantId","",x.RestaurantId.ToString(),"hidden"),new("Name","Name",x.Name,HtmlId:"MenuItem_Name"),new("Description","Description",x.Description??"","textarea",HtmlId:"MenuItem_description"),new("Price","Price (₹)",x.Price==0?"":x.Price.ToString(CultureInfo.InvariantCulture),"number",HtmlId:"MenuItem_price",Min:MenuInput.MinPrice,Max:MenuInput.MaxPrice),
        new("CategoryId","Category",x.CategoryId.ToString(),"select",await db.Categories.OrderBy(c=>c.Id).Select(c=>new Choice(c.Id.ToString(),c.Name)).ToListAsync()),
        new("SubCategoryId","Subcategory",x.SubCategoryId.ToString(),"select",await db.SubCategories.OrderBy(c=>c.Id).Select(c=>new Choice(c.Id.ToString(),c.Name){CategoryId=c.CategoryId}).ToListAsync()),
        new("IsAvailable","Available",(x.IsAvailable??true).ToString(),"checkbox"),new("image","Image (PNG/JPEG, up to 2 MB)","","file")],Root+"?restaurantId="+x.RestaurantId,true);
    [HttpPost] public async Task<IActionResult> Save(MenuInput input,IFormFile? image) {
        if(!await Owns(input.RestaurantId))return NotFound();
        if(!await db.SubCategories.AnyAsync(x=>x.Id==input.SubCategoryId&&x.CategoryId==input.CategoryId))ModelState.AddModelError("SubCategoryId","Subcategory must belong to the selected category.");
        if(input.Price!=decimal.Round(input.Price,2))ModelState.AddModelError("Price","Use at most two decimal places.");
        var x=input.Id==0?new MenuItem {RestaurantId=input.RestaurantId}:await db.MenuItems.SingleOrDefaultAsync(x=>x.Id==input.Id&&x.RestaurantId==input.RestaurantId);if(x==null)return NotFound();
        // Older forms omit availability, including when redisplaying an invalid edit.
        input.IsAvailable??=x.IsAvailable;
        if(!ModelState.IsValid)return Editor(await Form(input));
        var previous=x.ImageUrl;
        try{x.ImageUrl=await images.Save(image)??x.ImageUrl;}catch(InvalidOperationException e){ModelState.AddModelError("",e.Message);return Editor(await Form(input));}
        x.Name=input.Name.Trim();x.Description=input.Description?.Trim()??"";x.PriceInPaise=(int)(input.Price*100);x.CategoryId=input.CategoryId;x.SubCategoryId=input.SubCategoryId;x.IsAvailable=input.IsAvailable.Value;
        if(input.Id==0)db.MenuItems.Add(x);
        var saved=await Save(db);
        if(previous!=x.ImageUrl) await images.RemoveIfUnusedAsync(saved?previous:x.ImageUrl);
        if(!saved) return Editor(await Form(input));
        return Redirect(Root+"?restaurantId="+input.RestaurantId);
    }
    [HttpPost] public async Task<IActionResult> Delete(int id){var x=await db.MenuItems.FindAsync(id);if(x==null||!await Owns(x.RestaurantId))return NotFound();return await DeleteRecord<MenuItem>(db,id,Root+"?restaurantId="+x.RestaurantId,images);}

    [HttpPost("/Admin/MenuItem/Create"),HttpPost("/Admin/MenuItem/Edit/{id?}")]
    public Task<IActionResult> LegacySave([Bind(Prefix="MenuItem")] MenuInput input,IFormFile? image) {
        if(!ValidLegacyId(Root,input.Id,"MenuItem.Id")) return Task.FromResult<IActionResult>(BadRequest());
        return Save(input,image);
    }
}

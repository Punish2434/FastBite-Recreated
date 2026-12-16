using System.Security.Claims;
using FastBite.Data;
using FastBite.Models;
using FastBite.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
namespace FastBite.Areas.Admin.Controllers;
[Area("Admin"),Authorize(Roles=Roles.Owner)]
public class RestaurantController(ApplicationDbContext db,ImageService images):AdminBase {
    string UserId=>User.FindFirstValue(ClaimTypes.NameIdentifier)!;
    const string Root="/Admin/Restaurant";
    public async Task<IActionResult> Index()=>View(await db.Restaurants.Where(x=>x.OwnerId==UserId).OrderBy(x=>x.Id).ToListAsync());
    public IActionResult Create()=>Editor(Form(new()));
    public async Task<IActionResult> Edit(int id){var x=await db.Restaurants.SingleOrDefaultAsync(x=>x.Id==id&&x.OwnerId==UserId);return x==null?NotFound():Editor(Form(x));}
    EditPage Form(Restaurant x)=>new("Restaurant",Root+"/Save",[new("Id","",x.Id.ToString(),"hidden"),new("Name","Name",x.Name,HtmlId:"RestaurantName"),new("Address","Address",x.Address),new("image","Image (PNG/JPEG, up to 2 MB)","","file")],Root,true);
    [HttpPost] public async Task<IActionResult> Save(Restaurant input,IFormFile? image) {
        var x=input.Id==0?new Restaurant {OwnerId=UserId}:await db.Restaurants.SingleOrDefaultAsync(x=>x.Id==input.Id&&x.OwnerId==UserId);if(x==null)return NotFound();
        if(!ModelState.IsValid)return Editor(Form(input));
        var previous=x.ImageUrl;
        try{x.ImageUrl=await images.Save(image)??x.ImageUrl;}catch(InvalidOperationException e){ModelState.AddModelError("",e.Message);return Editor(Form(input));}
        x.Name=input.Name.Trim();x.Address=input.Address.Trim();if(input.Id==0)db.Restaurants.Add(x);
        var saved=await Save(db);
        if(previous!=x.ImageUrl) await images.RemoveIfUnusedAsync(saved?previous:x.ImageUrl);
        if(!saved) return Editor(Form(input));
        return Redirect(Root);
    }
    [HttpPost] public async Task<IActionResult> Delete(int id){if(!await db.Restaurants.AnyAsync(x=>x.Id==id&&x.OwnerId==UserId))return NotFound();return await DeleteRecord<Restaurant>(db,id,Root,images);}

    [HttpPost("/Admin/Restaurant/Create"),HttpPost("/Admin/Restaurant/Edit/{id?}")]
    public Task<IActionResult> LegacySave(int id,string restaurantName,string address,IFormFile? image) {
        if(!ValidLegacyId(Root,id)) return Task.FromResult<IActionResult>(BadRequest());
        var input=new Restaurant {Id=id,Name=restaurantName??"",Address=address??""};
        TryValidateModel(input);
        return Save(input,image);
    }
}

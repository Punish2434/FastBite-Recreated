using FastBite.Data;
using FastBite.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
namespace FastBite.Areas.Customer.Controllers;
[Area("Customer")]
public class HomeController(ApplicationDbContext db) : Controller {
    [HttpGet] public IActionResult Privacy()=>View();
    public async Task<IActionResult> Index()=>View(await db.Restaurants.AsNoTracking().Where(r=>r.OwnerId!=null).OrderBy(x=>x.Id).ToListAsync());
    public IActionResult MenuItems(int restid,int? categoryId)=>RedirectToAction(nameof(Menu),new {id=restid,categoryId});
    public async Task<IActionResult> Menu(int id,int? categoryId) {
        var restaurant=await db.Restaurants.SingleOrDefaultAsync(r=>r.Id==id && r.OwnerId!=null);if(restaurant==null)return NotFound();
        var items=db.MenuItems.Where(x=>x.RestaurantId==id&&x.IsAvailable);
        var categories=await db.Categories.Where(c=>items.Any(i=>i.CategoryId==c.Id))
            .OrderBy(c=>c.Id).ToListAsync();
        if(categoryId!=null) items=items.Where(x=>x.CategoryId==categoryId);
        return View(new MenuPage(restaurant,await items.OrderBy(x=>x.CategoryId).ThenBy(x=>x.Id).ToListAsync(),categories,categoryId));
    }
    [Authorize,HttpGet("/Customer/CartItem/AddToCart/{id?}")]
    public IActionResult AddToCart(int id)=>RedirectToAction(nameof(Details),new {id});
    public async Task<IActionResult> Details(int id,int quantity=1) {
        if(!ModelState.IsValid || quantity<1) return BadRequest();
        ViewBag.Quantity=quantity;
        var item=await db.MenuItems.Include(x=>x.Restaurant).SingleOrDefaultAsync(x=>x.Id==id&&x.IsAvailable);
        return item==null?NotFound():View(item);
    }
}

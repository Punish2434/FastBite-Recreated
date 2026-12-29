using System.Security.Claims;
using FastBite.Data;
using FastBite.Models;
using FastBite.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
namespace FastBite.Areas.Customer.Controllers;
[Area("Customer"),Authorize]
public class OrderController(ApplicationDbContext db, OrderMonitoring? monitor = null):Controller {
    string UserId=>User.FindFirstValue(ClaimTypes.NameIdentifier)!;
    IQueryable<Order> Query=>db.Orders.Include(x=>x.Restaurant).Include(x=>x.Lines);
    public IActionResult MyOrders()=>RedirectToAction(nameof(Index));
    public async Task<IActionResult> ConfirmOrder(int id) {
        var order=await Query.SingleOrDefaultAsync(x=>x.Id==id && x.UserId==UserId);
        return order==null ? NotFound() : View(nameof(Details),order);
    }
    public async Task<IActionResult> Index()=>View(await Query.Where(x=>x.UserId==UserId).OrderByDescending(x=>x.CreatedUtc).ThenByDescending(x=>x.Id).ToListAsync());
    public async Task<IActionResult> Details(int id) {
        var o=await Query.SingleOrDefaultAsync(x=>x.Id==id);if(o==null)return NotFound();
        if(o.UserId!=UserId&&o.Restaurant.OwnerId!=UserId&&o.DeliveryPersonId!=UserId&&!User.IsInRole(Roles.Admin))return Forbid();
        return View(o);
    }
    [Authorize(Roles=Roles.Owner)]
    public Task<IActionResult> PendingRestaurantOrderDetails(int restid)=>Manage(restid);

    [Authorize(Roles=Roles.Owner)]
    public async Task<IActionResult> Manage(int? restid=null) {
        var orders=Query.Where(x=>x.Restaurant.OwnerId==UserId &&
            (x.Status==Statuses.Pending||x.Status==Statuses.LegacyPending||x.Status==Statuses.Approved));
        if(restid.HasValue) {
            if(!await db.Restaurants.AnyAsync(r=>r.Id==restid&&r.OwnerId==UserId)) return NotFound();
            orders=orders.Where(x=>x.RestaurantId==restid);
            ViewBag.RestaurantId=restid;
        }
        return View("Manage",await orders.OrderBy(x=>x.CreatedUtc).ThenBy(x=>x.Id).ToListAsync());
    }
    private bool ValidVersion(int? version) =>
        ModelState.IsValid && version is >= 0 && Request.HasFormContentType && Request.Form["version"].Count==1;

    [Authorize(Roles=Roles.Owner),HttpPost] public Task<IActionResult> Transition(int id,string status,[FromForm] int? version,int? restid=null) {
        if(!ValidVersion(version))return Task.FromResult<IActionResult>(BadRequest());
        return ApplyTransition(id,status,version,restid);
    }

    // Only the original ChangeStatus form omits the version.
    private async Task<IActionResult> ApplyTransition(int id,string? status,int? version,int? restid) {
        IActionResult Back()=>restid.HasValue
            ? RedirectToAction(nameof(PendingRestaurantOrderDetails),new {restid})
            : RedirectToAction(nameof(Manage));
        var o=await db.Orders.Include(x=>x.Restaurant).SingleOrDefaultAsync(x=>x.Id==id&&x.Restaurant.OwnerId==UserId&&(!restid.HasValue||x.RestaurantId==restid));if(o==null)return NotFound();
        if(status==null || (version.HasValue && o.Version!=version) || !ShopService.OwnerTransition(o.Status,status)){
            if(!version.HasValue) return BadRequest();
            TempData["Error"]="Order changed or transition is invalid.";return Back();}
        o.Status=status;o.Version++;
        try {
            await db.SaveChangesAsync();
            monitor?.Committed(o);
        } catch(DbUpdateConcurrencyException){
            if(!version.HasValue) return BadRequest();
            TempData["Error"]="Another request updated this order. Refresh and try again.";}
        return Back();
    }
    [Authorize(Roles=Roles.Delivery),ResponseCache(NoStore=true,Location=ResponseCacheLocation.None)]
    public async Task<IActionResult> Delivery() {
        var rows=await db.Orders
            .Where(x=>(x.Status==Statuses.Ready && x.DeliveryPersonId==null) ||
                (x.DeliveryPersonId==UserId && (x.Status==Statuses.Assigned || x.Status==Statuses.PickedUp || x.Status==Statuses.LegacyPickedUp)))
            .OrderBy(x=>x.CreatedUtc).ThenBy(x=>x.Id)
            .Select(x=>new DeliveryRow(x.Id,x.Version,x.Status,x.Restaurant.Name,x.Restaurant.Address,
                x.DeliveryPersonId==UserId ? x.Name : null,
                x.DeliveryPersonId==UserId ? x.Address : null,
                x.DeliveryPersonId==UserId ? x.Phone : null))
            .ToListAsync();
        return View(rows);
    }
    [Authorize(Roles=Roles.Delivery),HttpPost] public async Task<IActionResult> Deliver(int id,[FromForm] int? version) {
        if(!ValidVersion(version))return BadRequest();
        var o=await db.Orders.FindAsync(id);if(o==null)return NotFound();
        if(o.Version!=version)return Conflict("Order changed. Refresh the page.");
        if(o.Status==Statuses.Ready&&o.DeliveryPersonId==null){o.DeliveryPersonId=UserId;o.Status=Statuses.Assigned;}
        else if(o.DeliveryPersonId==UserId&&o.Status==Statuses.Assigned)o.Status=Statuses.PickedUp;
        else if(o.DeliveryPersonId==UserId&&o.Status==Statuses.PickedUp)o.Status=Statuses.Delivered;
        else return Forbid();
        o.Version++;try {
            await db.SaveChangesAsync();
            monitor?.Committed(o);
        } catch(DbUpdateConcurrencyException){TempData["Error"]="This delivery was updated by someone else.";}
        return RedirectToAction(nameof(Delivery));
    }

    [Authorize(Roles=Roles.Owner),HttpPost]
    public async Task<IActionResult> ChangeStatus(int id,int restid,string operation) {
        var status=operation switch {"accept"=>Statuses.Approved,"ready"=>Statuses.Ready,"cancel"=>Statuses.Cancelled,_=>null};
        return await ApplyTransition(id,status,null,restid);
    }
}

using FastBite.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
namespace FastBite.Areas.Admin.Controllers;
public abstract class AdminBase:Controller {
    // Keep a missing form ID distinct from an ID supplied by routing.
    protected bool ValidLegacyId(string root, int boundId, string field="Id") {
        var values=Request.Form[field];
        if(values.Count>1 || (values.Count==1 && (!int.TryParse(values[0],out var posted) || posted!=boundId)))
            return false;
        if(Request.Path.StartsWithSegments(root+"/Create"))
            return boundId==0;
        if(values.Count!=1 || boundId<=0) return false;
        return !RouteData.Values.TryGetValue("id",out var routeId)
            || (int.TryParse(routeId?.ToString(),out var id) && id==boundId);
    }
    protected IActionResult Table(TablePage page)=>View("~/Views/Shared/Table.cshtml",page);
    protected IActionResult Editor(EditPage page)=>View("~/Views/Shared/Editor.cshtml",page);
    protected async Task<bool> Save(DbContext db) {
        try{await db.SaveChangesAsync();return true;}
        catch(DbUpdateException){ModelState.AddModelError("","Cannot save: a duplicate or referenced record exists.");return false;}
    }
    protected async Task<IActionResult> DeleteRecord<T>(DbContext db,int id,string redirect,FastBite.Services.ImageService? images=null) where T:class {
        var item=await db.Set<T>().FindAsync(id);if(item==null)return NotFound();
        db.Remove(item);if(!await Save(db))TempData["Error"]="This record is still in use and cannot be deleted.";
        else if(images!=null) await images.RemoveIfUnusedAsync(item switch {
            MenuItem m=>m.ImageUrl, Restaurant r=>r.ImageUrl, _=>null
        });
        return Redirect(redirect);
    }
}

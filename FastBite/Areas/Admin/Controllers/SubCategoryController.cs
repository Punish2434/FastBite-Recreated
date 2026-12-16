using FastBite.Data;
using FastBite.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
namespace FastBite.Areas.Admin.Controllers;
[Area("Admin"),Authorize(Roles=Roles.Admin)]
public class SubCategoryController(ApplicationDbContext db):AdminBase {
    const string Root="/Admin/SubCategory";
    public async Task<IActionResult> Index()=>Table(new("Subcategories",["Name","Category"],await db.SubCategories.Include(x=>x.Category).OrderBy(x=>x.Id).Select(x=>new TableRow(x.Id,new List<string>{x.Name,x.Category!.Name})).ToListAsync(),Root+"/Create",Root+"/Edit/",Root+"/Delete"));
    public async Task<IActionResult> Create()=>Editor(await Form(new()));
    public async Task<IActionResult> Edit(int id){var x=await db.SubCategories.FindAsync(id);return x==null?NotFound():Editor(await Form(x));}
    async Task<EditPage> Form(SubCategory x)=>new("Subcategory",Root+"/Save",[new("Id","",x.Id.ToString(),"hidden"),new("Name","Subcategory name",x.Name,HtmlId:"subCategory_Name"),new("CategoryId","Category",x.CategoryId.ToString(),"select",await db.Categories.OrderBy(c=>c.Id).Select(c=>new Choice(c.Id.ToString(),c.Name)).ToListAsync(),"ddCategoryList")],Root);
    [HttpPost] public async Task<IActionResult> Save(SubCategory input) {
        if(!await db.Categories.AnyAsync(x=>x.Id==input.CategoryId))ModelState.AddModelError("CategoryId","Choose an existing category.");
        if(ModelState.IsValid && await db.SubCategories.AnyAsync(s=>s.Id!=input.Id &&
            s.CategoryId==input.CategoryId && s.Name==input.Name.Trim()))
            ModelState.AddModelError(nameof(input.Name),"Subcategory already exists in this category.");
        if(!ModelState.IsValid)return Editor(await Form(input));
        var x=input.Id==0?new SubCategory():await db.SubCategories.FindAsync(input.Id);if(x==null)return NotFound();
        if(input.Id!=0 && x.CategoryId!=input.CategoryId && await db.MenuItems.AnyAsync(i=>i.SubCategoryId==x.Id)) {
            ModelState.AddModelError(nameof(input.CategoryId),"Cannot move a subcategory used by menu items.");
            return Editor(await Form(input));
        }
        x.Name=input.Name.Trim();x.CategoryId=input.CategoryId;
        if(input.Id==0)db.SubCategories.Add(x);if(!await Save(db))return Editor(await Form(input));return Redirect(Root);
    }
    [HttpPost] public Task<IActionResult> Delete(int id)=>DeleteRecord<SubCategory>(db,id,Root);

    [HttpGet,ActionName("Delete")] public async Task<IActionResult> ConfirmDelete(int id) {
        var item=await db.Set<SubCategory>().FindAsync(id);
        return item==null?NotFound():View("~/Views/Shared/ConfirmDelete.cshtml",new DeletePage(id,item.Name,Root));
    }

    [HttpPost("/Admin/SubCategory/Create"),HttpPost("/Admin/SubCategory/Edit/{id?}")]
    public Task<IActionResult> LegacySave([Bind(Prefix="subCategory")] SubCategory input) {
        if(!ValidLegacyId(Root,input.Id,"subCategory.Id")) return Task.FromResult<IActionResult>(BadRequest());
        return Save(input);
    }
}

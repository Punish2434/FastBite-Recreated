using FastBite.Data;
using FastBite.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
namespace FastBite.Areas.Admin.Controllers;
[Area("Admin"),Authorize(Roles=Roles.Admin)]
public class CategoryController(ApplicationDbContext db):AdminBase {
    const string Root="/Admin/Category";
    public async Task<IActionResult> Index()=>Table(new("Categories",["Name"],await db.Categories.OrderBy(x=>x.Id).Select(x=>new TableRow(x.Id,new List<string>{x.Name})).ToListAsync(),Root+"/Create",Root+"/Edit/",Root+"/Delete"));
    public IActionResult Create()=>Editor(Form(new()));
    public async Task<IActionResult> Edit(int id){var x=await db.Categories.FindAsync(id);return x==null?NotFound():Editor(Form(x));}
    EditPage Form(Category x)=>new("Category",Root+"/Save",[new("Id","",x.Id.ToString(),"hidden"),new("Name","Category name",x.Name)],Root);
    [HttpPost] public async Task<IActionResult> Save(Category input) {
        if(ModelState.IsValid && await db.Categories.AnyAsync(c=>c.Id!=input.Id && c.Name==input.Name.Trim()))
            ModelState.AddModelError(nameof(input.Name),"Category already exists.");
        if(!ModelState.IsValid)return Editor(Form(input));
        var x=input.Id==0?new Category():await db.Categories.FindAsync(input.Id);if(x==null)return NotFound();x.Name=input.Name.Trim();
        if(input.Id==0)db.Categories.Add(x);if(!await Save(db))return Editor(Form(input));return Redirect(Root);
    }
    [HttpPost] public Task<IActionResult> Delete(int id)=>DeleteRecord<Category>(db,id,Root);

    [HttpGet,ActionName("Delete")] public async Task<IActionResult> ConfirmDelete(int id) {
        var item=await db.Set<Category>().FindAsync(id);
        return item==null?NotFound():View("~/Views/Shared/ConfirmDelete.cshtml",new DeletePage(id,item.Name,Root));
    }

    [HttpPost("/Admin/Category/Create"),HttpPost("/Admin/Category/Edit/{id?}")]
    public Task<IActionResult> LegacySave(Category input) {
        if(!ValidLegacyId(Root,input.Id)) return Task.FromResult<IActionResult>(BadRequest());
        return Save(input);
    }
}

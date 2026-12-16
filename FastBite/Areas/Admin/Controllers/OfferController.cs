using FastBite.Data;
using FastBite.Services;
using FastBite.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
namespace FastBite.Areas.Admin.Controllers;
[Area("Admin"),Authorize(Roles=Roles.Admin)]
public class OfferController(ApplicationDbContext db):AdminBase {
    const string Root="/Admin/Offer";
    public async Task<IActionResult> Index(){var items=await db.Offers.OrderBy(o=>o.Id).Select(o=>new {o.Id,o.Code,o.Value,o.IsPercentage,o.MinimumInPaise,o.IsActive}).ToListAsync();return Table(new("Coupons",["Code","Discount","Minimum","Active"],items.Select(x=>new TableRow(x.Id,[x.Code,x.IsPercentage?x.Value.ToString("0.##")+"%":$"₹{x.Value/100m:0.00}",$"₹{x.MinimumInPaise/100m:0.00}",x.IsActive?"Yes":"No"])).ToList(),Root+"/Create",Root+"/Edit/",Root+"/Delete"));}
    public IActionResult Create()=>Editor(Form(new(){IsActive=false}));
    public async Task<IActionResult> Edit(int id){var x=await db.Offers.FindAsync(id);return x==null?NotFound():Editor(Form(x));}
    EditPage Form(Offer x)=>new("Coupon",Root+"/SaveAmounts",[
        new("Id","",x.Id.ToString(),"hidden"),
        new("Code","Coupon code",x.Code,HtmlId:"Name"),
        new("IsPercentage","Coupon type",x.IsPercentage.ToString(),"select",[new("False","Rupee"),new("True","Percent")],"CouponType"),
        new("Discount","Discount (₹ or %)",x.Value==0?"":(x.IsPercentage?x.Value:x.Value/100m).ToString("0.##"),"number"),
        new("MinimumAmount","Minimum bill (₹)",x.MinimumInPaise==0&&x.Value==0?"":(x.MinimumInPaise/100m).ToString("0.##"),"number"),
        new("image","Coupon picture (PNG or JPEG, optional)","","file"),
        new("IsActive","Active",x.IsActive.ToString(),"checkbox",HtmlId:"isActive")],Root,PreviewUrl:x.Picture==null?null:Root+"/Picture/"+x.Id);

    [HttpPost]
    public Task<IActionResult> SaveAmounts(int id,string code,[FromForm] bool? isPercentage,decimal discount,decimal minimumAmount,bool isActive,IFormFile? image) {
        if(!isPercentage.HasValue || !Request.HasFormContentType || Request.Form["IsPercentage"].Count!=1)
            return Task.FromResult<IActionResult>(BadRequest("Select a single coupon type."));
        return SaveAmountsCore(id,code,isPercentage.Value,discount,minimumAmount,isActive,image);
    }

    private Task<IActionResult> SaveAmountsCore(int id,string code,bool isPercentage,decimal discount,decimal minimumAmount,bool isActive,IFormFile? image) {
        var value=isPercentage ? discount : Units(discount,100,10000000);
        var minimum=Units(minimumAmount,100,100000000);
        var offer=new Offer {Id=id,Code=code??"",IsPercentage=isPercentage,Value=value,MinimumInPaise=minimum,IsActive=isActive};
        TryValidateModel(offer);
        return Save(offer,image);
    }
    int Units(decimal amount,int scale,int max) {
        if(amount<0 || amount>max/scale || decimal.Truncate(amount*scale)!=amount*scale) {
            ModelState.AddModelError("","Use monetary amounts within range with up to two decimal places.");
            return 0;
        }
        return (int)(amount*scale);
    }
    [HttpPost] public async Task<IActionResult> Save([Bind("Id,Code,Value,IsPercentage,MinimumInPaise,IsActive")] Offer input,IFormFile? image){
        if(input.IsPercentage && (input.Value>100 || decimal.Round(input.Value,2)!=input.Value))
            ModelState.AddModelError("Value","Enter a percentage up to 100 with at most two decimal places.");
        if(!input.IsPercentage && decimal.Truncate(input.Value)!=input.Value)
            ModelState.AddModelError("Value","Fixed discounts must be whole paise.");
        if(!ModelState.IsValid)return Editor(Form(input));
        byte[]? picture;
        try {picture=await ImageService.ReadImage(image);}
        catch(InvalidOperationException e){ModelState.AddModelError("image",e.Message);return Editor(Form(input));}
        var x=input.Id==0?new Offer():await db.Offers.FindAsync(input.Id);if(x==null)return NotFound();if(picture!=null)x.Picture=picture;
        x.Code=input.Code.Trim().ToUpperInvariant();x.Value=input.Value;x.IsPercentage=input.IsPercentage;x.MinimumInPaise=input.MinimumInPaise;x.IsActive=input.IsActive;if(input.Id==0)db.Offers.Add(x);if(!await Save(db))return Editor(Form(input));return Redirect(Root);}
    [HttpGet] public async Task<IActionResult> Picture(int id) {
        var bytes=await db.Offers.Where(x=>x.Id==id).Select(x=>x.Picture).SingleOrDefaultAsync();
        if(bytes==null)return NotFound();
        Response.Headers["X-Content-Type-Options"]="nosniff";
        return File(bytes,ImageService.Extension(bytes)==".png"?"image/png":"image/jpeg");
    }
    [HttpPost] public Task<IActionResult> Delete(int id)=>DeleteRecord<Offer>(db,id,Root);

    [HttpGet,ActionName("Delete")] public async Task<IActionResult> ConfirmDelete(int id) {
        var item=await db.Set<Offer>().FindAsync(id);
        return item==null?NotFound():View("~/Views/Shared/ConfirmDelete.cshtml",new DeletePage(id,item.Code,Root));
    }

    [HttpPost("/Admin/Offer/Create"),HttpPost("/Admin/Offer/Edit/{id?}")]
    public Task<IActionResult> LegacySave(int id,string name,string couponType,decimal discount,decimal minimumAmount,bool isActive,IFormFile? image) {
        if(!ValidLegacyId(Root,id)) return Task.FromResult<IActionResult>(BadRequest());
        if(couponType is not ("0" or "1"))return Task.FromResult<IActionResult>(BadRequest());
        return SaveAmountsCore(id,name,couponType=="0",discount,minimumAmount,isActive,image);
    }
}

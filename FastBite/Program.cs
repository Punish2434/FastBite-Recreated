using FastBite.Data;
using FastBite.Models;
using FastBite.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
var builder = WebApplication.CreateBuilder(args);
Directory.CreateDirectory(Path.Combine(builder.Environment.ContentRootPath, "App_Data"));
builder.Services.AddDbContext<ApplicationDbContext>(o => o.UseSqlite(builder.Configuration.GetConnectionString("DefaultConnection") ?? $"Data Source={Path.Combine(builder.Environment.ContentRootPath, "App_Data", "fastbite.db")}"));
builder.Services.AddIdentity<ApplicationUser, IdentityRole>(o => {
    o.User.RequireUniqueEmail = true;
    o.Password.RequiredLength = 8;
    o.Lockout.MaxFailedAccessAttempts = 5;
}).AddEntityFrameworkStores<ApplicationDbContext>().AddDefaultTokenProviders();
builder.AddExternalLogin();
builder.Services.ConfigureApplicationCookie(o => {
    o.LoginPath = "/Identity/Account/Login";
    o.AccessDeniedPath = "/Identity/Account/AccessDenied";
    o.Events.OnValidatePrincipal = async context => {
        await SecurityStampValidator.ValidatePrincipalAsync(context);
        var users = context.HttpContext.RequestServices.GetRequiredService<UserManager<ApplicationUser>>();
        var user = context.Principal == null ? null : await users.GetUserAsync(context.Principal);
        // A password change rotates this stamp. Reuse the existing account lookup.
        var stamp = users.Options.ClaimsIdentity.SecurityStampClaimType;
        if (user == null || context.Principal?.FindFirst(stamp)?.Value != user.SecurityStamp ||
            await users.IsLockedOutAsync(user)) context.RejectPrincipal();
    };
});
builder.Services.AddControllersWithViews(o => { o.SuppressImplicitRequiredAttributeForNonNullableReferenceTypes = true; o.Filters.Add(new AutoValidateAntiforgeryTokenAttribute()); });
builder.Services.AddDistributedMemoryCache();
builder.Services.AddSession();
builder.Services.AddScoped<ShopService>();
builder.Services.AddScoped<ImageService>();
builder.Services.AddScoped<AccountMail>();
builder.Services.Configure<DataProtectionTokenProviderOptions>(o => o.TokenLifespan=TimeSpan.FromHours(1));
var app = builder.Build();
if (!app.Environment.IsDevelopment()) app.UseExceptionHandler("/Identity/Account/Error");
app.UseStaticFiles();
app.UseRouting();
app.UseSession();
app.UseAuthentication();
app.UseAuthorization();

app.MapControllerRoute("areas", "{area:exists}/{controller=Home}/{action=Index}/{id?}");
app.MapControllerRoute("default", "{controller=Home}/{action=Index}/{id?}", new { area = "Customer" });
using (var scope = app.Services.CreateScope()) await SeedData.InitializeAsync(scope.ServiceProvider, app.Environment.IsDevelopment() && app.Configuration.GetValue("SeedDemo",true));
app.Run();
public partial class Program { }

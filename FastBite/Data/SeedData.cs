using FastBite.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
namespace FastBite.Data;
public static class SeedData {
    public static async Task InitializeAsync(IServiceProvider services,bool demo) {
        var db=services.GetRequiredService<ApplicationDbContext>();await DatabaseUpgrade.ApplyAsync(db);
        var roles=services.GetRequiredService<RoleManager<IdentityRole>>();
        foreach(var role in Roles.All) if(!await roles.RoleExistsAsync(role)) Check(await roles.CreateAsync(new IdentityRole(role)));
        // Seed only an empty installation. Do not recreate deleted demo accounts on restart.
        if(!demo || await db.Users.AnyAsync() || await db.Restaurants.AnyAsync()) return;
        await using var transaction=await db.Database.BeginTransactionAsync();
        var users=services.GetRequiredService<UserManager<ApplicationUser>>();
        foreach(var pair in new[]{("admin",Roles.Admin),("owner",Roles.Owner),("customer",Roles.Customer),("delivery",Roles.Delivery)}) {
            var email=pair.Item1+"@fastbite.local";
            var user=await users.FindByEmailAsync(email);
            if(user==null) {user=new ApplicationUser {UserName=email,Email=email,Name="Demo "+pair.Item1,Address="12 Market Road, Delhi",PhoneNumber="9999999999"};Check(await users.CreateAsync(user,"FastBite@123"));Check(await users.AddToRoleAsync(user,pair.Item2));}
        }

        var owner=await users.FindByEmailAsync("owner@fastbite.local");
        var category=new Category {Name="Main course"};db.Categories.Add(category);await db.SaveChangesAsync();
        var sub=new SubCategory {Name="Vegetarian",CategoryId=category.Id};db.SubCategories.Add(sub);
        var restaurants=new[]{new Restaurant {Name="Spice Kitchen",Address="Connaught Place, Delhi",OwnerId=owner!.Id},new Restaurant {Name="The Pizza Table",Address="Sector 18, Noida",OwnerId=owner.Id}};
        db.Restaurants.AddRange(restaurants);await db.SaveChangesAsync();
        db.MenuItems.AddRange(new MenuItem {Name="Paneer Butter Masala",Description="Creamy tomato gravy, tender paneer and fragrant spices.",PriceInPaise=24900,RestaurantId=restaurants[0].Id,CategoryId=category.Id,SubCategoryId=sub.Id},new MenuItem {Name="Vegetable Biryani",Description="Basmati rice, seasonal vegetables and cooling raita.",PriceInPaise=19900,RestaurantId=restaurants[0].Id,CategoryId=category.Id,SubCategoryId=sub.Id},new MenuItem {Name="Margherita Pizza",Description="Tomato, mozzarella and fresh basil on a crisp base.",PriceInPaise=29900,RestaurantId=restaurants[1].Id,CategoryId=category.Id,SubCategoryId=sub.Id});
        db.Offers.Add(new Offer {Code="WELCOME10",IsPercentage=true,Value=10,MinimumInPaise=20000});await db.SaveChangesAsync();
        await transaction.CommitAsync();
    }
    static void Check(IdentityResult result) {if(!result.Succeeded) throw new InvalidOperationException(string.Join("; ",result.Errors.Select(x=>x.Description)));}
}

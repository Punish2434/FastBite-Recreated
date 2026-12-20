using FastBite.Models;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
namespace FastBite.Data;
public class ApplicationDbContext : IdentityDbContext<ApplicationUser> {
    public ApplicationDbContext(DbContextOptions<ApplicationDbContext> options) : base(options) { }
    protected ApplicationDbContext(DbContextOptions options) : base(options) { }
    public DbSet<Category> Categories => Set<Category>();
    public DbSet<SubCategory> SubCategories => Set<SubCategory>();
    public DbSet<Restaurant> Restaurants => Set<Restaurant>();
    public DbSet<MenuItem> MenuItems => Set<MenuItem>();
    public DbSet<Offer> Offers => Set<Offer>();
    public DbSet<CartItem> CartItems => Set<CartItem>();
    public DbSet<Order> Orders => Set<Order>();
    protected override void OnModelCreating(ModelBuilder b) {
        base.OnModelCreating(b);
        var nameCollation = Database.IsSqlServer() ? "Latin1_General_100_CI_AS" : "NOCASE";
        b.Entity<Category>().Property(x=>x.Name).UseCollation(nameCollation);
        b.Entity<SubCategory>().Property(x=>x.Name).UseCollation(nameCollation);
        b.Entity<Category>().HasIndex(x=>x.Name).IsUnique();
        b.Entity<SubCategory>().HasIndex(x=>new {x.CategoryId,x.Name}).IsUnique();
        b.Entity<Offer>().HasIndex(x=>x.Code).IsUnique();
        b.Entity<CartItem>().HasIndex(x=>new {x.UserId,x.MenuItemId}).IsUnique();
        b.Entity<Order>().HasIndex(x=>x.CheckoutKey).IsUnique();
        b.Entity<Order>().Property(x=>x.Version).IsConcurrencyToken();
        // Normalize stored labels on read. SQL filters still need the exact legacy values.
        b.Entity<Order>().Property(x=>x.Status).HasConversion(s=>s,s=>Statuses.Normalize(s));
        b.Entity<Order>().Ignore(x=>x.TotalInPaise);
        foreach(var fk in b.Model.GetEntityTypes().SelectMany(x=>x.GetForeignKeys()).Where(x=>!x.DeclaringEntityType.Name.Contains("Identity"))) fk.DeleteBehavior=DeleteBehavior.Restrict;
        b.Entity<Order>().HasMany(x=>x.Lines).WithOne().HasForeignKey(x=>x.OrderId).OnDelete(DeleteBehavior.Cascade);
    }
}

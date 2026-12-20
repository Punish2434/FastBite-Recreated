using FastBite.Models;
using Microsoft.EntityFrameworkCore;

namespace FastBite.Data;

// A separate context keeps SQL Server migrations independent of SQLite history.
public sealed class AzureSqlContext(DbContextOptions<AzureSqlContext> options)
    : ApplicationDbContext(options)
{
    protected override void OnModelCreating(ModelBuilder model)
    {
        base.OnModelCreating(model);
        model.Entity<Offer>().Property(x => x.Value).HasPrecision(18, 2);
    }
}

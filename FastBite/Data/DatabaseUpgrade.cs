using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace FastBite.Data;

internal static class DatabaseUpgrade
{
    public static async Task ApplyAsync(ApplicationDbContext db)
    {
        if (!(await db.Database.GetAppliedMigrationsAsync()).Any())
        {
            var schema = await ReadSchema(db);
            if (schema.Count > 0)
            {
                // Restore missing history only for exact matches to known migration schemas.
                await using var reference = new ApplicationDbContext(
                    new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite("Data Source=:memory:").Options);
                await reference.Database.OpenConnectionAsync();
                var matched = new List<string>();
                foreach (var migration in db.Database.GetMigrations())
                {
                    await reference.GetService<IMigrator>().MigrateAsync(migration);
                    matched.Add(migration);
                    if (schema.SequenceEqual(await ReadSchema(reference))) break;
                }
                if (!schema.SequenceEqual(await ReadSchema(reference)))
                    throw new InvalidOperationException("Unrecognized FastBite schema. Back up the database and review it before upgrading.");

                var history = db.GetService<IHistoryRepository>();
                await using var transaction = await db.Database.BeginTransactionAsync();
                await db.Database.ExecuteSqlRawAsync(history.GetCreateIfNotExistsScript());
                foreach (var migration in matched)
                    await db.Database.ExecuteSqlRawAsync(history.GetInsertScript(new HistoryRow(migration,"8.0.34")));
                await transaction.CommitAsync();
            }
        }
        // Detect conflicts before SQLite rebuilds tables and unique indexes.
        if ((await db.Database.GetAppliedMigrationsAsync()).Any() &&
            (await db.Database.GetPendingMigrationsAsync()).Contains("20261215131306_CatalogAndMoney") &&
            await db.Database.SqlQueryRaw<int>("""
                SELECT 1 AS Value FROM Categories GROUP BY Name COLLATE NOCASE HAVING COUNT(*) > 1
                UNION ALL
                SELECT 1 AS Value FROM SubCategories GROUP BY CategoryId, Name COLLATE NOCASE HAVING COUNT(*) > 1
                """).AnyAsync())
            throw new InvalidOperationException("Resolve duplicate category or subcategory names differing only in case before upgrading.");
        await db.Database.MigrateAsync();
    }

    static Task<List<string>> ReadSchema(ApplicationDbContext db) =>
        db.Database.SqlQueryRaw<string>("""
            SELECT sql AS Value FROM sqlite_master
            WHERE sql IS NOT NULL AND name NOT GLOB 'sqlite_*'
              AND tbl_name <> '__EFMigrationsHistory'
            ORDER BY type, name
            """).ToListAsync();
}

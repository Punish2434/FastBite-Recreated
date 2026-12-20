using Azure.Identity;
using FastBite.Data;
using FastBite.Models;
using Microsoft.Data.SqlClient;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

// This cutover is intentionally limited to the four-role, otherwise empty, lab database.
if (args.Length != 2 || !args[0].EndsWith(".database.windows.net", StringComparison.OrdinalIgnoreCase))
    throw new ArgumentException("Expected Azure SQL hostname and a read-only SQLite snapshot (or --probe).");

var target = new SqlConnectionStringBuilder {
    DataSource = $"tcp:{args[0]},1433", InitialCatalog = "FastBite",
    Encrypt = true, TrustServerCertificate = false, ConnectTimeout = 90
};
await using var conn = new SqlConnection(target.ConnectionString);
conn.AccessToken = (await new AzureCliCredential().GetTokenAsync(
    new Azure.Core.TokenRequestContext(["https://database.windows.net/.default"]))).Token;
try { await conn.OpenAsync(); }
catch (SqlException e) { Console.Error.WriteLine($"SQL {e.Number}: {e.Message}"); return 1; }
Console.WriteLine("Connected to " + conn.Database);
if (args[1] == "--probe") return 0;

await using var source = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
    .UseSqlite(new SqliteConnectionStringBuilder { DataSource = args[1], Mode = SqliteOpenMode.ReadOnly }.ToString()).Options);
await using var dest = new AzureSqlContext(new DbContextOptionsBuilder<AzureSqlContext>()
    .UseSqlServer(conn).Options);
await source.Database.OpenConnectionAsync();
await using var read = source.Database.GetDbConnection().CreateCommand();
read.CommandText = "PRAGMA integrity_check";
if ((string?)await read.ExecuteScalarAsync() != "ok") throw new InvalidDataException("SQLite integrity check failed.");
read.CommandText = "SELECT name FROM sqlite_master WHERE type='table' AND name NOT LIKE 'sqlite_%' AND name NOT IN ('__EFMigrationsHistory','__EFMigrationsLock')";
var names = new HashSet<string>();
await using (var reader = await read.ExecuteReaderAsync())
    while (await reader.ReadAsync()) names.Add(reader.GetString(0));
if (!names.SetEquals(dest.Model.GetEntityTypes().Select(t => t.GetTableName()!)))
    throw new InvalidDataException("Unexpected table list. Review source before continuing.");
foreach (var table in names.Where(t => t != "AspNetRoles"))
{
    read.CommandText = $"SELECT COUNT(*) FROM [{table}]";
    if (Convert.ToInt64(await read.ExecuteScalarAsync()) != 0)
        throw new InvalidDataException($"Nonempty {table}. Stop and plan a full data transfer.");
}
var roles = await source.Roles.AsNoTracking().OrderBy(r => r.Id).ToListAsync();
if (roles.Count != 4 || !roles.Select(r => r.Name).ToHashSet().SetEquals(Roles.All))
    throw new InvalidDataException("Unexpected source roles.");
await dest.Database.MigrateAsync();
await using var tx = await dest.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
foreach (var table in names.Where(t => t != "AspNetRoles"))
{
    await using var count = conn.CreateCommand();
    count.Transaction = (SqlTransaction)tx.GetDbTransaction();
    count.CommandText = $"SELECT COUNT_BIG(*) FROM [dbo].[{table}]";
    if (Convert.ToInt64(await count.ExecuteScalarAsync()) != 0)
        throw new InvalidDataException($"Nonempty destination {table}.");
}
if (!await dest.Roles.AnyAsync())
{
    dest.Roles.AddRange(roles);
    await dest.SaveChangesAsync();
}
var actual = await dest.Roles.AsNoTracking().ToListAsync();
if (actual.Count != roles.Count || roles.Any(r => !actual.Any(a => a.Id == r.Id &&
    a.Name == r.Name && a.NormalizedName == r.NormalizedName && a.ConcurrencyStamp == r.ConcurrencyStamp)))
    throw new InvalidDataException("Role verification failed.");
await tx.CommitAsync();
Console.WriteLine($"Verified {names.Count} tables, {roles.Count} exact role records, no other application rows.");
return 0;

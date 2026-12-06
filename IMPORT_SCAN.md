## Console import scanner

Save this as `import-scan.cs` in the repository root:

```
#:project AuctioneerStats/AuctioneerStats.csproj
#:property PublishAot=false
using AuctioneerStats.Data;
using AuctioneerStats.Services;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

if (args.Length != 2)
{
    Console.Error.WriteLine("Usage: import-scan <export.lua> <auctionstats.db>");
    return 2;
}

await using var input = File.OpenRead(args[0]);
var dbPath = Path.GetFullPath(args[1]);
var connection = new SqliteConnectionStringBuilder { DataSource = dbPath, ForeignKeys = true };

await using var services = new ServiceCollection()
    .AddLogging()
    .AddDbContextFactory<AppDbContext>(options => options.UseSqlite(connection.ToString()))
    .AddScoped<AuctioneerParser>()
    .AddScoped<IScanImportService, ScanImportService>()
    .BuildServiceProvider();

await using var scope = services.CreateAsyncScope();
await using var db = await services.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync();
if (File.Exists(dbPath) && (await db.Database.GetPendingMigrationsAsync()).Any())
{
    Console.Error.WriteLine("Use a new database path or a database with the current schema.");
    return 2;
}

await db.Database.MigrateAsync();
var importer = scope.ServiceProvider.GetRequiredService<IScanImportService>();
var result = await importer.ImportFileAsync(input, Path.GetFileName(args[0]));
Console.WriteLine(result.IsDuplicate
    ? $"Duplicate of {result.DuplicateInfo!.OriginalFileName}"
    : $"Imported {result.RecordsImported:N0} auction entries");
return 0;
```

Run it against a separate SQLite file for import validation:
```
dotnet run --file .\import-scan.cs -- "D:\path\to\Auc-ScanData.lua" ".\import-check.db"
```


For example:
```
dotnet run --file import-scan.cs -- TestData/Auc-ScanData_1.lua import-check.db
```

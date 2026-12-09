using AuctioneerStats.Components;
using AuctioneerStats.Components.Pages;
using AuctioneerStats.Components.Shared;
using AuctioneerStats.Data;
using AuctioneerStats.Services;
using AuctioneerStats.Services.Models;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

builder.Host.UseSystemd();

builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
});

var configuredDataDirectory = builder.Configuration["Storage:DataDirectory"]
    ?? throw new InvalidOperationException("Storage:DataDirectory must be configured.");
var dataDirectory = Path.GetFullPath(configuredDataDirectory, builder.Environment.ContentRootPath);
var keysDirectory = new DirectoryInfo(Path.Combine(dataDirectory, "keys"));
var connectionString = new SqliteConnectionStringBuilder
{
    DataSource = Path.Combine(dataDirectory, "auctionstats.db"),
    ForeignKeys = true
}.ToString();

builder.Services.AddDataProtection()
    .PersistKeysToFileSystem(keysDirectory);
builder.Services.AddDbContextFactory<AppDbContext>(options =>
{
    Directory.CreateDirectory(dataDirectory);
    options.UseSqlite(connectionString);
});
builder.Services.AddScoped<IAuctioneerParser, AuctioneerParser>();
builder.Services.AddScoped<IScanImportService, ScanImportService>();
builder.Services.AddScoped<IItemLookupService, ItemLookupService>();
builder.Services.AddHttpClient(nameof(ItemDatabaseImportService));
builder.Services.AddSingleton<ItemDatabaseImportService>();
builder.Services.AddOptions<LiquidityDepthOptions>()
    .BindConfiguration("LiquidityDepth")
    .Validate(options => options.MaxLevels > 0, "LiquidityDepth:MaxLevels must be a positive integer.")
    .ValidateOnStart();
builder.Services.AddScoped<IArbitrageAnalyticsService, ArbitrageAnalyticsService>();
builder.Services.AddScoped<IntradayAuctionService>();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddScoped<ScanUploadUpdates>();
builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();

var app = builder.Build();

await using (var scope = app.Services.CreateAsyncScope())
{
    var dbFactory = scope.ServiceProvider.GetRequiredService<IDbContextFactory<AppDbContext>>();
    await using var db = await dbFactory.CreateDbContextAsync();
    await DatabaseInitializer.InitializeAsync(db);
}

app.UseForwardedHeaders();

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error");
    app.UseHsts();
}

app.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true);
app.UseHttpsRedirection();
app.UseAntiforgery();

ItemDatabaseImportPage.Map(app, app.Configuration["ItemDatabase:ImportPath"]);
app.MapStaticAssets();
app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

await app.RunAsync();

public partial class Program;

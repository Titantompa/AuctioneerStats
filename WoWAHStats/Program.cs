using Core.Data;
using Importer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using WoWAHStats.Authentication;
using WoWAHStats.Components;
using WoWAHStats.Components.Pages;
using WoWAHStats.Services;

var builder = WebApplication.CreateBuilder(args);
builder.Host.UseSystemd();
if (builder.Configuration["http_ports"] is null && builder.Configuration["https_ports"] is null)
{
    builder.Configuration["urls"] ??= builder.Environment.IsDevelopment()
        ? "http://localhost:5070"
        : "http://0.0.0.0:5070";
}

var configuredDirectory = builder.Configuration["Storage:DataDirectory"];
if (string.IsNullOrWhiteSpace(configuredDirectory))
{
    throw new InvalidOperationException("Storage:DataDirectory must specify a path.");
}

var dataDirectory = Path.GetFullPath(configuredDirectory, builder.Environment.ContentRootPath);
var keyDirectory = new DirectoryInfo(Path.Combine(dataDirectory, "keys"));
var connectionString = new SqliteConnectionStringBuilder
{
    DataSource = Path.Combine(dataDirectory, "wowahstats.db"),
    ForeignKeys = true
}.ToString();

builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    options.KnownProxies.Add(System.Net.IPAddress.Parse("10.10.8.6"));
});
builder.Services.AddDataProtection().PersistKeysToFileSystem(keyDirectory);
builder.Services.AddDbContextFactory<AppDbContext>(options => options.UseSqlite(connectionString));
builder.Services.AddRazorComponents().AddInteractiveServerComponents()
    .AddHubOptions(options => options.AddFilter<BattleNetHubFilter>());
builder.AddBattleNetAuthentication();
builder.Services.AddOptions<BattleNetImporterOptions>()
    .Configure<IConfiguration>((options, configuration) =>
    {
        var credentials = BattleNetAuthentication.ReadClientCredentials(configuration);
        options.ClientId = credentials?.ClientId;
        options.ClientSecret = credentials?.ClientSecret;
        options.CommodityPollingInterval = configuration.GetValue(
            "BattleNet:CommodityPollingInterval", options.CommodityPollingInterval);
    })
    .Validate(options => options.CommodityPollingInterval.TotalMilliseconds is >= 1 and <= uint.MaxValue - 1,
        "BattleNet:CommodityPollingInterval must be between 1 and 4294967294 milliseconds.")
    .ValidateOnStart();
builder.Services.AddHttpClient(BattleNetAuctionWorker.ClientName, client => client.Timeout = TimeSpan.FromSeconds(10))
    .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler
    {
        AllowAutoRedirect = false,
        UseCookies = false
    })
    .RemoveAllLoggers();
builder.Services.AddHostedService<DownloadedDataCleanup>();
builder.Services.AddHostedService<BattleNetAuctionWorker>();
builder.Services.AddScoped<AuctionImportHistory>();
builder.Services.AddOptions<LiquidityDepthOptions>()
    .BindConfiguration("LiquidityDepth")
    .Validate(options => options.MaxLevels > 0, "LiquidityDepth:MaxLevels must be a positive integer.")
    .ValidateOnStart();
builder.Services.AddScoped<IArbitrageAnalyticsService, ArbitrageAnalyticsService>();
builder.Services.AddOptions<IntradayChartOptions>()
    .BindConfiguration("IntradayChart")
    .Validate(options => options.MaxPriceBands > 0, "IntradayChart:MaxPriceBands must be a positive integer.")
    .ValidateOnStart();
builder.Services.AddSingleton<IntradayChartData>();
builder.Services.AddScoped<IItemLookupService, ItemLookupService>();
builder.Services.AddScoped<AuctionBrowser>();
builder.Services.AddScoped<CraftingExplorer>();
builder.Services.AddScoped<RecipeCatalog>();
builder.Services.AddScoped<RecipeProfit>();

var app = builder.Build();

keyDirectory.Create();
var contextFactory = app.Services.GetRequiredService<IDbContextFactory<AppDbContext>>();
await using (var context = await contextFactory.CreateDbContextAsync(app.Lifetime.ApplicationStopping))
{
    await DatabaseInitializer.InitializeAsync(context, app.Lifetime.ApplicationStopping);
}

app.UseForwardedHeaders();
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error");
    app.UseHsts();
}

app.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true);
app.UseHttpsRedirection();
app.UseRouting();
app.UseAuthentication();
app.UseAuthorization();
app.UseAntiforgery();

app.MapStaticAssets().Add(endpoint =>
{
    if (endpoint is RouteEndpointBuilder route && route.RoutePattern.RawText == "css/app.css")
    {
        endpoint.Metadata.Add(new AllowAnonymousAttribute());
    }
});

app.MapBattleNetAuthentication();
app.MapRazorComponents<App>().AddInteractiveServerRenderMode();

await app.RunAsync();

public partial class Program { }

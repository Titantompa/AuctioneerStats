using Microsoft.EntityFrameworkCore;
using AuctioneerStats.Data;
using AuctioneerStats.Components;
using AuctioneerStats.Services;
using Microsoft.AspNetCore.HttpOverrides;

var builder = WebApplication.CreateBuilder(args);

// Call .UseSystemd() on the host builder for systemd lifecycle notifications
builder.Host.UseSystemd();

builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor 
                             | ForwardedHeaders.XForwardedProto 
                             | ForwardedHeaders.XForwardedHost 
                             | ForwardedHeaders.XForwardedPrefix;

    options.KnownIPNetworks.Add(System.Net.IPNetwork.Parse("10.10.0.0/16"));
});

builder.Services.AddRazorComponents().AddInteractiveServerComponents(options =>
{
  options.DetailedErrors = true;
});

// Register IDbContextFactory<AppDbContext> using SQLite (never inject scoped DbContext directly in Blazor)
builder.Services.AddDbContextFactory<AppDbContext>(options =>
    options.UseSqlite(builder.Configuration.GetConnectionString("DefaultConnection")));

// Register AuctioneerParser as scoped service with ILogger injection
builder.Services.AddScoped<AuctioneerParser>();

// Configure Data Protection to persist keys in file system (using default behavior for now)
builder.Services.AddDataProtection();

builder.Logging.ClearProviders();
builder.Logging.AddConsole();
builder.Logging.AddDebug();

var app = builder.Build();

app.UseForwardedHeaders();

// Ensure data directories exist at startup
if (!Directory.Exists(builder.Configuration["Storage:DataDirectory"]))
{
    Directory.CreateDirectory(builder.Configuration["Storage:DataDirectory"]!);
}

if (!Directory.Exists(Path.Combine(
    builder.Configuration["Storage:DataDirectory"]!, "keys")))
{
    Directory.CreateDirectory(Path.Combine(
        builder.Configuration["Storage:DataDirectory"]!, "keys"));
}

// Create a scope/context on startup, run migrations, and enable WAL mode
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    await db.Database.EnsureCreatedAsync();
    await db.Database.MigrateAsync();
// Enable WAL mode for SQLite concurrency using the DbContext
    await db.Database.ExecuteSqlRawAsync("PRAGMA journal_mode=WAL;");
}

// Configure the HTTP request pipeline
app.MapStaticAssets();
app.UseAntiforgery();

app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

app.Run();

using AuctioneerStats.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting.Systemd;
using Microsoft.AspNetCore.HttpOverrides;

var builder = WebApplication.CreateBuilder(args);

builder.WebHost.UseStaticWebAssets();

// UseSystemd for lifecycle notifications on Linux
builder.Host.UseSystemd();

// ForwardedHeaders for reverse proxy support (XForwardedFor, XForwardedProto)
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
});

// Add DbContext as scoped service for Blazor components
var dataDirectory = builder.Configuration["Storage:DataDirectory"] ?? "./data";
var dbPath = Path.Combine(dataDirectory, "auctionstats.db");

builder.Services.AddScoped<AppDbContext>(options =>
{
    var optionsBuilder = new DbContextOptionsBuilder<AppDbContext>();
    optionsBuilder.UseSqlite($"Data Source={dbPath}");
    return new AppDbContext(optionsBuilder.Options);
});

builder.Services.AddRazorComponents().AddInteractiveServerComponents();

var app = builder.Build();

// Configure the HTTP request pipeline
app.UseForwardedHeaders();

// Ensure data directories exist and create data protection keys directory
if (!Directory.Exists(dataDirectory))
{
    Directory.CreateDirectory(dataDirectory);
}
if (!Directory.Exists(Path.Combine(dataDirectory, "keys")))
{
    Directory.CreateDirectory(Path.Combine(dataDirectory, "keys"));
}

// Initialize database with migrations and WAL mode
using (var scope = app.Services.CreateScope())
{
    var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();

    // Enable WAL mode for SQLite concurrency
    using var transaction = context.Database.BeginTransaction();
    try
    {
        await context.Database.MigrateAsync();
        await transaction.CommitAsync();
    }
    catch
    {
        await transaction.RollbackAsync();
        throw;
    }
}

app.UseAntiforgery();
// Map Blazor routes and static assets
app.MapStaticAssets();

// Add routing for Blazor
app.MapRazorComponents<AuctioneerStats.Components.App>()
    .AddInteractiveServerRenderMode();

// Ensure no trailing slash redirects (Blazor handles this)

app.Run();

public partial class Program { }

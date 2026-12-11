using Core.Data;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using WoWAHStats.Components;

var builder = WebApplication.CreateBuilder(args);
builder.Host.UseSystemd();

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
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto);
builder.Services.AddDataProtection().PersistKeysToFileSystem(keyDirectory);
builder.Services.AddDbContextFactory<AppDbContext>(options => options.UseSqlite(connectionString));
builder.Services.AddRazorComponents().AddInteractiveServerComponents();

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
app.UseAntiforgery();

app.MapStaticAssets();
app.MapRazorComponents<App>().AddInteractiveServerRenderMode();

await app.RunAsync();

public partial class Program { }

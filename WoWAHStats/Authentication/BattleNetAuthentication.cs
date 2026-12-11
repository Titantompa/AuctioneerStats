using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OAuth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Components.Server.Circuits;
using Microsoft.Extensions.Options;
using WoWAHStats.Components.Pages;

namespace WoWAHStats.Authentication;

internal static class BattleNetAuthentication
{
    public const string CookieScheme = "WoWAHStats";
    private const string OAuthScheme = "BattleNet";
    private const string CallbackPath = "/oauth2redirect";
    private const string SignInPath = "/sign-in";
    private const string UnavailableMessage = "Battle.net verification is temporarily unavailable. Please try again.";
    private static readonly object VerificationUnavailable = new();

    public static void AddBattleNetAuthentication(this WebApplicationBuilder builder)
    {
        var services = builder.Services;
        var securePolicy = builder.Environment.IsDevelopment()
            ? CookieSecurePolicy.SameAsRequest
            : CookieSecurePolicy.Always;

        services.AddOptions<BattleNetSettings>().BindConfiguration("BattleNet")
            .PostConfigure(settings => settings.AllowedGuilds = settings.AllowedGuilds
                .Select(guild => guild with { Region = guild.Region?.Trim().ToLowerInvariant() ?? "" }).ToArray());
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<BattleNetApi>();
        services.AddSingleton<BattleNetSessions>();
        services.AddSingleton<BattleNetAccounts>();
        services.AddScoped<CircuitHandler, BattleNetCircuitHandler>();
        services.AddHttpClient(BattleNetApi.ClientName, client => client.Timeout = TimeSpan.FromSeconds(10))
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler
            {
                AllowAutoRedirect = false,
                UseCookies = false
            })
            .RemoveAllLoggers();

        services.AddAuthentication(CookieScheme)
            .AddCookie(CookieScheme, options =>
            {
                options.LoginPath = SignInPath;
                options.Cookie.Name = "WoWAHStats.Session";
                options.Cookie.SecurePolicy = securePolicy;
                options.SlidingExpiration = false;
                options.Events.OnValidatePrincipal = ValidateCookieAsync;
                options.Events.OnRedirectToLogin = ChallengeCookieAsync;
            })
            .AddOAuth<OAuthOptions, BattleNetOAuthHandler>(OAuthScheme, options =>
            {
                var credentials = ReadClientCredentials(builder.Configuration);
                // OAuth options require nonempty credentials even to display a configuration error.
                options.ClientId = credentials?.ClientId ?? "unconfigured";
                options.ClientSecret = credentials?.ClientSecret ?? "unconfigured";
                options.AuthorizationEndpoint = "https://oauth.battle.net/authorize";
                options.TokenEndpoint = "https://oauth.battle.net/token";
                options.CallbackPath = CallbackPath;
                options.CorrelationCookie.SecurePolicy = securePolicy;
                options.CorrelationCookie.SameSite = SameSiteMode.Lax;
                options.Scope.Add("openid");
                options.Scope.Add("wow.profile");
                options.SaveTokens = false;
                options.Events.OnRemoteFailure = context =>
                {
                    var error = (context.Failure as BattleNetRequestException)?.Result switch
                    {
                        GuildCheck.NotMember => "membership",
                        GuildCheck.Unavailable => "unavailable",
                        _ => "failed"
                    };
                    context.Response.Redirect($"{SignInPath}?error={error}");
                    context.HandleResponse();
                    return Task.CompletedTask;
                };
            });
        services.AddOptions<CookieAuthenticationOptions>(CookieScheme)
            .Configure<TimeProvider>((options, clock) => options.TimeProvider = clock);
        services.AddOptions<OAuthOptions>(OAuthScheme)
            .Configure<TimeProvider>((options, clock) => options.TimeProvider = clock);
        services.AddAuthorizationBuilder().SetFallbackPolicy(new AuthorizationPolicyBuilder()
            .RequireAuthenticatedUser()
            .Build());
        services.AddCascadingAuthenticationState();
    }

    public static void MapBattleNetAuthentication(this WebApplication app)
    {
        app.MapGet(SignInPath, SignInPage).AllowAnonymous();
        app.MapGet("/sign-in/battle-net", (IConfiguration configuration, IOptions<BattleNetSettings> settings) =>
        {
            var guilds = settings.Value.AllowedGuilds;
            if (ReadClientCredentials(configuration) is null
                || string.IsNullOrWhiteSpace(settings.Value.UserIdHashSecret)
                || guilds.Length == 0
                || guilds.Any(guild => guild.Region is not ("eu" or "us" or "kr" or "tw")
                    || guild.RulesetId <= 0 || string.IsNullOrWhiteSpace(guild.Slug) || guild.Slug is "." or ".."))
            {
                return Results.Redirect($"{SignInPath}?error=configuration");
            }

            return Results.Challenge(new AuthenticationProperties { RedirectUri = "/" }, [OAuthScheme]);
        }).AllowAnonymous();
        app.MapGet(CallbackPath, () => Results.Redirect($"{SignInPath}?error=failed")).AllowAnonymous();

        app.MapPost("/sign-out", async (HttpContext http, IAntiforgery antiforgery, BattleNetSessions sessions) =>
        {
            if (!await antiforgery.IsRequestValidAsync(http))
            {
                return Results.BadRequest();
            }

            sessions.Revoke(BattleNetSessions.GetId(http.User));
            await http.SignOutAsync(CookieScheme);
            return Results.Redirect(SignInPath);
        }).AllowAnonymous();

        app.MapPost("/account/delete", async (HttpContext http, IAntiforgery antiforgery, BattleNetAccounts accounts, BattleNetSessions sessions) =>
        {
            if (!await antiforgery.IsRequestValidAsync(http))
            {
                return Results.BadRequest();
            }

            await accounts.DeleteAsync(sessions, BattleNetSessions.GetId(http.User), http.RequestAborted);
            await http.SignOutAsync(CookieScheme);
            return Results.Redirect($"{SignInPath}?deleted=true");
        });
    }

    internal static (string ClientId, string ClientSecret)? ReadClientCredentials(IConfiguration configuration)
    {
        var clientId = configuration["BattleNet:ClientId"];
        var clientSecret = configuration["BattleNet:ClientSecret"];
        if (!string.IsNullOrWhiteSpace(clientId) && !string.IsNullOrWhiteSpace(clientSecret))
        {
            return (clientId, clientSecret);
        }

        clientId = configuration["ClientID"];
        clientSecret = configuration["ClientSecret"];
        return !string.IsNullOrWhiteSpace(clientId) && !string.IsNullOrWhiteSpace(clientSecret)
            ? (clientId, clientSecret)
            : null;
    }

    private static async Task ValidateCookieAsync(CookieValidatePrincipalContext context)
    {
        if (context.HttpContext.GetEndpoint()?.Metadata.GetMetadata<IAllowAnonymous>() is not null)
        {
            return;
        }

        var sessions = context.HttpContext.RequestServices.GetRequiredService<BattleNetSessions>();
        var access = await sessions.ValidateAsync(
            BattleNetSessions.GetId(context.Principal), context.HttpContext.RequestAborted);
        if (access == SessionAccess.Granted)
        {
            return;
        }

        context.RejectPrincipal();
        if (access == SessionAccess.Unavailable)
        {
            context.HttpContext.Items[VerificationUnavailable] = true;
        }
        else
        {
            await context.HttpContext.SignOutAsync(CookieScheme);
        }
    }

    private static Task ChallengeCookieAsync(RedirectContext<CookieAuthenticationOptions> context)
    {
        var response = context.Response;
        response.Headers.CacheControl = "no-store";
        if (context.HttpContext.Items.ContainsKey(VerificationUnavailable))
        {
            response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            response.ContentType = "text/plain; charset=utf-8";
            return response.WriteAsync(UnavailableMessage);
        }

        if (context.Request.Path.StartsWithSegments("/_blazor"))
        {
            response.StatusCode = StatusCodes.Status401Unauthorized;
            response.ContentType = "text/plain; charset=utf-8";
            return response.WriteAsync("Sign in again to continue.");
        }

        response.Redirect(SignInPath);
        return Task.CompletedTask;
    }

    private static IResult SignInPage(HttpContext context)
    {
        var message = context.Request.Query["error"].ToString() switch
        {
            "membership" => "Access requires a character in an approved WoW: Forever guild.",
            "unavailable" => UnavailableMessage,
            "configuration" => "Battle.net sign-in has not been configured.",
            "failed" => "Battle.net sign-in failed. Please try again.",
            _ when context.Request.Query["deleted"] == "true" => "Your local account was deleted.",
            _ => "Sign in with Battle.net to verify your WoW: Forever guild membership."
        };
        context.Response.Headers.CacheControl = "no-store";
        return new RazorComponentResult<SignIn>(new { Message = message });
    }
}

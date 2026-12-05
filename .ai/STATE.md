# Project State

## 1. Current Status

- Completed [Step 1](STEP1.md) for the `AuctioneerStats` solution.
- The .NET 10 solution builds and the app starts in Development.
- Routed pages use static server rendering. The host supports Interactive Server components.

## 2. Configuration

- `Storage:DataDirectory` defaults to `/var/lib/auctionstats` in Production and `./data` in Development. Relative paths resolve from the app's content root.
- `Logging:LogLevel:Default` is `Information` and `Logging:LogLevel:Microsoft.AspNetCore` is `Warning`.
- `AllowedHosts` is `*`.

## 3. Database

- `AppDbContext` has an empty model. The `InitialBaseline` migration creates EF Core migration history with no application tables.
- The app applies migrations to `{DataDirectory}/auctionstats.db` at startup and enables WAL mode.

## 4. Services and Hosting

- `IDbContextFactory<AppDbContext>` (singleton) creates SQLite contexts.
- Data Protection stores its keys in `{DataDirectory}/keys`.
- The host integrates with systemd and processes `X-Forwarded-For` and `X-Forwarded-Proto` from trusted proxies.

## 5. UI Routes

- `/` (`Home.razor`) shows three placeholder metrics and a link to upload the first scan.
- `/Error` (`Error.razor`) handles production exceptions.
- `/not-found` (`NotFound.razor`) supplies the fallback UI. Requests to `/upload` return HTTP 404.

## 6. Key Files

- `AuctioneerStats/Program.cs` configures hosting, services, middleware, and database initialization.
- `AuctioneerStats/Data/Migrations/` contains the baseline and model snapshot.
- `AuctioneerStats/Components/Layout/MainLayout.razor` provides the shared dashboard shell.
- `AuctioneerStats/wwwroot/css/app.css` defines the dark theme and dashboard styles.

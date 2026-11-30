# AuctioneerStats

Self-hosted ASP.NET Core Blazor Web App that extracts and displays statistics from Auctioneer save files (`Auc-ScanData.lua`).

## Tech Stack

- **Framework:** ASP.NET Core 10
- **UI:** Blazor Web App with Static SSR (default) + `@rendermode InteractiveServer` for interactivity
- **Database:** SQLite via EF Core 10
- **Styling:** Vanilla CSS (dark-mode-first palette with custom properties)
- **Deployment:** Linux systemd service with Caddy/Nginx reverse proxy

## Getting Started

### Development Setup

```bash
# Build and run locally
dotnet build
dotnet run

# Publish to Release
dotnet publish -c Release -r linux-x64 --self-contained true -o ./publish
```

### Production Deployment

See `deploy/DEPLOY.md` for the full deployment runbook including:
- systemd service configuration
- Caddy/Nginx reverse proxy setup
- Health checks and logging

## Project Structure

```
AuctioneerStats/
├── .ai/                    # Agent step files (STATE.md, STEP*.md)
├── Components/            # Blazor components
│   ├── Layout/           # MainLayout, NavMenu
│   ├── Pages/            # Routable pages (Home, Upload, etc.)
│   └── Shared/           # Reusable UI components
├── Data/                 # EF Core context and migrations
├── Services/             # Business logic and background workers
├── Styles/               # Vanilla CSS source
├── wwwroot/              # Static assets (CSS output here)
└── deploy/               # Production deployment files
```

## License

MIT License

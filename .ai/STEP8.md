# Step 8: Production Hardening, Linux `systemd` Service & SQLite Backup Automation

## Goal
Prepare `AuctionStats` for reliable bare-metal Linux self-hosting by adding a `/health` endpoint, configuring production `dotnet publish` artifacts (including compiled Tailwind CSS), and generating ready-to-use `systemd` service units, reverse proxy configs (Caddy & Nginx), and WAL-safe SQLite backup automation.

## Requirements

### 1. Application Production Hardening (`Program.cs` & `AuctionStats.csproj`)
- **Health Check Endpoint:** Register ASP.NET Core Health Checks (`builder.Services.AddHealthChecks()`) with a lightweight SQLite connectivity check, mapped to `GET /health` returning `200 OK` when healthy.
- **Upload Size & Kestrel Limits:** Configure `FormOptions` (`MultipartBodyLengthLimit = 104_857_600` / 100 MB) and `KestrelServerOptions.Limits.MaxRequestBodySize` so large `Auc-ScanData.lua` uploads succeed in production behind a reverse proxy without hitting default 30 MB limits.
- **Tailwind Release Build Integration (`AuctionStats.csproj`):** Add an MSBuild `Target` (`BeforeTargets="ComputeFilesToPublish"`) that runs the standalone `tailwindcss` CLI (`-i Styles/app.css -o wwwroot/css/app.css --minify`) automatically during `dotnet publish -c Release` (skipping gracefully if `SKIP_TAILWIND=1` is set).

### 2. Deployment Artifacts (`/deploy` folder in repository)
Create a `/deploy` directory containing clean, copy-paste-ready server configuration files:
- **`deploy/auctionstats.service` (`systemd` unit file):**
  - `Type=notify` (integrates natively with `.UseSystemd()` from Step 1).
  - Runs as a dedicated unprivileged system user (`User=auctionstats`, `Group=auctionstats`).
  - `WorkingDirectory=/opt/auctionstats`
  - `ExecStart=/opt/auctionstats/AuctionStats` (or `dotnet /opt/auctionstats/AuctionStats.dll`)
  - `Environment=ASPNETCORE_ENVIRONMENT=Production`
  - `Environment=ASPNETCORE_URLS=http://127.0.0.1:5080`
  - `Environment=Storage__DataDirectory=/var/lib/auctionstats`
  - `Restart=always`, `RestartSec=5`, and basic `systemd` hardening (`NoNewPrivileges=true`, `ProtectSystem=strict`, `ReadWritePaths=/var/lib/auctionstats`).
- **`deploy/Caddyfile` (Recommended Zero-Config HTTPS Reverse Proxy):**
  - Reverse-proxies to `127.0.0.1:5080` (automatically handles HTTPS certificates and Blazor SignalR WebSockets).
- **`deploy/nginx-auctionstats.conf` (Alternative Nginx Config):**
  - Configures `proxy_pass http://127.0.0.1:5080`, `client_max_body_size 100M;`, `X-Forwarded-For` / `X-Forwarded-Proto` headers, WebSocket `Upgrade` headers for `/_blazor`, and `proxy_read_timeout 3600s;`.
- **`deploy/backup-sqlite.sh` + `deploy/auctionstats-backup.service` & `deploy/auctionstats-backup.timer`:**
  - Uses `sqlite3 /var/lib/auctionstats/auctionstats.db ".backup ..."` (safe while WAL mode is active and the app is running) to write timestamped backups to `/var/backups/auctionstats/` and prunes backups older than 14 days (`find ... -mtime +14 -delete`).
  - `systemd` timer scheduled daily at `03:15` UTC (`OnCalendar=*-*-* 03:15:00 UTC`).

### 3. Deployment Runbook (`deploy/DEPLOY.md`)
Provide a concise step-by-step Linux installation checklist covering:
1. Creating the `auctionstats` user, `/opt/auctionstats`, `/var/lib/auctionstats`, and `/var/backups/auctionstats` with `chown`.
2. Publishing the self-contained Linux x64 release binary (`dotnet publish -c Release -r linux-x64 --self-contained true -o ./publish`).
3. Enabling and starting `auctionstats.service` and `auctionstats-backup.timer` via `systemctl`.
4. Verifying `/health` and journald logs (`journalctl -u auctionstats -f`).

## Out of Scope (Do NOT Implement Yet)
- **No Dockerfiles or Kubernetes Manifests:** Keep deployment strictly focused on bare-metal Linux `systemd`.
- **No Multi-Node Clustering:** SQLite is single-node by design.

## Output Instructions
- Provide updated sections of `Program.cs` and `AuctionStats.csproj`.
- Provide complete contents for `deploy/auctionstats.service`, `deploy/Caddyfile`, `deploy/nginx-auctionstats.conf`, `deploy/backup-sqlite.sh`, `deploy/auctionstats-backup.service`, `deploy/auctionstats-backup.timer`, and `deploy/DEPLOY.md`.
- Output the final updated `STATE.md` at the end.


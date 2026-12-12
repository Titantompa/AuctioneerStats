# Step 8: Production Hardening, Linux `systemd` Service & SQLite Backup Automation

## Goal
Prepare `WoWAHStats` for reliable bare-metal Linux self-hosting by adding a `/health` endpoint, configuring production `dotnet publish` artifacts (including auto-synced vanilla CSS), and generating ready-to-use `systemd` service units, reverse proxy configs (Caddy & Nginx), and WAL-safe SQLite backup automation.

## Requirements

### 1. Application Production Hardening (`Program.cs` & `WoWAHStats.csproj`)
- **Health Check Endpoint:** Register ASP.NET Core Health Checks (`builder.Services.AddHealthChecks()`) with a lightweight SQLite connectivity check, mapped to `GET /health` returning `200 OK` when healthy.
- **Upload Size & Kestrel Limits:** Configure `FormOptions` (`MultipartBodyLengthLimit = 104_857_600` / 100 MB) and `KestrelServerOptions.Limits.MaxRequestBodySize` so large `Auc-ScanData.lua` uploads succeed in production behind a reverse proxy without hitting default 30 MB limits.
- **CSS Auto-Sync Build Integration (`WoWAHStats.csproj`):** Add an MSBuild `Target` that copies `Styles/app.css` to `wwwroot/css/app.css` automatically during `dotnet publish -c Release`.

### 2. Deployment Artifacts (`/deploy` folder in repository)
Create a `/deploy` directory containing clean, copy-paste-ready server configuration files:
- **`deploy/wowahstats.service` (`systemd` unit file):**
  - `Type=notify` (integrates natively with `.UseSystemd()` from Step 1).
  - Runs as a dedicated unprivileged system user (`User=wowahstats`, `Group=wowahstats`).
  - `WorkingDirectory=/opt/wowahstats`
  - `ExecStart=/opt/wowahstats/WoWAHStats` (or `dotnet /opt/wowahstats/WoWAHStats.dll`)
  - `Environment=ASPNETCORE_ENVIRONMENT=Production`
  - `Environment=ASPNETCORE_URLS=http://0.0.0.0:5070`
  - `Environment=Storage__DataDirectory=/var/lib/wowahstats`
  - `Restart=always`, `RestartSec=5`, and basic `systemd` hardening (`NoNewPrivileges=true`, `ProtectSystem=strict`, `ReadWritePaths=/var/lib/wowahstats`).
- **`deploy/Caddyfile` (Recommended Zero-Config HTTPS Reverse Proxy):**
  - Reverse-proxies to `127.0.0.1:5070` on the app host or to `APP_PRIVATE_IP:5070` on a separate proxy host (automatically handles HTTPS certificates and Blazor SignalR WebSockets).
- **`deploy/nginx-wowahstats.conf` (Alternative Nginx Config):**
  - Configures `proxy_pass http://APP_PRIVATE_IP:5070` for a separate Nginx host, `client_max_body_size 100M;`, `X-Forwarded-For` / `X-Forwarded-Proto` headers, WebSocket `Upgrade` headers for `/_blazor`, and `proxy_read_timeout 3600s;`.
- **`deploy/backup-sqlite.sh` + `deploy/wowahstats-backup.service` & `deploy/wowahstats-backup.timer`:**
  - **Open decision.** Discuss whether and how to keep SQLite backups before implementing or enabling them. The 30-day retention limit applies to the data inside every backup. A backup may contain records that are already close to 30 days old when it is created, so the proposed 14-day backup window can retain records past their expiry. Resolve the backup policy before proceeding. See [Step 1.6](STEP1-6.md) for the application cleanup rules.
  - Uses `sqlite3 /var/lib/wowahstats/wowahstats.db ".backup ..."` (safe while WAL mode is active and the app is running) to write timestamped backups to `/var/backups/wowahstats/` and prunes backups older than 14 days (`find ... -mtime +14 -delete`).
  - `systemd` timer scheduled daily at `03:15` UTC (`OnCalendar=*-*-* 03:15:00 UTC`).

### 3. Deployment Runbook (`deploy/DEPLOY.md`)
Provide a concise step-by-step Linux installation checklist covering:
1. Creating the `wowahstats` user, `/opt/wowahstats`, `/var/lib/wowahstats`, and `/var/backups/wowahstats` with `chown`.
2. Publishing the self-contained Linux x64 release binary (`dotnet publish -c Release -r linux-x64 --self-contained true -o ./publish`).
3. Enabling and starting `wowahstats.service` and `wowahstats-backup.timer` via `systemctl`.
4. Verifying `/health` and journald logs (`journalctl -u wowahstats -f`).

## Out of Scope (Do NOT Implement Yet)
- **No Dockerfiles or Kubernetes Manifests:** Keep deployment strictly focused on bare-metal Linux `systemd`.
- **No Multi-Node Clustering:** SQLite is single-node by design.

## Output Instructions
- Provide updated sections of `Program.cs` and `WoWAHStats.csproj`.
- Provide complete contents for `deploy/wowahstats.service`, `deploy/Caddyfile`, `deploy/nginx-wowahstats.conf`, `deploy/backup-sqlite.sh`, `deploy/wowahstats-backup.service`, `deploy/wowahstats-backup.timer`, and `deploy/DEPLOY.md`.
- Output the final updated `STATE.md` at the end.


# WoW AH Stats
Self hosted aspnet core app that extracts better Auction House statistics and crafting strategies from the WoW Game API.

## Development

Run `dotnet run --project WoWAHStats --launch-profile http` for `http://localhost:5070`, or select the `https` profile for `https://localhost:5070` with an ASP.NET Core development certificate. Run one profile at a time because both use port `5070`. Register `/oauth2redirect` with Battle.net using the selected local URL.

## Linux deployment

### Publishing
```shell
dotnet publish ./WoWAHStats/WoWAHStats.csproj -c Release -r linux-x64 --self-contained true -o ./publish -p:PublishSingleFile=true
```

### Configuration
The app listens on `http://0.0.0.0:5070` by default in production. If your systemd unit sets the listener explicitly, use `Environment=ASPNETCORE_URLS=http://0.0.0.0:5070`.

Commodity imports run at startup and repeat every 30 minutes by default. Change `BattleNet:CommodityPollingInterval` in `appsettings.json` or set `Environment=BattleNet__CommodityPollingInterval=00:10:00` in the systemd unit to poll every 10 minutes. Restart the app to apply the change.

On a separate Nginx host, configure nginx and certbot to enable `https`. Use `proxy_pass http://APP_PRIVATE_IP:5070;` in the HTTPS virtual host, substituting the application server's private IP. Restrict inbound TCP `5070` on the app host to the Nginx source IP and include that IP in the app's `KnownProxies`. Preserve the public `Host` and send `X-Forwarded-Proto: https` so Battle.net receives the registered public callback, such as `https://ah.example.com/oauth2redirect`.

To check the app directly from the Nginx host, request `http://APP_PRIVATE_IP:5070/sign-in` with the public hostname in the `Host` header.

If the systemd unit uses `ProtectSystem=strict`, set `PrivateTmp=true` in its `[Service]` section to give the process writable private `/tmp` and `/var/tmp` directories.

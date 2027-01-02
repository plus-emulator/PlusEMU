# PlusEMU

PlusEMU is a Habbo Hotel server (an "emulator") written in C#. It works with the official Habbo AIR client and with the [Volt](https://github.com/plus-emulator/Volt) web client.

[![Join our Discord](https://img.shields.io/badge/Discord-Join%20our%20server-5865F2?style=for-the-badge&logo=discord&logoColor=white)](https://discord.gg/D7B42G7Rxk)

**Need help or have a question? [Join our Discord](https://discord.gg/D7B42G7Rxk).**

Full guides are on the documentation site: <https://docs.plusemu.dev>

## Setup

The easiest way is the [installer](https://docs.plusemu.dev/getting-started/installation/). It sets up the emulator, the client, the website and the database together.

To set up only the emulator by hand:

1. Install MariaDB or MySQL, then create an empty database:

   ```sh
   mysql -u root -p -e "CREATE DATABASE plus CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci"
   ```

2. Download the archive for your system from [Releases](https://github.com/plus-emulator/PlusEMU/releases) and extract it. You do not need to install .NET.
3. Open `Config/config.json` and set your database password under `Database`.
4. Start the emulator from the folder that contains `Config/`:

   ```sh
   ./"Plus Emulator"
   ```

   On Windows, run `Plus Emulator.exe`.

On an empty database, the emulator creates all tables by itself.

To connect a client, set its `socket.url` to `ws://127.0.0.1:2096`. See [Configuration](https://docs.plusemu.dev/getting-started/configuration/) for all settings. To install plugins and themes with Plus Manager, see [Prepare a hotel for the marketplace](docs/plugins/hotel-setup-for-the-marketplace.md).

## Garbage collection

Release builds request server GC for the host and game worker. Plugin processes
keep workstation GC and their own heap limits. On a memory-constrained machine,
set `DOTNET_gcServer=0` before launch to compare workstation GC. Restart the
host to apply a change. Check pause times and memory with the same game load.

## Game WebSockets

Kestrel handles all game WebSockets. Send game packets as binary messages. Text messages close the connection with status 1003. The AIR client keeps its TCP listener. Configure WebSockets under `Nitro` in `Config/config.json` and restart the emulator.

If you used `NetCoreServer`, check your connection limits and allowed origins before upgrading. The emulator ignores the old `Transport` key. You can remove it.

```json
{
    "MaxConnections": 10000,
    "AllowedOrigins": ["https://hotel.example"]
}
```

Replace the example with the origin of each page that hosts your client. Include the scheme and any non-default port. Omit the path and trailing slash. With a list set, Kestrel requires a matching browser origin. An empty list turns off the origin check. Origin checks supplement the login ticket.

Kestrel applies `MaxConnections` (default 10000) separately to HTTP connections and upgraded sockets on the game port. Set it to a positive number. The server enforces `MaxConnectionsPerIp` for direct visitors and for visitors identified by a trusted proxy.

For a public hotel, serve `wss://` through a TLS reverse proxy, keep the listener private and have the proxy set the visitor address. Only list proxies you control in `TrustedProxies`. Use HTTP/1.1 from the proxy to Kestrel. Forward the WebSocket upgrade with the `Connection` and `Upgrade` headers and preserve the browser's `Origin`.

Have the proxy overwrite `X-Real-IP` with the visitor address. If you use `X-Forwarded-For` instead, remove any incoming `X-Real-IP` and append the visitor address as the last entry. `X-Real-IP` takes precedence. Without a valid visitor address, connections from a trusted proxy skip the per-address limit.

See [Runtime checks](Plus.Tests/Performance/RuntimeChecks.md) for WebSocket metrics, room performance and multiplayer checks.

## Update

If you used the installer, run `sudo plusemu-update` (Linux) or `plusemu-update` (Windows).

To update by hand:

1. Stop the emulator.
2. Back up your database and your `Config/` folder.
3. Replace the executable and `snowstorm/` with the files from the new release. For a multi-file build, replace the entire publish output together. Keep your `Config/` folder.
4. Compare your `Config/config.json` with the new one, and add any new settings.
5. Move any extra revision JSON files out of `revisions/`. The server writes `example.json` there and rejects duplicates and unsupported revisions.
6. Start the emulator. It updates the database by itself and makes a backup first.

Rebuild extensions that reference server assemblies directly. The plugin SDK remains the supported plugin API.

See [Update PlusEMU](https://docs.plusemu.dev/getting-started/updates/) for details.

## Contribute

See the [server architecture](docs/architecture.md) and [contribution guide](CONTRIBUTING.md).

## Licence

[GPL-3.0-only](LICENSE). The licence does not cover third-party code, or Habbo trademarks and assets.

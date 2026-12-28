# Prepare a hotel for the marketplace

Plus Manager installs plugins and themes from the marketplace. It works together with the emulator, the client and the web server. The installer of PlusEMU sets up everything on this page. Read it when you set up a hotel by hand, or when Plus Manager says that something is missing.

## What has to be in place

| What | Where |
|---|---|
| The start list | `marketplace/managed.json` next to the plugins folder |
| A secret of at least 32 characters | `Rcon:Secret` in `Config/config.json`, and `RCON_SECRET` in the settings of Plus Manager |
| Folders with the right owners | See [Owners and rights](#owners-and-rights) |
| The versions of the client | `volt-versions.json` in the folder of the client |
| The settings of the client | `ui-config.json`, which belongs to Plus Manager |
| The lock file | `/run/plusemu-update.lock` or `C:\ProgramData\PlusEMU\update.lock` |

## The start list

The start list says which marketplace plugins may start. Plus Manager makes and writes it. The emulator only reads it, again before each start of a plugin. A marketplace plugin does not start when the list is missing or broken. A plugin that the owner uploaded does not need the list.

The emulator finds the list with `Plugins:StartList` in `Config/config.json`:

```json
"Plugins": {
    "Directory": "plugins",
    "StartList": "../marketplace/managed.json"
}
```

The path starts in the plugins folder. So with this value the plugins are in `plugins` and the list is in `marketplace`, side by side. When you change the path, give Plus Manager the same file with `PLUGIN_START_LIST`. The other settings are on [Limits](authors/limits.md#settings-of-the-owner).

## The marker

Each folder of a marketplace plugin holds a small file `.managed` with the id and the number of the installation:

```json
{ "id": "fishing", "install": 3 }
```

Plus Manager writes it. The plugin starts only when the marker, the start list and the hash of the files agree. Do not copy, change or delete a marker. A plugin folder that you copy from another hotel does not start here.

## The secret of RCON

Plus Manager gives the emulator its commands over RCON. The commands that install, update and delete plugins need a secret. Without one the emulator answers `secret_required`.

1. Make a random secret, for example with `openssl rand -hex 32`. **It needs at least 32 characters.** The emulator does not start with a shorter one.
2. Put it in `Rcon:Secret` in `Config/config.json`.
3. Put the same secret in `RCON_SECRET` of Plus Manager and of the website.
4. Start the emulator, Plus Manager and the website again.

Everybody who can read the secret can give commands to the hotel. So only the emulator and the administrator may read `Config/config.json`. With a secret, RCON takes requests in JSON only.

`Rcon:AllowedAddresses` has to hold the address from which Plus Manager connects. It takes IP addresses and no names.

### How many callers RCON takes

- RCON answers 64 callers at the same time. The next 128 wait in line, and later ones are refused or get no answer.
- A caller has 2 seconds to send its whole request. After that the answer is `RCON request timed out.`
- A long command holds up no other caller.

## Owners and rights

Give the emulator and Plus Manager an account of their own. Plugins run with the account of the emulator, so what the emulator can change, a plugin can change too.

| Folder or file | Owner | Who can do what |
|---|---|---|
| The folder of the emulator | The administrator | The emulator can write in it. It cannot rename or remove what belongs to others. On Linux: owner `root`, the group of the emulator, mode `1775`. |
| `marketplace` with the start list | Plus Manager | Only Plus Manager writes. The emulator reads. Mode `755`. |
| `plugins` | The emulator | The emulator and Plus Manager write, for example with the group of Plus Manager and mode `775`. |
| The folders of the client: `configuration`, `themes`, `plugins` | The administrator | Plus Manager writes. The web server reads. |
| `/var/lib/plus-manager/marketplace` or `C:\ProgramData\plus-manager\marketplace` | Plus Manager | Only Plus Manager reads and writes. Mode `700`. |
| The lock file | The administrator | Plus Manager reads. Nobody else opens it. Mode `640` with the group of Plus Manager. |

Three rules are important:

- **A plugin cannot change the start list.** That is why the emulator does not own the folder that holds `marketplace`. The owner of a folder can rename everything in it.
- **A plugin cannot hold the lock.** One lock covers installs, updates, uploads, backups and restores. A plugin that could open the file could stop them all.
- **Plus Manager renames folders and does not copy them.** So the plugins folder and `marketplace` have to be on the same disk.

On Windows the emulator often runs as `SYSTEM`. Rights cannot stop that account.

## The files of the client

- **`volt-versions.json`** is at the root of the client folder, the folder that `CLIENT_PATH` of Plus Manager names. The build of the client writes it: `{ "pluginApi": "1.10", "themeContract": "1.3" }`. Copy it with the other files of the build. Without it Plus Manager cannot tell which plugins and themes fit.
- **`ui-config.json`** is not in the build. Make it from `configuration/ui-config.example`. Plus Manager writes the plugins and the theme that are on into this file, so the file has to belong to the account of Plus Manager, and the web server has to be able to read it. Plus Manager finds it with `CLIENT_UI_CONFIG`.

## An update that breaks off

During an update a plugin is off for a short time. When no version runs 5 minutes after the stop, the emulator ends the stop by itself and starts the old version again, when the start list allows it. This time is fixed, and there is no setting for it. So a plugin can be off for 5 minutes when Plus Manager stops in the middle of an update. You do not have to do anything. [A stop that no version follows](authors/rcon-commands.md#a-stop-that-no-version-follows) has the details.

## Check the hotel

1. Type `plugins status fishing` in the console of the emulator, with the id of a plugin. The answer is one line of JSON. For a plugin that is not there, `reasonCode` is `not_in_folder`.
2. `list_missing` in `reasonCode` says that the emulator cannot find the start list. Compare `Plugins:StartList` with `PLUGIN_START_LIST`.
3. `other_marker` says that the marker is gone or does not agree with the list. Install the plugin again with Plus Manager.
4. `secret_required` over RCON says that the emulator has no secret.

# Marketplace for plugins and themes - specification (draft 3)

Status: draft for review. Nothing in this document is built yet. It builds on the [server plugin specification](plugin-system-spec.md) and the [Volt plan](volt-plugins-and-themes-plan.md).

## 1. Summary

The hotel owner opens **Plugins** or **Themes** in Plus Manager, sees what exists, and clicks **Install**. After that the owner switches a plugin on or off, updates it with one click, lets it update by itself, or uninstalls it. An uninstall can remove what the plugin left behind. The emulator never restarts for any of this.

Third parties can offer plugins and themes. The project owner reviews every version of every package before any hotel can install it. A hotel installs only what the project owner has signed.

The rule behind the whole design: **authors propose a version, the project owner approves the exact file, the hotel owner decides what runs, and the host keeps control of running and removing it.**

The main decisions:

| Topic | Decision |
|---|---|
| Where the owner works | Plus Manager. Two pages, **Plugins** and **Themes**, each with the tabs **Installed** and **Browse** |
| What a hotel installs | A package: one signed file that holds the server part and the client part of one plugin, or one theme |
| Who can publish | Nobody but the project owner. An author sends source code. The registry builds it. The project owner reviews and signs it |
| What a hotel trusts | Signatures, not servers. The Manager checks a chain of signatures before it writes one byte into the emulator or the client |
| A rogue author | Cannot reach a hotel. Every version is reviewed as a difference to the last approved version, and hotels pin each file by its hash |
| A bad version that passed review | Automatic updates wait some days. The project owner can hold or block a version, and every hotel follows at its next check |
| What may start | The emulator starts a marketplace plugin only when its files are exactly the ones the Manager installed, and never when it is blocked |
| Updates | One click, or automatic per package. The plugin saves, its process restarts with the new files, the emulator keeps running |
| A failed update | The Manager checks that the plugin runs after an update. If it does not, the old version runs again |
| Players after an update | See a small bar: "The hotel was updated. Reload to get the new version." The owner can switch the bar off |
| Uninstall | Removes what the plugin saved, 7 days later, unless the owner chooses to keep it. The emulator deletes from records it keeps itself. No plugin code runs. The owner sees what will be removed first |
| Player property | An uninstall never deletes furni that players own |
| Themes | One look is always on. The standard look of Volt cannot be uninstalled. A player on a removed theme falls back to the default look |
| No changes over the network | A file that only the administrator of the server can write sets the upper limit. Inside that limit the owner chooses |
| Manual upload | Stays, for plugins that are not in the marketplace. Such a package is marked "not checked" and never updates by itself |

One promise this design does not make: an update that went wrong cannot always be undone in full. A plugin can pay a reward, delete a furni or call another service in the seconds it ran. Putting the old file back does not take that back. Section 9.7 says what is promised.

## 2. Goals

1. **One click.** Install, switch on, update and uninstall need no terminal, no file copy and no restart of the emulator.
2. **Safe supply chain.** A stolen author account, a stolen GitHub account, a broken build server or a broken download server must not be enough to run code on a hotel.
3. **Clean uninstall.** After an uninstall with "delete" the database, the folders and the settings hold nothing of the plugin that nothing else needs.
4. **Never without a look.** No action in the Manager can leave players without a working theme.
5. **Plain.** An owner who does not know what a DLL is can do all of it. Every state has one plain sentence and says what to do next.
6. **Fast.** The Browse tab opens at once from a local copy. Long work runs in the background and the page shows progress.
7. **Lean.** The marketplace reuses the package code of the Manager, the plugin process of the emulator and the loader of Volt. It adds no server that must stay online for hotels to work.

Not goals:

- Paid plugins, licences per hotel and payments.
- Ratings, comments and install counts. They need accounts and data from hotels.
- Protection of a hotel whose Manager or server is already taken over.

## 3. Facts today

| Fact | Effect on this specification |
|---|---|
| The Manager already installs, switches and deletes themes, client plugins and server plugins from an uploaded file. The unpack checks paths, file types, sizes, links and name clashes, uses a staging folder and keeps a backup of the old version | The marketplace is a new source for the same steps. The unpack is reused |
| Server plugins run in a plugin process. `plugins reload <id>` restarts that process with the new files | An update needs no restart of the emulator |
| `plugins reload <id>` answers with a summary of all plugins, also when the plugin failed. The Manager waits 3 seconds for an RCON answer. A plugin may take 30 seconds to start | A late answer says nothing. Commands get an operation number and a status with a fixed format (section 9.2) |
| A plugin can stop while rows of its last save were refused. The saved event number can move on all the same. A refused row is left out of the next save until it changes | A stop is no proof of a save, and a second save is no proof either. An update needs a confirmed save (section 9.5) |
| A plugin that fails at its start loses the events that were kept for it | The emulator keeps them and hands them on once (section 9.5) |
| The emulator runs a copy of the plugin folder. The copy that runs can differ from the folder | The status names the files that run, not the files in the folder |
| Nothing says which files may start. Without `state.json` no plugin counts as switched off. The emulator also takes a loose DLL in the plugin folder | The emulator gets a start list and refuses what it does not name (section 9.1) |
| In the `single` mode a reload of one plugin restarts all plugins | Every marketplace server part runs in its own process |
| A client part reaches a player at the next page load. A client part with a `messages` number starts only when the server part has the same number | Old and new parts do not talk to each other by mistake. Players need a page reload, so the bar exists |
| Volt takes a part when the first number of its API or contract version is the same as its own and the second number is not higher. The emulator refuses only an SDK version that is higher than its own | "Needs at least version X" is not the rule. Section 6.2 has one rule for all three |
| Volt tells staff about a part that does not fit. A normal player sees nothing | Volt gets a plain line for players (section 9.8) |
| Volt takes the login ticket out of the page address when it starts | A plain page reload can end at "session expired". The **Reload** button goes through the launch page of the hotel |
| The web server can put the client settings into the page itself | Volt cannot read a number "before the settings". The settings carry their own number (section 9.9) |
| A plugin is trusted code today. It runs as the operating system user of the emulator and can use the whole SDK | Review is the only guard until the plugin process has limits. Third-party code opens in steps (section 5) |
| Most things a plugin makes carry its id in a way that cannot be mistaken: tables `plg_<id>_*`, settings and texts `plugin.<id>.*`, the folder `plugins/.data/<id>`. An id has no dot and no underscore | The emulator can find these without help from the plugin |
| A plugin adds a furniture row only when the hotel has no row with that name. Nothing records which rows a plugin added | A name is no proof. The emulator records each row it adds (section 11.2) |
| Furni of players point at furniture rows. A furni whose row is gone does not load | An uninstall never deletes a furniture row that something points at |
| Data of a plugin that is gone is still used. Kept registrations load at the start of the emulator. A Wired condition of a missing plugin stops its stack. Once-only keys with an end date are removed when they end | Kept data is not asleep. Section 11.5 says what goes on |
| `plugins forget <id>` removes kept Wired boxes, interactions and balls. Nothing drops plugin tables | Uninstall needs one new emulator command |
| The database account of the Manager cannot drop tables | The emulator does all work on plugin data |
| RCON works without a secret when none is set. Two-factor login is a choice of the hotel | Marketplace commands need a secret, and code that nobody checked needs a second factor (section 14.4) |
| Volt drops a stored theme choice that the hotel no longer offers and falls back to `theme.active` or the standard look | The fall-back exists. The marketplace keeps the rule and makes it visible |
| Volt takes any CSS variable name and any text as a theme value | A theme with "values only" is not low risk until the values are checked (section 12) |
| The installers remove and copy the theme folders they ship, and change the theme settings | Two programs would write one folder. Each folder gets one owner (section 9.6) |
| Official plugins have no build pipeline and no signatures. The installer checks downloads against a `SHA256SUMS` file from the same place as the download. An update fetches the next installer and runs it. The installer fetches a helper that runs as the administrator | The registry and the signing are new. The host software must be signed too, and checked before it runs (section 8.5) |
| The fishing plugin brings an avatar effect. The owner copies a file, adds a line to `EffectMap.json` and changes a setting | Copying files is not enough. Hotel resources get typed steps in a later phase (section 6.3) |
| Lamp Glow brings a photo module. It runs in the headless browser of the camera service on the hotel server | Client code also runs on the server. A photo module is code like any other part |
| The HabboRetros plugin sends a player to another site and back to a page in its client folder | That address must not change with a version. It gets a fixed page (section 6.3) |
| The Manager runs as one process and writes its own settings file | Package work runs inside that process. The upper limit of section 10.3 lives in a file the Manager cannot write |

## 4. Overview

```
 Author                     Registry (git + static files)                  Hotel
 +-----------+   request   +--------------------------------+      +---------------------+
 | source    | ----------> | 1. build from source, checks   |      | Plus Manager        |
 | repository|             | 2. review by the project owner |      |  - reads the catalog|
 +-----------+             | 3. second build and signature  |      |  - checks signatures|
                           |    on the owner's computer     | ---> |  - downloads by hash|
                           | 4. catalog + packages on a     |      |  - installs, updates|
                           |    static download server      |      |  - steps back       |
                           +--------------------------------+      +----------+----------+
                                                                              |
                                 RCON: stop, start, status, purge             |  files, start list
                                                                    +---------v----------+
                                                                    | emulator | Volt    |
                                                                    +--------------------+
```

- The registry is a git repository and a folder of static files. No program of the registry talks to hotels.
- A hotel downloads signed files that are the same for every hotel, and the packages it installs. It sends nothing about itself.
- The Manager is the only program that writes into a marketplace folder. The installers leave those folders alone (section 9.6).

## 5. Trust levels and what opens when

Every installed package has one of three levels. The owner sees the level as a badge.

| Level | What it means | Updates | Badge |
|---|---|---|---|
| Official | Written by the Plus project. Reviewed, built and signed by the registry | One click or automatic | "Official" |
| Community | Written by a third party. Every version is reviewed, built and signed by the registry | One click or automatic | "Reviewed" |
| Uploaded | A file the owner uploaded. Nobody checked it | By a new upload only | "Not checked" |

An uploaded package and a marketplace package never share an id without a question. When the owner installs a marketplace package over an uploaded one, the dialog says "This replaces your uploaded Fishing with the reviewed Fishing. What it saved stays." The marketplace package then owns the id. The Manager does not turn an uploaded package into a marketplace package by itself.

Code of third parties opens in this order. Each step needs the guard named next to it.

| Step | What opens | Guard that must exist first |
|---|---|---|
| 1 | Official plugins and themes | Signatures, review, the start list, health check, step back |
| 2 | Community themes with values and pictures only | The same, and Volt checks every value against the contract (section 12) |
| 3 | Community server parts | The plugin process runs with limits of the operating system, and the emulator refuses SDK calls the package did not name (section 13) |
| 4 | Community client parts, themes with CSS or code, photo modules | A full content security policy on the hotel site (section 13). Review stays the main guard |

Review alone is not enough for steps 3 and 4. A reviewer can miss something. The limits make a miss smaller.

## 6. The package

### 6.1 Layout

A package is one zip file with the ending `.pluspkg`. It holds one plugin or one theme.

```
commandlist-1.0.0.pluspkg
  package.json
  server/            the folder that goes to the emulator: commandlist.dll and its libraries
  client/            the folder that goes to Volt: plugin.json and the built files

neon-1.0.0.pluspkg
  package.json
  theme/             the folder that goes to Volt: theme.json and pictures
```

A plugin has `server`, `client` or both. A theme has only `theme`. A package holds no scripts, no SQL, no HTML page and no path outside these folders. No file or folder name in a package starts with a dot. So a package can never bring the marker `.managed` of Plus Manager, or the file `.complete` that the emulator writes into its own copy.

### 6.2 The release description

`package.json` is written by the registry build from what the build made. Nobody writes it by hand. The catalog entry of a version holds the same fields with the same values, next to the fields that only the registry has (section 8.2). The Manager compares them field by field.

```json
{
  "format": 1,
  "id": "fishing",
  "kind": "plugin",
  "name": "Fishing",
  "version": "1.2.0",
  "summary": "Players fish in deep water and sell their catch.",
  "licence": "GPL-3.0",
  "source": { "repository": "https://github.com/plus-emulator/official-plugins", "commit": "4c1f..." },
  "manager": "0.14",
  "server": { "version": "1.1.0", "sdk": "1.3" },
  "client": { "version": "1.1.2", "api": "1.10", "photo": false },
  "messages": 1,
  "uses": ["currency.give", "currency.take", "effects", "storage"],
  "network": [],
  "backTo": "1.0.0",
  "automatic": true
}
```

A theme has `"theme": { "version": "1.0.0", "contract": "1.3", "holds": "values" }` in place of `server` and `client`.

Rules:

- `id` follows the rule of the plugin system: 3 to 24 lower-case letters and digits, the first one a letter. A theme id has 3 to 24 characters and may have single dashes. The Manager accepts shorter theme ids today and Volt does not. The Manager takes the rule of Volt.
- `version` is the one version the owner sees. The parts keep their own versions, which can differ. The build copies them from the built parts.
- **What fits a hotel.** `sdk`, `api` and `contract` fit when the first number is the same as the hotel has and the second number is not higher. Volt uses this rule. The emulator is less strict for `sdk` today. The marketplace uses the strict rule for all three. `manager` is a lowest version. Numbers compare as numbers: 1.10 is newer than 1.9. The emulator and Volt each tell the Manager their versions in a fixed format.
- `messages` is a promise. The same number means: every client version of this plugin that a player can still have open works with this server part. A change that breaks that gets a new number.
- `uses` lists what the server part does with the hotel. The entries are small enough that a new power shows: `players.read`, `currency.give`, `currency.take`, `furni.give`, `furni.take`, `badges.give`, `moderation`, `rooms.read`, `rooms.change`, `looks`, `effects`, `chat`, `wired`, `furniture`, `storage`, `rcon`. The build reads the list from the built DLL and marks what it cannot be sure of. The reviewer decides. Until the emulator enforces the list (section 13), it says what the reviewer found, not what the plugin is able to do.
- `network` lists the hosts that the server part or the client part talks to, other than the hotel. An empty list means none.
- `backTo` is a promise about a range: every published version from `backTo` up to the one before this version can still read the saved data after this version ran. The reviewer sets it and checks the whole range. When it is the same as `version`, there is no way back.
- `automatic` says that hotels may take this version by themselves. The reviewer sets `false` for a version that does something at its start that cannot be taken back, such as a change to saved data or a payout to all players.
- `holds` of a theme is `values`, `css` or `code` (section 12). The registry works it out from the files. The Manager works it out again from the unpacked files and refuses a theme that holds more than it says.
- `plugin.json` and `theme.json` keep their format and their meaning. The emulator and Volt do not read `package.json`.
- The build reads the manifest inside the server DLL and refuses a package where it differs from `package.json`. The emulator checks the same when it loads the DLL.
- A package may hold any file inside its part folders that passes the type and size rules the Manager has for uploads. The Manager works out the receipt from the bytes while it unpacks them, not from a second look at the folder. After it moved a part into its place it compares the folder with the receipt. The receipt holds every path with its size and hash.

### 6.3 Hotel resources

Some plugins need something outside their folders. The fishing rod needs an effect file, a line in `EffectMap.json` and a setting. HabboRetros needs a page address that never changes.

- The first release has no hotel resources. Fishing installs without its own rod and uses its standard effect, as it does today when the owner skips those steps. HabboRetros stays an upload.
- A later phase adds typed resources. `package.json` then names them, for example `{ "type": "avatarEffect", "id": 900, "library": "FishingRod" }`. The Manager has one handler per type. A handler knows how to check, install, record and remove that type, and it keeps what the hotel already has. A resource whose id is taken is not installed, and the owner is told.
- The same phase gives Volt one fixed return page for plugins that send a player to another site and back. The page belongs to Volt, not to a package.
- A package never brings loose files for the hotel files folder.

## 7. The registry

### 7.1 What it is

One public git repository, `plus-emulator/marketplace`, and one folder of static files at `market.plusemu.dev` on Cloudflare R2.

```
marketplace/
  packages/
    fishing/
      package.toml       name, summary, owners, level, pictures
      1.2.0.toml         source repository, commit, changes in this version
  policy/                reserved ids, review rules, build profiles
```

Why a git repository and not a web application:

| | Git and static files | A web application |
|---|---|---|
| A request | A pull request | An author account and a dashboard |
| Review | The difference view and the comments that exist | Must be built |
| History | Public, and anyone can copy it | Must be built |
| What must be defended | Static files | Accounts, uploads, sessions, a database |
| Work for one person | Small | Large |

A web form that opens the pull request for an author can come later.

### 7.2 Source in, package out

An author never uploads a built file. A request names a public source repository and one commit. The registry builds the package from that commit.

- A reviewer can read source. Nobody can review a DLL or a minified script in a useful way.
- The build binds the reviewed commit to the shipped file.
- A difference between two versions is a normal source difference.

Rules for a source repository:

- It has the layout of the plugin template: `server/` with a .NET project and `client/` with a Volt plugin project.
- Dependencies are pinned with lock files that hold hashes. A build that would change a lock file fails.
- No install scripts run for npm packages. No built files are checked in.
- A project file, a build target and a bundler setting can run code during a build. So every build runs in a fresh virtual machine with no secrets, with the build recipe of the registry and not of the author. The network is open only while dependencies are fetched by their pinned hashes.
- The build is repeatable. Two builds of one commit give the same package, byte for byte.

### 7.3 A request, step by step

1. **The author opens a pull request** that adds `packages/<id>/<version>.toml`. For a new package it also adds `package.toml`.
2. **Checks run** on the pull request, without any secret: the id is allowed (section 7.5), the pull request comes from an owner of the package, the version is higher than every published version, the build passes, the static checks ran (section 7.4).
3. **A report** is written into the pull request. It helps the author and the talk about the request. It is not what the project owner decides on.
4. **The project owner reviews on the signing computer.** The signing tool does not trust GitHub, the report or the build server. It:
   - checks the catalog that is signed now and reads from it the last approved commit of this package,
   - fetches the new commit by its hash and shows the source difference between the two commits itself,
   - shows on their own what changed in lock files, dependencies and build files,
   - shows what changed in `uses`, `network`, `messages`, `backTo`, `automatic`, the owners and the kind of theme,
   - builds the package in a sealed virtual machine on that computer and compares it with the build of the registry,
   - shows every line that the signature would change in the catalog and in the list of files.
5. **The project owner signs.** After a touch on the hardware key the tool signs and uploads. The key is never inside the build machine.

Step 5 is the approval that counts. A merge, a release on GitHub or a green build publishes nothing. A package that the two builds do not agree on is not signed.

Official plugins use the same steps.

### 7.4 Static checks and the checklist

The checks do not decide. They point the reviewer at code that needs a close look.

| Part | Flag |
|---|---|
| Server | Reflection, loading of assemblies, native calls, starting processes, raw sockets, file access outside the data folder of the plugin, reading environment variables, dynamic code, network use that is not in `network` |
| Client, theme code, photo module | `eval`, `new Function`, script tags, imports from another site, addresses that are not in `network`, access to the login ticket, cookies or storage of other plugins, code that is not readable |
| Theme CSS | `@import`, `url()` with an address outside the theme folder, SVG files |
| All | Files whose content does not fit their type, a changed build file, a new dependency |

The checklist:

- Does the code do what the summary says, and nothing else?
- Is every entry in `uses` and `network` needed? Was one added in this version, and why?
- Does it give or take currency, furni or badges only with "once only" keys, and only after a check on the server?
- Does the client part trust nothing that comes from the player?
- What does it do at its start and on a timer? Can that be taken back? If not, `automatic` is `false`.
- Is `backTo` true? Can every version from `backTo` on read everything this version writes?
- Does the same `messages` number still hold for every client version that is out?
- Is each new dependency well known and needed? A new dependency gets the same care as the plugin itself.
- Is anything hidden: encoded text, code that is fetched at run time, a switch that depends on a date or on the name of the hotel?

### 7.5 Ids and owners

- An id is free when no package has it or ever had it. An id is never given to a second package.
- Reserved: `plus`, `admin`, `core`, `volt`, `system`, `official`, `standard`, `plugins`, `themes`, `releases`, the device names of Windows, and every first word of a permission key or a rank limit of the hotel, such as `command`, `furni` and `limit`. A plugin with the id `command` would own every key that starts with `command.`. The list is taken from the rows that the hotel ships with, and a test fails when a first word is missing from it.
- The ids of official plugins are kept for the Plus project in the registry only. The emulator and the upload of the Manager refuse the reserved words and the first words of permission keys, so that rule also holds for uploaded plugins. A plugin that a hotel already runs under such an id goes on, with a warning.
- An id that is one letter away from an existing id, has swapped letters or look-alike digits is refused. Plugins and themes share one list of ids.
- `package.toml` names the owners by the number of their GitHub account, with the name next to it. An account name can change hands. The number cannot. Only an owner opens a request.
- The owners of a package have a generation number. Every change of the list raises it: a new owner, one owner more, one owner less. Each version in the catalog carries the generation it was published under.
- A change of owners is a pull request of its own. The project owner checks it with the old and the new owners, outside GitHub.
- A hotel remembers the generation its owner accepted. A version with a higher generation is never taken without a question, also when the hotel skipped the versions between. The owner sees once: "Fishing has new authors: Example. OK?" Buying a well-known plugin to push a harmful update is a known attack, and this is the guard.
- An owner who cannot be reached is replaced only after 90 days of public notice. Without proof the new author takes a new id.

## 8. Signatures

### 8.1 The Update Framework

The registry is a repository of [The Update Framework](https://theupdateframework.github.io/specification/latest/) (TUF). TUF already says how keys are named and replaced, how files end, and how an old file is told from a new one. The Manager does not get a signature format of its own, and no check written from nothing. It uses the TUF client library `tough` at a pinned version. Phase M0 proves with tests that this version does everything this section needs. All keys are Ed25519.

| Role | Signs | Keys | Ends after |
|---|---|---|---|
| Root | Which keys the other roles have | 2 of 3 hardware keys, kept offline in different places | 1 year |
| Targets | The catalog, and the hash and size of every package and picture | The release key: one hardware key of the project owner. A signature needs a touch | 90 days |
| Snapshot | Which versions of the files above are the current ones | A second key on the release hardware key | 45 days |
| Timestamp | "The newest snapshot is this one", every 6 hours | Two online keys, each with a scheduled job of its own, on two separate services outside GitHub. Both must sign | 1 day |

- The Manager has the first root file in its program. A new root file must be signed by the keys of the old one and of the new one. Every root file stays on the download server, so a hotel that was off for a year can catch up.
- **The host software has a repository of its own:** the Manager, the emulator, Volt, the installer and every helper they bring. It has its own root file and its own targets key on a second hardware key. The three holders of the root keys are the same. So the release key of the marketplace can never sign host software, and the host key can never sign a package. One repository with a second role under the targets role would not give this: the targets key could take the role away.
- The project owner signs the targets and the snapshot of both repositories again once a month, also when nothing is new.
- **Rules for a root file.** The Manager refuses a root file that breaks one of them:
  - The timestamp role has exactly two keys and needs both. The snapshot role has exactly one key. So a replaced key always makes the older lists fail.
  - No role names the same key twice, also not under two ids.
  - Hashed file names are on.
  - A root file names its repository: `"plus": { "repository": "marketplace" }` or `"host"`. The Manager and `plus-verify` refuse a root file that names another one or none. So a file server can never hand a hotel the root file of the other repository, also when the same people hold the root keys of both.
  - A root key that was replaced never comes back, like the keys of the other roles.
- **Rules for the signing tool:**
  - A key is replaced, never only dropped.
  - A root, targets or snapshot list is never signed a second time under the same number with other content. The tool keeps a record of what it signed. It writes the signed bytes to a safe place before it writes the record, so a run that broke off can be finished with the same bytes. A record is made only when the tool is told to make one, and only one run uses it at a time.
  - The tool does not sign lists when its copy of the site is behind its record, or when the newest lists on the site do not carry valid signatures. It builds the catalog again from the registry and refuses to sign a catalog file that differs from it. It prints every change of a state and of the owners before it signs.
  - A host file never gets other bytes under a name that was signed. A signed host file is taken away only when the signer names it.
  - To get hotels free of a very high targets number, one root file replaces the targets key together with the snapshot key or a timestamp key. The targets number of a hotel goes down in no other case.
  - A block of a range of versions or of an owner is written into the catalog version by version.
- **Rules for a timestamp job.** A job keeps no list of what it signed, only the highest number. It signs a timestamp only when all of this is true:
  - The number is one higher than the number of the published timestamp, and the published timestamp carries both signatures. The number is not lower than the highest number this job signed.
  - It names the snapshot the job was given. That snapshot carries a valid signature and is not older than the one the published timestamp names.
  - It ends between 12 hours and one day from now.
  - It holds no signature of a key that the root file does not trust for the timestamp.

  So one stolen key cannot make the other job sign a high number, an old snapshot or a list that ends at once, and cannot leave the other job unable to sign the next honest list. After a root file that replaces a timestamp key, the first timestamp is started by the signer with the number that follows the last published one.
- Each of the two timestamp jobs gets the snapshot it must sign through its own safe path from the signing tool. It never signs what the download server gives it. The two jobs share no login, no key and no service. The host repository has two timestamp jobs in the same way.
- When one of the two services is down, no new timestamp appears. After a day hotels install and update nothing until it is back. They keep running.

### 8.2 The files

A file has a name that hotels ask for, and TUF stores it under that name with its hash in front of the whole name, as the library does: `<hash>.packages/fishing/1.2.0.pluspkg`. A version has exactly three numbers.

| Name a hotel asks for | Holds |
|---|---|
| `catalog.json` | All packages, versions and states |
| `packages/fishing/1.2.0.pluspkg` | One package |
| `pictures/fishing.webp` | One picture |

Every file but `timestamp.json` is written once and never changed. The catalog (shortened):

```json
{
  "format": 1,
  "packages": {
    "fishing": {
      "kind": "plugin",
      "level": "official",
      "name": "Fishing",
      "summary": "Players fish in deep water and sell their catch.",
      "icon": "pictures/fishing.webp",
      "owners": { "generation": 1, "accounts": [{ "github": 1234567, "name": "Plus" }] },
      "versions": [
        {
          "version": "1.2.0",
          "published": "2027-01-09T18:12:00Z",
          "package": "packages/fishing/1.2.0.pluspkg",
          "source": { "repository": "https://github.com/plus-emulator/official-plugins", "commit": "4c1f..." },
          "manager": "0.14",
          "server": { "version": "1.1.0", "sdk": "1.3" },
          "client": { "version": "1.1.2", "api": "1.10", "photo": false },
          "messages": 1,
          "uses": ["currency.give", "currency.take", "effects", "storage"],
          "network": [],
          "backTo": "1.0.0",
          "automatic": true,
          "owners": 1,
          "changes": "Fish can be sold in every currency.",
          "security": false,
          "rollout": 100,
          "state": "ok",
          "note": ""
        }
      ]
    }
  }
}
```

- One file holds all packages and all states. One signature covers it, so nobody can mix an old entry of one package with a new entry of another.
- The fields of a version that come from `package.json` are: `version`, `source`, `manager`, the parts, `messages`, `uses`, `network`, `backTo` and `automatic`. The registry adds `published`, `package`, `owners`, `changes`, `security`, `rollout`, `state` and `note`.
- A published version is fixed. Only `state`, `note` and `rollout` of a version can change later. The Manager remembers every version it saw, with the hash and the size of its package file and the level of its package. It refuses a catalog or a list of files in which one of these changed for a known version. The same name can so never get other bytes.
- Texts of the catalog are shown as plain text. The catalog holds no markup and no addresses outside the registry.
- `state` is `ok`, `held`, `withdrawn` or `blocked` (section 10.4).
- The Manager refuses a catalog with a field it does not know, or with a package id twice. A new field needs a new `format` number.

### 8.3 What the Manager checks

On every check, in the order TUF gives. A step that fails stops the check, keeps the last good state and shows one plain line.

1. The limit of section 10.3 allows a contact.
2. The clock is not far behind the last time the Manager trusted. If it is, nothing remote is installed until the clock is right.
3. New root files, one by one.
4. The timestamp: signature, not ended, not older than the one the Manager has.
5. The snapshot and the targets: version, size, hash, signature, end date.
6. The catalog: hash and size from the targets. No known version changed a fixed field.

Before an install or an update:

7. The version is `ok`, it fits the hotel (section 6.2), and the limit still allows it.
8. The package downloads into the private storage of the Manager, not into a folder the web server shows. The download stops at the signed size. The hash is compared.
9. The package unpacks into a staging folder with the checks the Manager already has. `package.json` has the same values as the catalog entry. `plugin.json` and `theme.json` name the same id, versions and `messages` number.
10. Free disk space, a clash with an uploaded package, and local changes to the installed version are checked (section 9.3).
11. The limit and the state are checked once more. Only now files move into the emulator and client folders.

All downloads go to one fixed host and follow no redirect. Every file has a size limit in the program, also the signed lists themselves. Nothing in a package or in the catalog can name another address. HTTPS is not what the Manager trusts. The signatures are.

**What the Manager keeps of this, and where.** The trust state is a folder of its own. It is not in the database, not in the program folder and not in a folder the web server shows. A new Manager version and a restore of the database leave it alone.

| Kept | Used for |
|---|---|
| The signed lists the Manager trusts, with their version numbers | The next check. The numbers never go down, with the one exception TUF has: when a new root file replaces the timestamp key or the snapshot key, the Manager throws away the timestamp and the snapshot it trusted, both of them. This is how hotels get free of a stolen key that signed a very high number |
| The last catalog | Showing **Browse** and **Installed**, also when it is old |
| Whether the catalog is fresh | An install or an update needs a catalog whose timestamp has not ended. An old catalog is for looking only |
| Every block the Manager ever saw | A block stays in force when the registry cannot be reached, and after a restore |
| When the Manager first saw each version, and the fixed facts of each version: its fields, the hash and size of its package file, its level | The wait of section 10.2, and the check of step 6 |

When the folder is gone on a hotel that has marketplace packages, the Manager installs nothing from the marketplace. An administrator starts it again with a command on the server. Blocks come back with the next check.

### 8.4 What an attacker gains

This table holds while the Manager, the emulator, Volt and the hotel server themselves are not taken over. It says what an attacker gains. It does not say that nothing happens.

| What is taken over | What the attacker can do | What limits it |
|---|---|---|
| The account of an author | Open a request | Review of every version. No way to publish |
| GitHub, or the registry repository | Change code, pull requests, the report and the build | Nothing is published without the hardware key. The signing tool fetches the commit, shows the difference and builds by itself |
| The build server | Build a wrong package, write a false report | The second build on the signing computer gives another hash. The package is not signed |
| The download server, or the network of a hotel | Hold back new files, serve old ones, see which package an address fetches | Signatures and hashes. The timestamp ends after a day. Then the Manager says that its copy is old and installs nothing |
| One of the two timestamp keys | Nothing. Both must sign | The root replaces the key |
| Both timestamp keys | Keep hotels on an old catalog for up to 45 days, so that a hold or a block does not reach them in that time. Sign a very high number, so that hotels refuse the real timestamp until the keys are replaced. Nothing can be added or changed | The two keys are on separate services. The end date of the snapshot. The root replaces the keys, and hotels then take the real timestamp again |
| The release hardware key | Nothing alone. With both timestamp keys or the paths of both timestamp jobs: publish a harmful version, change a state, change a rollout. It cannot sign host software | The wait before automatic updates (section 10.2). The root replaces the key. The watch job raises an alarm |
| The host key | With both timestamp keys of the host repository: publish a harmful Manager, emulator, Volt or installer. It cannot sign a package | The root replaces the key. The watch job. No hotel updates its host software without an action of its administrator |
| One root key | Nothing | Two of three are needed |
| The signing computer of the project owner, while the key is in it | Approve a harmful version. Give a false date. Open a version to all hotels at once. Change a badge. Block good packages | This is the centre of trust and stays one. The touch on the key, a computer used only for signing, the wait that counts from when a hotel first saw a version, and the watch job reduce it |
| The session of a panel admin | Install official packages, switch packages on and off | Code that nobody checked, new powers, a step back, deleting data and changes to logins and rights ask for a fresh check (section 14.4) |
| The session of a panel admin, inside 10 minutes after a fresh check | Everything that admin may do | The audit log. The limit file |

**The watch job** runs outside GitHub and outside the signing computer. It keeps its own copy of every signed list it ever saw. It raises an alarm when the download server serves something that does not continue that copy, or a version nobody announced.

### 8.5 The host software is part of the chain

A changed Manager skips every check of this document. Today the installer takes the Manager, the emulator and Volt from GitHub and checks them against a `SHA256SUMS` file from the same place. An update fetches the next installer and runs it. Who controls that place replaces all of it.

So phase M0 does this:

- Every release of the Manager, the emulator, Volt and the installer is signed in the host repository.
- **Everything that runs is in a signed release.** A program that an installer fetches by itself, such as the maintenance helper that runs as the administrator, is part of a signed release or a signed file of its own. Nothing that runs is fetched from a place without a check.
- A small program, `plus-verify`, checks a downloaded file against the host repository. It has the first root file inside. The installer puts it on every hotel, also on a hotel without the Manager. The update commands call it before they run a new installer or put a new program in place. The check comes first, the run second. The file it checks is in a folder that only the administrator can write, and it is not a link. Every run after the first says that the hotel is set up, so a trust state that is gone is an error and not a fresh start.
- An update never installs an older release than the one that is installed. An administrator who wants that says so on the server.
- The first install of a hotel has nothing to check with. It trusts the place the installer came from. The install page shows the hash of the installer and how to check it.

Until this is done, this document does not claim protection against a taken-over GitHub account.

### 8.6 When something goes wrong

1. **Hold** the version. This takes minutes and one touch on the release key.
2. **Block** it when it does harm (section 10.4).
3. **Replace a key** that was stolen or lost: two root keys sign a new root file. Hotels take it at their next check.
4. **Say it in public** on the project site: what happened, which versions, what an owner should do.
5. Hotels that are off the network learn nothing (section 10.3). The notice says how they check by hand.

### 8.7 What is not used

| Tool | Why not |
|---|---|
| A signature on each package file | The targets file already binds the exact bytes of every package |
| Build attestations of GitHub (Sigstore) | They prove where a build ran. They do not prove that the source is good, and they trust the build server. They can be added later as public evidence |
| Minisign or a format of our own | Signing a file is the small part. Freshness, replacing keys and telling old from new would have to be invented again |
| A signing key per author | Every version is reviewed and built by the registry. An author signature would let nobody install anything, and it is one more key that can be lost |
| A hash check of scripts in the browser | The hash would sit next to the script, in a file the same program writes. It adds little. It can come back when the hashes can be kept where the Manager cannot write |

## 9. Install, update and step back

### 9.1 The start list

The emulator must know which files may start. The Manager writes one small file for that, `marketplace/managed.json` next to the plugin folder. The folder of the file can be written by the Manager only. The emulator and its plugins can read the file. They cannot change it and cannot put another file in its place.

```json
{
  "format": 1,
  "plugins": {
    "fishing": { "install": 3, "files": "sha256:9f2c...", "state": "on",
                 "before": { "files": "sha256:51d0...", "afterRun": true } },
    "weather": { "install": 1, "files": "sha256:07aa...", "state": "blocked" }
  }
}
```

- `files` is one hash over the server folder. The Manager works it out from the checked package. Files that the emulator adds to its own copy are left out.
- `before` is there only while an update runs. It names the files of the version that was stopped. `afterRun` says whether that version may come back also after code of the new version ran. The Manager works it out from `backTo` (section 9.5).
- `state` is `on`, `off` or `blocked`.
- `install` is the number of this installation (section 11.5).
- Every marketplace server folder holds a small marker file, `.managed`, with the id and the installation number: `{ "id": "fishing", "install": 3 }`. The list and the marker agree when the id and the number are the same.
- **The hash, exactly.** Take every file in the server folder and below it, but not the marker `.managed` and not a file `.complete` at the top of the folder. A file with one of these names in a folder below counts. A path that holds a tab or a line feed has no hash, so such a folder never starts. The same goes for a folder that holds a link, a special file or a name that is not valid text. Empty folders do not count. Names are taken as they are on the disk, with no change to their letters. Write one line per file: the path from the folder with `/` between its parts, a tab, the size in bytes, a tab, the SHA-256 of the file in lower-case hex, and a line feed. Sort the lines by the bytes of the path in UTF-8. The hash is the SHA-256 of all lines, written as `sha256:` and lower-case hex. The Manager and the emulator must get the same value, so both follow this form to the byte.

Rules of the emulator, on every way a plugin can start: its own start, a start command, a restart after a crash:

1. It reads the start list again.
2. A plugin is a marketplace plugin when the list names its id, or when its folder has a marker. One of the two is enough.
3. A marketplace plugin starts only when the list and the marker agree, the list says `on`, and the copy the emulator is about to run has the hash of the list. The emulator checks the copy, not the folder.
4. In every other case it does not start. That is also the rule when the list is missing or broken, and when a marker is gone.
5. A second folder or a loose DLL that names the id of a marketplace plugin is refused.
6. `blocked` never starts.
7. A plugin that neither the list nor a marker names is an uploaded plugin and starts as today.
8. A marketplace plugin always runs in a process of its own.

At its start and before every job, the Manager compares its receipts with the list and the markers and writes again what is missing. It writes a marker only into a folder whose files have the hash of its receipt, and it never writes `on` for an entry it did not find as `on`. It knows a block from its own database, so a list that is broken or gone comes back with every block in it. It keeps a copy of a broken list. The upload pages refuse the id of a marketplace package. A folder that lost both its marker and its entry looks like an upload to the emulator. Only a restore or a copy by hand can do that, and the restore rule of section 15 puts both back before the emulator starts.

The Manager writes the list by putting a finished file in its place, so the emulator never reads half a file. The Manager can write it while the emulator is down. A block is in the list before the Manager does anything else.

The console of the emulator can still switch a marketplace plugin off. The Manager then shows it as off. The console cannot start what the list does not allow.

### 9.2 Operations and status

The commands for marketplace work are refused when RCON has no secret. The installer sets a strong one. They are refused from the chat in the game.

Every command that changes something carries an operation number that the Manager made. Each command of a job has a number of its own. The emulator remembers the number with the plugin and the command. A command with a number the emulator already knows changes nothing and answers with the state of that operation as it is now. A stop that was `done` and has ended since answers `ended`, not `done`. So the Manager can ask twice without harm, and never gets an old success.

| Command | What it does |
|---|---|
| `plugins stop <id> <operation>` | A confirmed save, then a stop (section 9.5). With `now`: end the process at once and do not call the plugin. That is for a blocked plugin |
| `plugins start <id> <operation> [after <stop>]` | Reads the start list, checks the copy and starts the plugin. The answer comes at once. The result is in the status. In an update it names the stop it follows. When that stop has `ended`, the start is refused |
| `plugins cancel <operation>` | Ends an operation that waits. A plugin that was stopped for it starts again when the start list allows it |
| `plugins status <id>` | Changes nothing |

How the commands meet each other:

- **A stop holds.** After a stop the plugin stays off until a start, a cancel, or the owner's `enable` or `reload` on the console. A start that the emulator refuses before a process got the files ends no stop: the stop holds on and keeps its result.
- **A cancel of a stop brings the plugin back.** When the stop ended a plugin that ran, the cancel reads the folder and the start list again and starts the plugin when the list allows it. That is also so after a start that failed.
- **A second stop takes over the first.** A stop of a plugin that another stop holds remembers that the plugin ran. A cancel of the stop that holds last brings the plugin back. A start that follows a stop names the stop that holds last.
- **A start is the owner's word.** It removes an "off" that the owner set on the console. It does that before the process starts, so a start never fails while the plugin runs.
- **A result is what runs.** `done` for a start means that the process runs and the plugin is `Active`. A cancel that meets a start which just finished leaves no plugin shown as `Active` without a process.
- **Order.** The emulator takes the commands in the order in which it got them.
- **Memory.** The emulator keeps the last 256 finished operations of a plugin. An older number is not known any more.

The status has a fixed format:

```json
{ "id": "fishing", "boot": "c41d", "operation": "5d0e", "result": "done", "reason": "",
  "state": "Active", "version": "1.1.0", "files": "sha256:9f2c...", "messages": 1,
  "start": 42, "restarts": 0, "ran": true, "savedEvent": 18233, "doneEvent": 18251, "refused": [],
  "sdk": "1.10" }
```

- `boot` is new at every start of the emulator. A changed `boot` tells the Manager that the emulator forgot its operations.
- `result` is `running`, `done`, `failed`, `ended` or `cancelled`.
- `files` is the hash of the copy the process was given.
- `reason` is a sentence for people. `reasonCode` is a fixed word for the Manager, such as `calls_still_run` or `ended_old_version_back`. The Manager decides by the word and never by the sentence. The list of words is part of the RCON documentation of the emulator.
- `ran` says that this operation gave files to a process. It does not change after the operation ended. Code of a plugin can run and change data before the plugin is `Active`. Files that the emulator refused never ran.
- `refused` names at most 100 rows of the save that was refused. `refusedCount` is their full number.
- `notRegistered` names what the process that runs now tried to register and the emulator refused, at most 20.
- `savedEvent` is the number of the last event whose save the database confirmed. `doneEvent` is the last event the plugin finished.
- `sdk` is the plugin SDK version of the emulator.
- `state` is `Unknown` when the emulator has not seen the id.
- The emulator can add a field later. The Manager takes no notice of a field it does not know.

What the Manager does with an answer:

| What the Manager learns | What it does |
|---|---|
| The operation is `done` | Goes on |
| The operation is `failed` | Steps back |
| The operation is `ended` or `cancelled` | What the Manager thought is no longer true: the emulator may have started the plugin again. The Manager reads the status and settles the job before it changes one more file |
| No result in time | Sends `cancel` and waits for the answer. It does not guess |
| No answer at all, or RCON is down | The job waits as "recovering". The Manager changes and deletes no file. It asks again |
| `boot` changed | Compares the files, the start list and the status with its journal, then goes on or steps back. It takes it that a new version it had asked to start did run (section 9.7) |

Silence is never taken as success, and never as a stop.

### 9.3 The job and its journal

Every install, update and uninstall is one job. A package has one job at a time. A second click on the same button shows the running job.

One lock covers package jobs, uploads, theme settings, backups, restores and updates of the hotel software. It is a lock file on the disk, the one the backup of the installer already uses. The installer and the Manager both take it. A lock in the memory of the Manager would not stop the installer. Only the administrator and the account of the Manager can open the file, so a plugin cannot hold the lock. A job that needs a backup first (section 9.7) lets the backup run and end before it takes the lock. Then it takes the lock and checks again that the installed version is still the same.

The Manager writes to its database what it is about to do, does it, and writes that it is done. The states of a job:

| State | What is true when it is written |
|---|---|
| Verified | The signatures are checked. The package is downloaded and has the signed hash |
| Prepared | The package is unpacked on the same disk as its target. The receipt and the hash for the start list are worked out. Before it unpacks, the Manager checks the free space of the disk: four times the signed size of the package and 100 MB more. With less the job ends with "The disk is too full." and changes nothing |
| Stopped | The emulator confirmed the save and the stop |
| Replaced | The old server folder is moved aside, the new one is in place, the start list names the new files |
| Started | The emulator took the start command |
| Observed | The health check passed (section 9.5) |
| **Committed** | The receipt and this state are written in one step of the database. This is the point of no return |
| Published | The client files point at the new version. The plugin is in `plugins.enabled` when it is on, and only then. An update of a plugin that is off leaves it out |
| Finished | The revision for the bar is raised. `before` is out of the start list. Old folders are cleaned up |

- **Before Committed** a failure steps back, in reverse order.
- **After Committed** the job only goes forward. A step that fails there is tried again. Players get the new client files only after the decision is written down, so no step back ever has to take them away. A revision file that cannot be written never takes a plugin down.
- **Every step back follows section 9.7,** also one after a crash or an error of the disk or the database. When the rules do not allow the old version, the plugin stays off.
- Folders move by a rename on the same disk. A folder is the old one or the new one, never a mix.
- A folder that was moved aside is never written over. It goes away only when the rules of section 9.6 allow it.
- **After a crash or a restart of the Manager** a job that is not finished is "recovering". The Manager does not trust its last line alone. It looks at the folders and their hashes, the start list and the status of the emulator, and then goes on or steps back. It goes on with the step that would have come next: a job that stops no plugin goes from Prepared to Replaced, also after a restart.
- A job the Manager cannot settle becomes "needs you". The page says what is known and what to do: "Plus Manager cannot tell which Fishing is running. Start the emulator, then click **Check again**."
- **Local changes.** The Manager compares the installed files with the receipt: a changed file, a file too many, a file missing. Then somebody changed them. Automatic updates pause for this package, and an update by hand asks first.
- A block is checked before every step that starts code (section 10.4).

### 9.4 The cases

| Case | What happens |
|---|---|
| Install | Verified, Prepared, files in place, start list entry with `off`, Committed. The emulator need not run. The plugin stays off |
| Install and switch on | The same, then the start list says `on`, start, health check, and the client part goes into `plugins.enabled`. When the first start fails, the plugin stays installed and off, and the row says why |
| Switch on, switch off | A switch on writes `on` to the start list, sends `start`, and puts the client part into `plugins.enabled` after the server part runs. A switch off takes the client part out first, sends `stop`, and writes `off` to the start list only after the emulator confirmed the stop. So a stop whose save is refused leaves a plugin that the emulator can start again. When a step fails, the start list and `plugins.enabled` are both as they were before. A first start after an install or an update is watched like in the row above |
| Update of a plugin that is off | New files, new entry in the start list, still `off`. An update never switches a plugin on |
| Update of a plugin that is on | Section 9.5 |
| A plugin with only a client part, or a theme | No step with the emulator. The files are checked, put in place and pointed at (section 9.6). The switch of the plugin is its place in `plugins.enabled` |
| A plugin with only a server part | No step with client files, and no bar |

### 9.5 Update of a plugin that is on

1. **Verified and Prepared.** The new client files are put next to the old ones. Nothing uses them yet.
2. **Confirmed save.** The Manager sends `stop`. The emulator:
   - stops handing events to the plugin and keeps new events for it, in order,
   - lets the plugin finish what it has and holds its timers. This is a pause. It can be undone,
   - asks for a save. The save holds every changed row, also rows that an earlier save refused,
   - writes the save in one step of the database: all rows and the event number, or nothing. One refused row refuses the whole save, and the event number does not move,
   - counts the save as confirmed only when that step is done and the saved event number is the number of the last event the plugin got.

   **Not confirmed:** the emulator ends the pause. The same process goes on with its timers, its events and its rows that are not saved. It answers `failed`. Nothing has changed. The owner sees: "Fishing could not save. It was not updated." A second try saves the refused rows again. It cannot pass by leaving them out.

   **Confirmed:** only now the plugin stops for good. The emulator runs its stop code, saves what the stop code changed by the same rule, ends the process and answers `done` with `savedEvent`. Nothing of the plugin runs after that last save. When that last save is refused, the update does not go on: the emulator starts the same version again and answers `failed`. What the stop code changed is lost, as at every stop today. The status and the log name the rows.
3. **Replaced.** The Manager moves the old server folder aside and puts the new one in place. It writes the new hash into the start list as `files` and the old hash as `before`. It sets `afterRun` to true when the old version is not older than `backTo` of the new one.
4. **Started.** The Manager sends `start` with the number of the stop.
5. **Observed.** The health check:
   - **Good:** the plugin is `Active`, `files` and `version` are the expected ones, nothing it must register was refused, it answered two check marks, and after 2 minutes it is still `Active` with the same `start` and no restart.
   - **Bad:** it is `Rejected`, `Failed` or `Disabled`, or not `Active` after 60 seconds, or it restarted inside the 2 minutes.
   - A check mark goes through the same queue as the events of the plugin. An answer proves that the queue moves.
   - Error reports that come from players never count. A player could send them on purpose.
6. **Committed, Published, Finished** (section 9.3).

**The new version is live from step 4 on.** Its code runs and can change data before it is `Active`. The 2 minutes watch a plugin that players use. What it does in that time is real.

**Who gets the kept events.** There is one hand-over:

- The kept events go once, to the first version that is `Active` after the stop. That is the new version, or the old version after a step back.
- The emulator keeps them under the id of the plugin. It keeps them also when it refuses the new files.
- After the hand-over the normal rule of the plugin system holds: a version that stops with a confirmed save leaves nothing to hand on. For a version that fails without one, the events after its last confirmed save go to the version that starts next.

**The stop has an end.** From the stop until the hand-over the emulator waits 5 minutes at most before it begins to put things right, and keeps at most as many events as its buffer holds. It does not matter why there was no hand-over: no `start` came, or the new files were refused, or the new version did not get to `Active`. Then the emulator ends the operation by itself:

- **No process of the new version was started:** its files were refused, or no `start` came. The emulator starts the stopped version again from the copy it still holds, and hands it the kept events. It may do so while the start list names those files as `files` or as `before`. The data is as the old version left it.
- **A process of the new version was started:** its code may have changed data. The emulator first makes sure that this process has ended and that its writes are done. Then it starts the stopped version again only when `afterRun` is true. If not, the plugin stays stopped until a person decides.
- When the list names the old files no more, the plugin stays stopped. That is the case after a block.
- The status says `ended`, and how many events were dropped when the buffer was full.
- A later command with a number of this update is refused.

So after a Manager crashed in the middle of an update, the emulator begins to bring the feature back after 5 minutes at most. Waiting for the writes of the new version and starting the old one can take some time more. The one exception is a new version that ran and that the old version cannot follow. When the Manager comes back, it sees `ended`, puts its files and the start list back and marks the job as failed.

An emulator that stops loses the events it kept, as it does today.

### 9.6 Client files and themes

- The server part goes to `plugins/<id>/` of the emulator, as today.
- A client part and a theme get a folder per version: `plugins/<id>/releases/<version>/`. The file `plugins/<id>/plugin.json` stays the full manifest of the version in use, and gets one new field: `"base": "releases/1.2.0/"`. Volt reads every path of the manifest and every `asset()` from that base. A page keeps the base it started with. The same holds for `theme.json`.
- So a new client version is switched on by replacing one small file. An open page still finds every file of its old version. A step back is the same small file again.
- `base` is written by the Manager only. Volt takes a `base` only in the form `releases/<name>/`. An address, a path that starts with a slash and a path with `..` are refused. The loader of photo modules in the camera reads `base` the same way.
- The root manifest also carries the number of the installation, for section 11.6.

**Which versions stay on the disk:**

- the version in use,
- the version before it, as long as a step back to it is possible,
- every version that a job still needs.

Other versions go away 7 days after they were last in use. A page that was open longer can ask for a file that is gone. Volt then offers a reload and shows no plugin error.

**One owner per folder.** A theme or client plugin folder with a `releases` folder belongs to the Manager. The installers do not remove it, do not copy over it and do not change its place in the theme settings. Themes the installer ships today stay with the installer until they exist as packages. An install from the marketplace takes the folder over.

### 9.7 What a step back promises

There are two different things: a step back that the Manager does by itself during an update, and **Go back to the last version**, which the owner asks for.

**By itself, during an update:**

| Moment of the failure | What happens |
|---|---|
| Before the old plugin stopped | Nothing changed. The old version runs |
| The emulator refused the new files, so no code of the new version ran (`ran` is false) | The data is as the old version left it. The Manager puts the old server folder and the old start list entry back and starts the old version. The kept events reach the old version. The owner sees: "Fishing 1.2.0 did not start on your hotel. Fishing 1.1.0 is running again." |
| Code of the new version ran (`ran` is true): it failed at its start, or it fails the health check | The Manager makes sure that the new process has ended. Then it does the same, when the old version is not older than `backTo` of the new one |
| The same, and the old version is older than `backTo` of the new one | The plugin is switched off. The owner is told why and what to do. The new version ran, and the old version might not read the data any more |
| The old version does not start either | The plugin is switched off. Both versions and all data stay. The owner gets one clear line and the details |
| The old version is blocked | It is never started again. The plugin stays off |
| The old version is held or withdrawn | It runs again. It was running on this hotel before the update, and the table of section 10.4 lets it run where it is installed. The note or the warning shows again |

Every step back by itself needs three things: the old files are still there with the hashes of their receipt, the data fits by the rule above, and the old version is not blocked.

**Somebody switched the plugin off in the emulator console during the update.** The Manager puts the old files and the old entry back and leaves the plugin off. The version is not marked as failed. The owner sees one line that says so.

**A start that comes too early is no failure.** While calls of the stopped version still run, the emulator refuses a start with `calls_still_run`. The Manager waits and sends the start again. It never marks a version as failed for this.

**When the Manager cannot know, it takes the careful side.** The emulator forgets its operations when it starts again. When the emulator forgot the operation, or the Manager cannot find out for another reason whether the new version ran, the Manager takes it that it ran. Before it starts the old version, it also waits until all writes of the new version are done. The Manager does not try a version that failed again by itself.

**Go back to the last version**, by the owner. All of this must be true:

- The version is the exact one the receipt names as the one before: the same package hash.
- Its files are still on the disk and have the hashes of their receipt.
- It is `ok` in the catalog now, and it fits the hotel now.
- It is not older than `backTo` of the version in use.
- The admin may install plugins and passed a fresh check (section 14.4).

After it, "Update by itself" is off for this package until the owner switches it on again. The version numbers the Manager trusts never go down because of a step back. Going back is a decision of the owner about one package. It is written to the audit log.

**What is not promised:** effects of the time in which the new version ran. A step back restores files, never the database of the hotel. A table or a column that the new version added stays. `backTo` says whether the old version can live with it. An update to a version whose `backTo` is higher than the installed version needs a person, and the Manager makes a backup of the hotel database first and goes on only when the backup is done. The dialog says before: "If Fishing 2.0.0 fails after its start, Fishing stays off. The old version cannot read the new data."

### 9.8 Old and new parts at the same time

| Case | What the player sees |
|---|---|
| The server part changed, `messages` did not | Nothing. The old client part goes on with the new server part. The promise of `messages` covers this |
| The server part changed and `messages` changed | Volt stops the old client part. The player sees: "Fishing was updated. Reload to use it again." Today only staff sees a line. Volt gets the line for players |
| The same, in the 2 minutes of the health check | A player who loads the page gets the old client part, which waits. The feature is back for that player after the update is done and a reload |
| Only the client part or a theme changed | The change comes with the next page load |
| The plugin was switched off or removed | A client part with a server part stops when the emulator sends its list. A plugin with only a client part goes on in an open page until that page loads again |

- The emulator takes a message from a client part only when that client part said "ready" with the `messages` number of the running server part, for the current start. A client part must not wait for an answer of the server to finish its own start.
- This guards against mistakes, not against a player who changes the client. The server part checks every message, as before.

An update needs no restart of the emulator. A package that does not fit the hotel says "Update the hotel first" and is not offered for install.

### 9.9 The bar

- **Setting:** "Tell players when an update needs a reload". It is on at first. The owner can switch it off.
- **How:** the Manager writes a small file at one fixed public address of the client: `configuration/marketplace-revision.json`, with `{ "revision": 187, "notify": true }`. The address is the same for every way Volt can load its settings. The web server sends the file with "do not store". Volt asks for it about every 2 minutes, only while the tab is visible.
- **The first number.** The Manager also writes the revision into the client settings. Volt takes its first number from the settings it started with, however they came: in the page, by a request or encrypted. So Volt never remembers a newer number than the settings it runs. The Manager changes the files first and raises both numbers last. A player who loads the page in between can get the bar once too often, never once too few.
- **When:** the Manager raises the revision after a job changed a client part, a theme that players can use, or a `messages` number. A change of a server part alone raises nothing.
- **Not too often:** several changes in one run give one revision. Volt shows one bar. **Later** hides it for that revision. The bar covers nothing and never reloads by itself.
- **Reload** opens the launch address of the hotel, which gives the client a fresh login ticket. The owner sets that address once in the Manager. It is an `http` or `https` address of at most 2,000 characters, without a user name or a password in it. Volt never uses the old ticket again. Without a launch address the bar has no **Reload** button and says: "Open the hotel again to get the new version." **Later** is on every bar.

- **The names.** In the client settings: `"marketplace.revision": 187`, `"marketplace.launchUrl": "https://hotel.example/play"` and `"plugins.purged": [{ "id": "fishing", "install": 3 }]`. In the root `plugin.json`: `"install": 3`. With no `marketplace.revision` in the settings Volt never asks for the revision file.
- **The words.** With a button: "There is a new version. Reload to get it."
- **Two cases show the bar also when the owner switched it off:** a file of the version that the page runs is gone from the server, and a part that ran in the page no longer fits its server part. Without a reload that plugin does not work for the player.

This way needs no command in the emulator and also works for themes, for plugins with only a client part, and while the emulator is down.

## 10. Updates and the way out

### 10.1 What the owner sees

- A package with a newer version shows **Update** and one plain line of what changed. The menu entry **Plugins** shows the number of updates.
- Each package has the switch **Update by itself**. It is off at first.
- **Update** by hand can take a version that is still in its wait or not yet open to this hotel. The dialog then says: "This version is new. Most hotels do not have it yet."
- A button that updates all packages at once is not in the first release. When it comes, it follows the rules of automatic updates.

### 10.2 Rules for automatic updates

The Manager checks every 6 hours, at a minute that differs per hotel.

An automatic update is installed only when all of this is true:

| Rule | Why |
|---|---|
| The limit file allows automatic updates, the choice of section 10.3 is "Update by itself", and the switch of this package is on | Three people can say no: the administrator of the server, the owner for the hotel, the owner for this package |
| The wait is over: 3 days (official) or 7 days (community), plus up to 24 hours that differ per hotel. The wait counts from the later of two times: the signed time of the version, and the time this hotel first saw it | A harmful or broken version is found and held before most hotels take it. A false date in the catalog cannot shorten the wait |
| The hotel is inside the `rollout` share of the version. The share is 100 unless the project owner sets a lower one for a version. The place of a hotel is worked out from a secret that never leaves it, the id and the version. It is the same at every check | The project owner can open a version to a part of the hotels first |
| The state is `ok` | Not held, withdrawn or blocked |
| The version has `automatic: true` | The reviewer found nothing at its start that cannot be taken back |
| `uses` and `network` did not grow, no part with code was added, a theme did not move to `css` or `code`, and the owners are the ones this hotel accepted | New powers need a person who says yes |
| The first number of the version did not change | A new main version can change how a feature works |
| The installed version is not older than `backTo`, and it is not blocked | There must be a way back |
| The version fits the hotel | Otherwise it would not start |
| The installed files have no local changes | Somebody changed them on purpose |
| This version did not fail on this hotel before | No loop of tries |
| The time is inside the quiet hours, when the owner set them. No backup, maintenance or other job runs | A restart of the plugin stops the feature for some seconds |

- A version with `security: true` shows as "Security update" and is listed first. It changes no rule. An update by hand has no wait anyway.
- An update that waits for a "yes" shows one line: "Fishing 2.0.0 needs your OK: it can now also give badges."
- A package that was installed by upload never updates by itself.
- Every automatic update is in the audit log, with the name of the admin who switched "Update by itself" on. When that admin has no account any more, or lost one of the two rights, the package stops updating by itself until another admin switches it on.
- **The rules are checked again right before the plugin stops**, and before files move when no plugin stops: the three switches, the quiet hours, that no backup or maintenance runs, and that the hotel lock can be taken. When one fails, the job ends and nothing changed. The version is not marked as failed.
- **A version counts as failed here** only when it could not start, failed its health check, or could not save. A busy lock, a job that took too long, a switch-off in the console and a job that somebody gave up do not count.
- A job of one package that waits for the owner does not hold back the updates of other packages.
- A new photo module is a part with code.
- The quiet hours are times of day in the time zone of the server. They can cross midnight.
- **An OK counts for what the owner read.** The page sends back a mark of what it showed: the version, the hash of the package, each new point and the owners. When one of them is different at the click, the Manager shows the new text and asks again.

### 10.3 The limit and the choice

**The limit** is a file that only the administrator of the server can write: `/etc/plus-manager/limits.toml` on Linux, and a file under `ProgramData` with the same rights on Windows. The Manager cannot change it, so no panel admin can.

```toml
network = "on"              # "on" or "off"
automatic_updates = true
community_packages = true
uploads = true
hotel_updates = true
```

- The installer writes the file. Without the file everything is allowed. A file the Manager cannot read or understand allows nothing, and the page says so. An empty file is such a file. A key that a file leaves out is allowed.
- The Manager reads the file for each request, when a job starts, and once more before files move.
- `uploads` also covers the pages that upload a theme or a plugin today. Clothes and furniture files are no code, so this limit does not cover them. The pages for such files never write into the folders of themes and plugins or into the client settings.
- `hotel_updates = false` means that the Manager does not check for and does not install updates of the hotel software. The administrator still can, with the update command on the server.
- All five set to off or false is the one switch for "nothing changes this server from outside".

**The choice** of the owner, on the page **Updates**, inside the limit:

| Choice | What the Manager does |
|---|---|
| **Update by itself** | Checks, and installs updates for the packages whose switch is on |
| **Tell me** (at first) | Checks and shows updates. Installs nothing without a click |
| **Only when I look** | Contacts the registry only when an admin opens **Browse**, clicks **Check now**, or installs, updates, repairs or goes back to a version. Such an action needs the newest catalog and the package |

With `network = "off"` the Manager never contacts the registry: no catalog, no downloads, no pictures. The page says so in plain words: "This server does not contact the marketplace. Warnings about harmful versions do not reach it." Blocks that the Manager already knows stay in force.

Backups have their own settings. The limit file does not stop them.

### 10.4 Held, withdrawn, blocked

The project owner can change the state of a published version. It is a signed change of the catalog.

| State | Meaning | Install or update by hand | Automatic update | Where it is installed | **Go back** to it by the owner |
|---|---|---|---|---|---|
| `ok` | Good | Yes | Yes | Runs | Yes |
| `held` | Being looked at | No | No | Runs, with a note | No |
| `withdrawn` | Has a bug | No | No | Runs, with a warning and the reason | No |
| `blocked` | Does harm | No | No | Switched off | Never |

What a block does on a hotel that has the version:

1. The Manager writes `blocked` into the start list. It does this first, and it can do it while the emulator is down.
2. It takes the client part out of `plugins.enabled` and the photo module out of the camera. A blocked theme leaves the choices (section 12).
3. It sends `stop` with `now`. The emulator ends the process and does not call the plugin.
4. It shows a red note with the reason. The data stays.

- **A block wins over a job.** A job checks the blocks before every step that starts code. A block that arrives during a health check ends the job and the plugin.
- When the emulator does not answer, the row says "Blocked. Waiting to stop Fishing." and the Manager keeps trying. After a start of the emulator the plugin stays down, because of the start list.
- A block can name one version, a range of versions or every package of one owner.
- A block does not wait for quiet hours and does not need "Update by itself". It needs a contact with the registry.
- A block can only switch off. It holds no command and no SQL.
- When a blocked theme is the default look or the only look, the Manager switches to another look in the same write (section 12).
- **A block that was a mistake** ends only by a newer signed catalog that sets the version to `ok` with a note. An `ok` without a note lifts nothing. The owner sees "The block of Fishing 1.2.0 was lifted" with the note and switches the plugin on by hand. A catalog that cannot be reached, or an entry that is missing, never lifts a block.
- An upload of a package whose id or files are blocked is refused. One blocked version of an id is enough to refuse every upload with that id.
- **After a restore of a backup** old client settings, old manifests and old theme choices can be back. The restore ends with the command `plus-manager marketplace reconcile`. It puts every known block back into the start list, the client settings, the theme choices and the camera, and writes missing markers again. It runs before the emulator starts and before the web server gives out the restored files. When it fails twice, the emulator starts, because its start list is kept and still decides there. The client stays closed until the command has run, and the message names that command.
- Code that already runs in the page of a player cannot be taken back from outside. For a serious case the owner can end all sessions, so that every player loads the client again.

### 10.5 What the registry learns

- Every hotel downloads the same signed files. The Manager decides on the hotel what fits. It never sends a list of what is installed.
- The download server sees an address, a time, and which package an address fetches. It gets no name of the hotel, no lasting number of the installation and no data of players.
- The Manager downloads pictures of the catalog itself and serves them from its own address. The browser of an admin never contacts the registry.

## 11. Uninstall and clean-up

### 11.1 Who cleans up

The owner asked if a plugin should have an uninstall interface. This specification says no. The host cleans up, from records that it keeps itself.

| | Uninstall code in the plugin | Clean-up by the host |
|---|---|---|
| A broken or blocked plugin | Must run the code the owner wants gone | Works without running the package |
| A plugin that hangs or refuses | The uninstall hangs with it | The host goes on |
| What will be removed | Cannot be shown before | Is counted and shown before |
| Rights | The plugin needs the right to delete | The host deletes only what its records name |

The records:

- **The receipt** in the Manager: every file an install wrote, with its hash, and which parts the installation has.
- **The id** in the emulator, where the id is proof: tables, settings, texts, the data folder.
- **A written record** in the emulator, where a name is no proof: each furniture row, each catalogue entry and each hotel resource is recorded when it is made, with the plugin that made it. The record is written in the same database step as the row.

Only an installation that has a server part on record can delete server data. An uninstall of a package with only a client part never touches the database. Data under the id of an old uploaded plugin, where no record says who made what, is shown in the preview and kept.

### 11.2 The rule of the purge

**The purge removes what belongs to the plugin and nothing else points at. It keeps the rest and says what it kept and why.**

| Where | What | When it is removed |
|---|---|---|
| Emulator folder | `plugins/<id>/`, the copies the emulator made, `plugins/.data/<id>`, the entry in the start list | Always |
| Database | The tables `plg_<id>_*`, found by their exact names | Always |
| Database | Rows of the plugin in `plugin_storage_state` and `plugin_registrations` | Always, and last |
| Database | Rows in `plugin_once_keys`, also the ones kept for ever | Always. The preview says: "Rewards that players already got can be claimed again if you install this plugin again." |
| Database | Settings and texts `plugin.<id>.*` | Always |
| Database | Permission keys `<id>.*` with what ranks and single players were given of them, and their limits per rank | When no catalogue page, navigator category, room model or chat style needs the key. A key that is still needed stays and keeps working after a restart, so nothing that was locked becomes open. A right that a rank has through a wildcard is not touched |
| Database | Furniture rows that the record says the plugin added | When no furni, catalogue offer, gift, marketplace offer, crafting recipe, recycler prize, mystery box prize or music disc points at the row |
| Database | Catalogue entries that the record says the plugin added | Always |
| Client folder | `plugins/<id>/` with all versions, and the id in `plugins.enabled` | Always |
| Camera | The photo module. The camera starts fresh pages | Always |
| Manager | The receipt, the switch "update by itself", kept old versions | Always. The audit log keeps that the package was installed and removed |
| Browser of a player | Saved values of the client part | At the next page load after the purge (section 11.6) |

- **Furni of players stay**, with their furniture rows. The owner sees: "214 furni that players own stay. Their special behaviour stops."
- **Every pointer is checked by the emulator itself**, under a lock, right before the delete. The purge never leans on the database to refuse a delete. Some tables of the hotel delete their own rows when a furniture row goes.
- The emulator forgets what it holds in memory before it reloads: known settings and texts of the plugin, permission keys, furniture definitions, Wired boxes, interactions and balls, also in rooms that are loaded. Without this, a later reload of the settings would write the rows again.
- Backups made before the uninstall still hold the data.

### 11.3 One new emulator command

`plugins purge` on the console and over RCON with a secret. The chat command in the game does not have it.

- `plugins purge <id> estimate` works while the plugin runs. It changes nothing and gives numbers for the dialog.
- `plugins purge <id> plan <install> <removal>` needs a stopped plugin. `<removal>` is the number of the uninstall that asked for it. It changes nothing. It writes down the plan: each table with its rows, the settings, texts, permission keys, kept Wired boxes and interactions, furniture rows, and for everything it would keep: what, how many, and what points at it. It answers with the totals and a code. The details come page by page, because an RCON answer has a size limit.
- `plugins purge <id> run <removal> <code>` starts the plan. The code holds for 5 minutes and fits one plan of one uninstall. It is not written to a log.
- `plugins purge <id> cancel <removal>` ends a plan that has not started. An install again sends it. A plan of an uninstall that was cancelled can never run, also when the plugin has the same installation number again and happens to be off.
- **The plan is kept in the database, with every step that is done.** A table cannot be dropped inside a step that can be taken back, so the purge is a list of steps that can each be run again. A purge that stopped halfway goes on with the same plan. It needs no new plan and no new code.
- Before every step the emulator checks that the plan was not cancelled and that the plugin does not run. Once the first step that cannot be taken back is done, the purge runs to its end. An install again and **Keep its data** wait for that end, and the page says so.
- No id goes into SQL unchecked, and no search by pattern is used. The underscore is a wildcard in SQL patterns.
- The purge is written to the audit log of plugins.

### 11.4 What the owner sees

The dialog **Uninstall Fishing** asks one question. The first choice is chosen at first.

- **Delete what it saved** (chosen at first). "Fishing stops and its files are removed. In 7 days this is deleted for good: the catch of 1,204 players, 3 settings, 2 rank permissions. 214 furni that players own stay. Rewards that players already got can be claimed again if you install Fishing again."
  - Below it: **Delete now, not in 7 days.** It asks for the name of the plugin.
- **Keep what it saved.** "Fishing stops and its files are removed. The catch of 1,204 players and its 3 settings stay. You can install Fishing again later and go on, or delete the data later."

Both ways to delete ask for a fresh check (section 14.4). So an uninstall with the first choice asks for the two-factor code or the password, when the last check is older than 10 minutes.

After the uninstall the page **Installed** shows the plugin under **Removed**:

- "Fishing - removed. Its data is kept." with **Install again** and **Delete its data**.
- "Fishing - removed. Its data is deleted on 14 January." with **Keep its data**, **Install again** and **Delete now**.

**Keep its data** is always there. The owner does not have to install a plugin again to stop a delete. The package could be blocked or gone by then.

**The emulator does not answer.** A theme and a plugin with only a client part can be removed. For a plugin with a server part the dialog says: "Start the emulator first, so the plugin can be stopped in a clean way." The Manager never takes silence as proof that a plugin stopped.

### 11.5 Removed, with data kept

```
Installed -> Removing -> Removed, data kept -> Installed again (the same installation)
                                            -> Purging -> Purged
```

- **The installation number.** Every installation of an id has a number. An install again while the data is kept goes on with the same number and the same data. An install after a purge gets a new number.
- **The steps of an uninstall:** write down what the owner chose and the day of the delete, switch the plugin off in the start list, stop it and wait for the answer, remove the files. The choice is written first. A crash can so never leave data that nobody knows about.
- **The row stays.** The Manager keeps its row of the package while data is kept. The id stays taken: no upload and no other package can use it.
- **Install again cancels the delete first:** in one step of the database of the Manager, and with `purge cancel` in the emulator. Only then are the new files put in place.
- **On the day of the delete** the Manager asks the emulator for a plan with the installation number. The plan may name less than the owner saw. When it names more, the delete waits and the owner is asked again. More is: a table, a furniture row or a key that the owner did not see, or more rows in a table than the owner saw.

Kept data is not asleep. The page says so in plain words. While a plugin is removed and its data is kept:

| What | What goes on |
|---|---|
| Furni of the plugin | Stay and load. Their special behaviour stops. A ball keeps its kept settings |
| Wired boxes of the plugin | A stack with a condition of the plugin does not run |
| Once-only keys with an end date | Are removed when they end, as for every plugin |
| Settings, texts, permission keys | Stay in the database. The keys do not work until the plugin is back |
| The saved event number | Stays, so an install again does not get old events a second time |

### 11.6 Saved values in the browser

A client part saves values in the browser of each player under `volt.plugin.<id>.`. Volt cannot tell from the list of plugins whether a plugin is switched off for an hour or gone for good. So the Manager says it:

- After a purge the Manager adds the id to a list of purged plugins in the client settings, with the installation number that was purged. Volt removes the saved values of that installation and of older ones, and its own records about them. Values of a later installation stay.
- The root manifest of a client part carries the installation number. Volt stores it with the values. A higher number removes the old values before the client part starts.
- A lower number than the browser has seen changes nothing: Volt keeps the values and goes on with the higher number. This happens only after a restore from a backup. A purge of the lower number then leaves the values of that browser. They are settings in the browser of one player and no data of the hotel.
- A page that is still open with an older installation can read its values and cannot change them.
- A plugin that is switched off, or removed with its data kept, keeps its saved values.
- A browser that never comes back keeps its values. The page says "at the next visit", not "now".

## 12. Themes

A theme has two switches in the Manager, in the words of the owner:

- **Players can use it** - the theme is in `theme.choices`.
- **Default look** - the theme is `theme.active`. A new player and a player without a choice get it.

The standard look of Volt is the first card, "Standard". It has the same two switches and no **Uninstall**.

**The rule: one look is always on, and the default look is one of the looks that are on.** The rule is in the first release that has a theme.

How the Manager writes it, always in the same way:

| What the owner set | What is in the client settings |
|---|---|
| Players can use Standard | `theme.standard` is true |
| Standard is the default look | `theme.active` is empty |
| Another theme is the default look | `theme.active` names it, and it is in `theme.choices` |
| Always | `standard` is never an entry of `theme.choices`. Every entry has a folder that is installed |

- An install of a theme changes no switch. The owner switches it on, or clicks **Use this theme**, which also makes it the default.
- The switch of the last look that is on cannot be switched off. It says why: "One look must stay on."
- When the owner switches the default look off, the same dialog asks for the new default and offers "Standard".
- An uninstall takes the theme out of the choices first. When it was the default, the dialog asks for the new default. When it was the only look, the dialog has one button: "Switch Standard on and uninstall".
- When a block takes the default look away, the Manager makes another look that is on the default. When there is none, it switches Standard on. Both happen in the same write.
- The Manager checks the rule on the server when it saves, under the lock of section 9.3. Two admins at the same time cannot break it, and neither can the installer.
- An update never changes the two switches.

**Players on a theme that goes away.** A player keeps the theme until the next page load. Then Volt drops the stored choice and shows the default look. With the bar on, the player is asked to reload. This exists today.

**Three kinds of theme.** The kind is the field `holds` of the signed release.

| | `values` | `css` | `code` |
|---|---|---|---|
| Holds | Named values and pictures of the theme contract | Also CSS files, fonts, SVG | Also a script that replaces parts of the interface |
| Risk | Low, once the values are checked | CSS can hide, cover or copy parts of the interface, and can send data out through addresses. SVG can hold script | The same as a client part: it runs in the page of every player |
| Checks | Volt and the registry check each value against the contract: only names of the contract, and for each name its type and its range. Pictures are PNG, JPEG or WebP and are read as pictures | No address outside the theme folder, no `@import`, no SVG with script. A reviewer looks at every rule | Full code review |
| Who may install | `themes.manage` | `themes.manage` | `themes.manage` and `plugins.install`, as today |
| Opens for third parties | Step 2 | Step 4 | Step 4 |
| Badge | "Colours and pictures" | "Own styles" | "Has code" |

- Official themes can be of every kind from the start.
- A theme that moves to a higher kind in a new version asks the owner again. It never updates by itself to that version.

## 13. Limits for third-party code

These are the guards of steps 3 and 4 in section 5. They are designed now, so the package format does not change later.

**Server parts of third parties:**

- The process has an operating system user of its own. On Linux: its own namespaces for files, processes and network, a read-only view of its package and of the .NET files, a folder of its own for writing, no new rights, a system call filter, and limits for memory, processor and number of processes. On Windows: an AppContainer and a job object that give the same.
- It gets the pipes to the emulator and nothing else. It cannot read the emulator settings, the database login, the RCON secret, the Manager or another plugin.
- It has no network. A package that names hosts in `network` reaches them through a small relay of the emulator. The relay checks the host, follows no redirect to another host, refuses addresses of the server itself and of private networks after the name is looked up, and has limits for size and rate. Until the relay exists, community packages with a `network` entry are not accepted.
- The emulator enforces `uses` where calls come in and where data goes out, not in the SDK that the plugin loads. A plugin that goes around the SDK gains nothing. The emulator refuses each call, hook and event the package did not name. Today the emulator sends the list of online players to every plugin. A plugin without `players.read` does not get it.
- Calls that give or take currency, furni and badges, and calls that kick, mute or ban, have an upper limit per hour that the owner can set. A plugin over the limit is stopped, and the owner is told.
- When a limit cannot be set up on a server, the emulator does not start the package. It never falls back to a process without limits. This holds on each system on its own.

**Client parts, themes with CSS or code, and photo modules of third parties:**

- Volt cannot run them apart from itself. They share the page with the client. They can read what the page can read and act as the player. So review is the main guard here, and that is why this step opens last.
- The installer gives the hotel site a content security policy. It names where scripts, styles, pictures, fonts, frames, forms, workers and connections may come from or go to. The Manager keeps the list in step with the hosts of the hotel settings and the `network` hosts of installed packages. Volt loads one of its own modules from memory in one mode. The policy must allow for that, or Volt changes it.
- What the policy does: it makes the list of places smaller that code in the page can reach. What it does not do: it is one list for the whole page, so a harmful plugin can use a host that another plugin named. And a browser has more ways out than a connection.
- The Manager panel stays on another address than the client, with its own login, its own cookies and its own guard against requests from other sites.
- Photo modules of third parties run only where the browser of the camera runs with its sandbox.

What stays true after all of this: code that passed review and stays inside its limits can still misuse what it was allowed. Section 16 lists this.

## 14. The Manager

### 14.1 Pages

- **Plugins** with the tabs **Installed** and **Browse**.
- **Themes** with the tabs **Installed** and **Browse**.
- **Updates**, under the settings: the choice of section 10.3, the quiet hours, the switch for the bar, the launch address, and what the limit file says.

A plugin is one row, also when it has a server part and a client part. The parts show only in the details. Today the page has two lists, "Server plugins" and "Client plugins". They become one. Uploaded packages keep their two lists under **Uploaded**, at the bottom. Removed plugins with kept data are under **Removed**.

**Installed.** A row has the icon, the name, the author, the version, the badge of its level, one switch (on or off), and **Update** when there is one. The details open at the side: what it does, what it can do, the changes of each version, the switch "Update by itself", **Go back to the last version**, and **Uninstall**.

**Browse.** Cards with a picture, the name, one line, the author and the badge. A search field and the filters "Official" and "Reviewed". The button on a card is **Install**, **Installed**, or grey with what is missing: "Update the hotel first".

**What it can do.** The `uses` and `network` lists show as plain lines:

- "Gives credits and other currencies to players"
- "Takes credits and other currencies from players"
- "Mutes, kicks or bans players"
- "Saves its own data"
- "Talks to habboretros.com"

A community package shows these lines in the install dialog, and the owner confirms them. An official package installs with one click and shows them in the details.

**States in plain words.**

| What happened | The owner sees |
|---|---|
| Runs and passed its check | On |
| Switched off by the owner | Off |
| Starts | Starting. After 60 seconds without a result this becomes the next row or the last row |
| Installed, and the first start failed | Did not start. With the reason. It is off |
| The hotel software does not fit | Update the hotel first |
| The update failed and the old version is confirmed to run | The update failed. Fishing 1.1.0 is running again. With the reason |
| The update has new powers, new authors or a new main version | This update needs your OK. **Look at it** |
| The version is held or withdrawn | Runs, with the note of the project |
| The version is blocked | Switched off for your safety. With the reason |
| Blocked, and the emulator does not answer | Blocked. Waiting to stop Fishing |
| Files were changed by hand | Changed on the server. It no longer updates by itself. **Put the original back** |
| Removed, data kept | Removed. Its data is kept. **Install again** |
| Removed, delete planned | Removed. Its data is deleted on 14 January. **Keep its data** |
| The Manager cannot tell what runs | Plus Manager cannot tell which Fishing is running. With what to do, and **Check again** |

- A failed update shows the reason first. It does not offer "try again" as the main button. The same version fails the same way.
- The technical text is behind **Details**. The owner never picks a DLL, uploads two files, compares versions or reads an RCON answer.

### 14.2 Speed

- The Browse tab draws from the stored catalog. It never waits for the network. A check in the background refreshes it.
- Search and filters run in the browser. The catalog is small.
- A click on **Install**, **Update** or a switch answers at once with a progress line. The job runs in the background. The page asks for the state of running jobs every second while it is visible and stops when none runs.
- The progress line uses the words of the owner: "Checking the package", "Downloading", "Saving Fishing", "Starting Fishing", "Checking that Fishing works", "Done". Once the plugin runs and answered its check marks, the line says "Fishing is on. Plus Manager watches it for 2 minutes." The owner does not have to wait for that.
- The owner can leave the page. The job goes on.
- When a job fails, the row shows its true state and the reason.

### 14.3 What the Manager keeps

| Record | Holds |
|---|---|
| `packages` | One row per package that is installed or has kept data: kind, id, installation number, version, level, the owner generation that was accepted, the hash of the package, the switch "update by itself" and who set it, the receipt, the version before, a version that failed, what was chosen at an uninstall and the day of a planned delete |
| `package_jobs` | One row per job: what, which package, from and to which version, the operation number, each state with its time, the result, who started it |
| Trust state | Section 8.3. A folder outside the database, the program folder and every folder the web server shows |

- The Manager runs as one process. Jobs and the check every 6 hours run inside it. No second service is installed.
- Packages that are on the hotel already, from uploads, show under **Uploaded**.

### 14.4 Rights and the audit log

- `plugins.view` and `themes.view` open the pages. `plugins.toggle` switches on and off. `plugins.install` installs, updates and uninstalls everything with code. `themes.manage` does the same for themes without code. A theme with code needs both rights (section 12). `updates.manage` changes the page **Updates**. Switching "Update by itself" on needs `plugins.install` and `updates.manage`.
- **Official packages stay one click.** Install, update and the switch of an official package need the right and nothing more. The code is reviewed and signed. The two rules below come first: an official update that needs an OK also needs the fresh check.
- **A fresh check** is asked before the actions below, when the last one is older than 10 minutes. It is the two-factor code. An admin without two-factor login types the password again.
  - an OK for new powers or new authors, for every level,
  - a new admin, and a change of the password, the two-factor login, the role or the rights of another admin or of a role,
  - **Go back to the last version**,
  - switching "Update by itself" on,
  - every way to delete saved data, also the delete in 7 days,
  - a change on the page **Updates**,
  - a restore of a backup, the delete of a backup, and the delete of files on the page **Assets**,
  - a new or removed site of the web server.
- **Code that nobody at the project wrote needs two-factor login.** An upload with code, and an install or an update by hand of a community package with code, need an admin who has two-factor login, and a code from the last 10 minutes. The password alone is not enough. This also holds for the upload pages that exist today. A change of the web server configuration and a restore of an older one count the same: they can send any file to the players.
- **Setting up two-factor login** asks for the password first. Only then the Manager makes a new secret and shows it. A secret that was shown before is never used. After the set-up every other login of that admin ends, also a remembered one.
- **Every place that checks the password** counts wrong tries for the account together: 5 in a minute and 20 in a day. Wrong tries are in the audit log. A try from a session that is already logged in never uses up the tries of the login page.
- The sessions of the Manager are kept on the server. A check ends with the logout.
- An admin who lost the authenticator and the recovery codes is helped on the server: `plus-manager two-factor reset <name>` switches two-factor login off for that admin. Nobody can do this in the panel.
- A stolen session alone can so install official packages and switch packages. It cannot bring other code to the hotel, cannot delete data and cannot make itself a second login.
- Every job writes the audit log: who, what, which package, from and to which version and hash, the level, the result, and a step back when there was one.

## 15. Changes in each repository

**Marketplace repository (new):** the layout of section 7.1, the checks, the build recipe and its virtual machine, the report, the signing tool of section 7.3, the two timestamp jobs, the watch job.

**Plus Manager:**

- The registry client on the TUF library, and the trust state. The command `marketplace reconcile`.
- The package kind "plugin" that joins a server part and a client part. The existing three kinds and the unpack stay underneath.
- The receipt, the two tables, the journal of section 9.3 with its recovery, the lock file, the check every 6 hours.
- The start list and the markers, and the check of both at its start. Operation numbers, and the answers of section 9.2. The client part in `plugins.enabled` as a step of each job.
- The limit file, the page **Updates**, the pages of section 14, the fresh check, also for logins and rights, the two-factor rule for the upload pages.
- The revision in the client settings and in the revision file.
- The theme rule of section 12 in one place on the server.
- The list of purged plugins. Later: the content security policy list for the web server.

**PlusEMU:**

- The start list and its rules on every way a plugin can start. No second folder and no loose DLL for the id of a marketplace plugin. Marketplace plugins in a process of their own.
- `plugins stop`, `start`, `cancel` and `status` with operation numbers and a fixed format, with the SDK version of the emulator. Refused without an RCON secret.
- The pause that can be undone, and the confirmed save in one step of the database, with the rows that were refused before. The one hand-over of kept events. The end of a stop after 5 minutes, with `before` and `afterRun`.
- The hash of the copy that runs, checked before the start and named in the status.
- The check mark through the event queue.
- The "ready" rule for messages of client parts.
- A record of each furniture row and catalogue entry a plugin adds, written with the row.
- `plugins purge` with `estimate`, `plan`, `run` and `cancel`, the kept plan, and the forgetting of section 11.2.
- Permission keys that an uninstall keeps go on working after a restart.
- More reserved ids: the first words of the permission keys of the hotel. Also for uploaded plugins.
- Later: the limits and the relay of section 13, `uses` enforced at the border, the upper limits per hour.

**Volt:**

- The field `base` in `plugin.json` and `theme.json`, with its strict form. Also in the loader of photo modules.
- The revision check and the bar, with **Reload** through the launch address. The first revision comes from the settings Volt started with.
- The line for players when a part does not fit. An offer to reload when a file of an old version is gone.
- The removal of saved values by the purged list and the installation number.
- The check of theme values against the contract.
- The file `volt-versions.json` at the root of the build: `{ "pluginApi": "1.10", "themeContract": "1.3" }`. The build writes it from the same values the code checks with.

**Official plugins:** the template layout, lock files, a repeatable build that writes every generated field of the manifests. Each plugin gets its entry in the registry.

**Installers:**

- `plus-verify` on every hotel, and the check of the host software before it runs. The maintenance helper comes from a signed release.
- The limit file with its rights. A strong RCON secret. The folder of the start list, which only the Manager can write.
- The lock file for updates, backups and restores.
- Folders that belong to the Manager are left alone.
- A restore of a backup keeps the trust state that is on the server. It never brings back an older one. It ends with `plus-manager marketplace reconcile`, before the emulator starts and before the web server gives out the restored files (section 10.4).
- Later: the content security policy of the hotel site.

## 16. Limits of this design

| Limit | Why | What reduces it |
|---|---|---|
| Review can miss something | A reviewer is a person, and a dependency can turn bad | The second build, the wait, the rollout share, hold and block, and the limits of section 13 |
| The signing computer of the project owner is the centre of trust | Somebody must approve | A hardware key with a touch, a computer for signing only, the wait that counts from the first time a hotel saw a version, the watch job |
| The project owner is one person | The project is small | A second reviewer and a second key holder can be added in the root file, without a change in the Manager |
| The first install of a hotel trusts the place the installer came from | There is nothing on the server yet to check with | The hash on the install page. Every later update is checked |
| A step back does not undo what a version did while it ran | Effects are in the database and outside the hotel. The health check watches a live plugin | `automatic: false` for versions with a start that cannot be taken back. `backTo`. A backup before a version with no way back |
| After a step back, an event can be handled a second time | A version that fails without a confirmed save leaves events that the next version gets again | Rewards use "once only" keys. The plugin specification says how writes should be applied once |
| A client part runs in the page of every player | Volt cannot put it in a separate process | Review, the content security policy, the last place in the order of section 5. A separate frame with a small API is possible later |
| A change of a client part reaches a player at the next page load. A blocked client part goes on in pages that are open | The files come from a web server | The bar. Ending all sessions in a serious case |
| Who can write the web server settings or the client folders of a hotel can change what players load | These are rights of the hotel server, not of the marketplace | The Manager can write only the plugin, theme and settings folders of the client. Admins with more rights are trusted like the administrator of the server |
| Furniture rows that players use stay after an uninstall | Deleting them would delete property of players | The preview names them |
| A hotel with `network = "off"` gets no blocks | It contacts nothing | The page says so. The public notice says how to check by hand |
| Every marketplace plugin has a process of its own | One plugin must be stopped, started and blocked alone | It costs memory per plugin. Phase M1 measures it |
| Without data from hotels the project owner does not know how an update went | Hotels send nothing | Some hotels that agree to test first, and a simple way to report |

## 17. Phases

Each phase can merge on its own and is safe on its own.

| Phase | Content | Proof |
|---|---|---|
| M0. Trust | The registry, the build, the keys, the signing tool with its own difference view, the two timestamp jobs, the watch job. The host repository with signed releases of the host software and its helpers, and `plus-verify` before an installer runs. The trust state on the disk. How each key is replaced, tried once for real | A catalog that is changed by one byte, is older, has ended, names a wrong hash, changes a fixed field or gives a known version other bytes is refused. The release key of the marketplace cannot sign host software. One timestamp key alone signs nothing that a hotel takes. Hotels get free of timestamp keys that signed a very high number. A build on the build server and a build on the signing computer are equal. A changed installer is refused before it runs. A hotel that was off for a year catches up. The tests run against the pinned library |
| M1. Install | The start list. Status and operations with numbers. RCON with a secret. The field `base`. The registry client, the joined plugin row, **Browse**, install and switch, the receipt, the limit file, the lock file, the folder rule for the installers, the theme rule. First packages: one theme and the command list plugin | An owner installs both with two clicks on a fresh Linux and a fresh Windows hotel. Each row of section 8.4 is played, and the attacker gains what the row says and no more. Files that differ from the start list do not start, also after a start of the emulator, without the list and without a marker. A plugin cannot change the list. With `network = "off"` the Manager sends no request. An update of the hotel leaves a marketplace theme alone |
| M2. Updates | The confirmed save, the hand-over, the journal with recovery, the health check, both kinds of step back, held, withdrawn and blocked, the bar. Then "Update by itself" with its rules | A save with a refused row stops the update, the same process goes on with its timers and its rows, and a second try fails the same way. A version that fails at its start is stepped back and no event is lost. A Manager that is stopped right after it replaced the files leaves the old version running after 5 minutes. A new version that changed data at its start and then failed does not bring back an old version that cannot read the data. The Manager is stopped at every state of a job, and the emulator is stopped at every state, and both times the job ends in a state the page can name. A late RCON answer is never read as success. A block ends a running job and holds after a start of the emulator and after a restore of a backup. A false date in the catalog does not shorten the wait. The emulator keeps running in each case |
| M3. Clean uninstall | Installation numbers, removed with data kept, the records of furniture rows and catalogue entries, `plugins purge` with its kept plan, the dialog, the saved values in the browser | After "delete now" a search for the id finds only what the plan said would stay. Furni of players are still there. An install again on day 6 keeps the data, and nothing is deleted on day 7, also when the plugin is off that day. A purge that is stopped halfway ends with the same plan. A plugin that is switched off keeps its values in the browser |
| M4. All official plugins | Typed hotel resources, the fixed return page, the photo module with `base`, a photo number that the server and the module must share, fresh camera pages after a change, the remaining official plugins as packages | Fishing installs with its rod with one click and leaves no line in `EffectMap.json` after an uninstall. A blocked photo module is gone from the camera |
| M5. Community themes | Requests from third parties, ids and owner generations, the checked values. Themes of the kind `values` only | A theme of an outside author goes from pull request to a hotel. A value outside the contract is refused by the registry and by Volt. A hotel that skipped three versions is still asked about new authors |
| M6. Community server parts | The limits of section 13 on Linux and Windows, `uses` enforced at the border, the relay, the powers in the install dialog | A test plugin that reads the emulator settings, opens a socket, reads another plugin, calls what it did not name or asks the relay for a private address is stopped. A server that cannot set a limit does not start the package |
| M7. Community client parts | The content security policy of the hotel site, kept in step by the Manager. Client parts, themes with CSS or code and photo modules of third parties. The checks of section 7.4 for client code | A community plugin with a server part and a client part goes from pull request to a hotel. A test client part that sends data to a host it did not name is stopped by the browser. The page of the hotel still works in every mode Volt has |

Third parties are not limited in what they can build. A community plugin can have a server part, a client part, a theme with code and a photo module, like an official one. The phases only set the order in which the marketplace takes them. Until its phase, such a plugin can be given to hotels as a file for upload, as today.

The smallest release that is already safe is M0 to M2 with official packages, and an uninstall that keeps the data. Deleting data comes with M3. "Update by itself" is switched on in M2 only after the failure tests of M2 pass.

## 18. Decisions

All decisions are made. This list holds them, with the reason.

- Third-party code opens in the order of section 5. Third parties are not limited in what they can build. Client parts come last, behind review and a content security policy. The project accepts that such code runs in the page of players and can act as the player.
- "Update by itself" is off at first, for every package.
- A plugin has no uninstall code. The host cleans up.
- An uninstall deletes what the plugin saved, 7 days later. That is the first choice in the dialog. The owner can choose to keep it, and can stop the delete in those 7 days. Furni that players own are never deleted.
- The bar is driven by a small file that Volt asks for, not by a command through the emulator.
- Every marketplace server part runs in a process of its own, also the official ones. It makes stop, start, health check and block simple. It costs memory.
- Official packages install with one click. Code that nobody at the project wrote needs an admin with two-factor login, also on the upload pages that exist today. Hotels that upload plugins today without two-factor login must switch it on. A new admin and a change of rights also ask for a fresh check.
- An uploaded package is not turned into a marketplace package. The owner installs the reviewed one over it.
- When an update fails, the version that ran before runs again, also when it is held or withdrawn. Only a blocked version stays down.
- The host software has a signing repository of its own, with the same three root key holders.
- The timestamp has two online keys on two separate services, and both must sign. One stolen key gains nothing. The price is two small jobs to run, and no installs while one of them is down.
- Automatic updates wait 3 days for official and 7 days for community packages. Every version is open to all hotels after its wait. The project owner can open a single version to a part of the hotels first, when a version is risky.
- One person reviews and signs: the project owner. A second person can be added later in the root file, without a change in the Manager.
- One limit file covers the marketplace, uploads and updates of the hotel software.

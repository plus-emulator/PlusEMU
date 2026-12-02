# Volt plugins and themes - plan (draft 5)

Status: plan. Nothing is built. This plan belongs to the [server plugin specification](plugin-system-spec.md).

## 1. Summary

A hotel owner puts a folder in the `plugins` folder or the `themes` folder of Volt and names it in the Volt config. Volt loads it. Nobody changes or rebuilds Volt.

- **A client plugin** is code that runs in Volt. It can add windows, toolbar buttons, menu entries, chat commands, settings pages and more.
- **A plugin can have a server part too.** The server part is a DLL in the `plugins` folder of the emulator. The two parts talk with named messages. The emulator never stores or serves client files.
- **A theme** changes how the hotel looks. The hotel names the themes it offers. Each player picks one in the settings of the client. Without a choice the player gets the standard look of Volt, or the theme that the hotel made its default.
- **A theme can go as far as the author wants:** from a few colours to a complete interface of its own, built on the Renderer in the same way as the interface of Volt.
- **A whole battle pass** is one client folder and one DLL. Section 14 shows it.

| Topic | Decision |
|---|---|
| Where files go | `plugins/<name>/` and `themes/<name>/` in the Volt folder. The server part of a plugin goes in the emulator folder |
| How Volt finds them | Two settings in `ui-config.json`: the list of plugins and the name of the theme |
| When they load | When Volt starts, without a rebuild. Volt is given to hotels as a finished build, so this is the only way |
| Plugin code | One JavaScript module that the author builds. It uses the React copy of Volt, not its own |
| Two kinds of access | A stable plugin API that survives Volt updates. And open access to the Renderer and to the code of Volt, as Volt itself uses them, without a promise between versions |
| Messages | Named messages in JSON. One packet pair carries all of them. Plugins need no packet ids |
| Trust | A client plugin is trusted code, as on the server. Volt protects against plugin bugs, not against a plugin that is written to do harm |
| Failures | A plugin that fails is switched off alone. A theme that fails gives way to the interface of Volt. Volt keeps running |
| Themes | Four levels: values, images, free CSS, and code that replaces parts of the interface or all of it |
| Old plugin API | `window.VoltPlugins`, the `external.plugins` setting and the sample script are removed. Nobody uses them |
| Tests | Volt and the Renderer get no new test files. Each phase is proven by a build and a real run. The emulator parts get normal tests |

What the design protects against:

| Problem | What happens |
|---|---|
| A plugin part throws an error while it draws | Only that part is removed. The player sees a short notice. Volt keeps running |
| A part of a theme throws an error while it draws | Volt shows its own part in that place |
| A plugin part waits for data | Only that part shows a small loading sign. The rest of Volt stays |
| A plugin throws an error when it starts | The plugin is switched off. Everything it added is removed |
| A plugin or theme freezes the page when it starts | On the next load Volt finds it and starts without it |
| A plugin or a theme makes the client unusable | The player starts Volt without plugins and themes, with a button on the error screen or with `?safe=1` |
| A plugin leaves things behind when it stops | Volt removes everything the plugin added through the API |
| A plugin file is missing or broken | The plugin is skipped. Staff see it in the plugin status window |
| The two parts of a plugin do not fit together | The client part does not start. Staff see a notice |
| A Volt update | A plugin on the stable API 1.x keeps working on every Volt with API 1.x. A plugin or theme with open access is checked by its author after each Volt update |

## 2. Goals

1. **Drop-in.** A folder in the right place and its name in the config are enough. No rebuild, no edit of Volt source.
2. **Extensible without a limit.** A plugin can build a full feature. A theme can replace any part of the interface, or all of it. A battle pass, a level system and a hotel with its own complete look must be possible without a change in Volt.
3. **Stable.** A plugin bug cannot take Volt down. A Volt update does not break plugins and themes that use the stable API and the contract.
4. **Fast.** Plugins do not slow down the start of Volt on a weak computer or phone.
5. **Clear split.** Volt handles client plugins and themes. The emulator handles server plugins and the messages.

Not a goal: protection against a plugin that is written to do harm. The owner chooses which plugins to trust.

## 3. Facts about Volt today

These facts shape the plan.

| Fact | Effect on the plan |
|---|---|
| Hotels get Volt as a finished build | Plugins and themes must load at run time |
| A web server cannot tell Volt which folders exist | The config names the plugins and the theme |
| On an update the installers keep every file in the Volt folder that the new release does not have. The backup holds only `configuration` | The two folders survive an update already. They are added to the backup. A release never ships files in these two folders |
| Volt reads `ui-config.json` late in its start, and in another way in each build mode | The start fetches the config early. The two settings are read from the config in each mode |
| The Renderer is compiled into Volt. Volt code imports it as `@volt/renderer`. There is no package that a plugin can import | Volt hands the Renderer to plugins and themes at run time, through one shared object |
| React is inside the build, in a file with a changing name. One build mode has no separate React file at all | A plugin cannot import the React file of Volt. Volt hands React over through the same shared object |
| The interface is one hand-written list of 46 parts. The list also does jobs of its own, such as the release of the login packets. Some parts do jobs that other parts need. The toolbar holds the places for the chat field and the friend bar | A fixed shell keeps the shared jobs. The parts get names. Jobs that other parts need move out of the parts (section 12.4) |
| Toolbar buttons, menus and settings are fixed lists | They become lists that plugins can add to |
| Volt does not restore a lost connection. The player logs in again | Plugins need nothing special for a lost connection |
| The packet table is fixed. An unknown packet is dropped | One new packet pair carries all plugin messages |
| A text field in a packet holds less than 32 KB | The message body is sent as a block of bytes with its own length |
| A small plugin API exists (`window.VoltPlugins`). It can add one button and draw a plain box with fixed colours | It is replaced |
| Volt has no theme loader. `custom-themes/README.md` describes one that is no longer in the code | The loader is built again, with a contract |
| About 120 colour, size and image values are CSS variables. Many of them are set on the part itself, so a value for the whole page does not win. Many more colours are fixed in the CSS | The standard values move to one place. A theme value covers the named values only |
| Very many Volt CSS rules are marked `!important`. Some CSS files load later, together with the window that needs them | Load order cannot decide which rule wins. CSS layers decide (section 12.5) |
| One error in a window without its own guard replaces the whole client with an error screen. A part that waits for data replaces it with the loading screen | Each part gets its own guard for both |
| Volt has an optional protected build mode. It changes how code and data are loaded | All addresses are made absolute. Phase V0 proves loading in each build mode |

## 4. Overview

```
 Volt folder (web server)                 browser                          emulator
 +---------------------------+     +---------------------------+     +----------------------+
 | configuration/            |     | Volt                      |     | plugins/             |
 |   ui-config.json          | --> |  1. reads the config      |     |   battlepass.dll     |
 | plugins/                  |     |  2. loads the theme       |     |                      |
 |   battlepass/             | --> |  3. loads the plugins     |     | plugin process       |
 |     plugin.json, index.js |     |  4. starts them           | <-> |  battlepass.dll      |
 | themes/                   |     |                           | game|                      |
 |   neon/                   | --> |  plugin <-> server part:  |socket                     |
 |     theme.json            |     |  named messages           |     |                      |
 +---------------------------+     +---------------------------+     +----------------------+
```

## 5. Files on disk

**In the Volt folder:**

```
configuration/
  ui-config.json
plugins/
  battlepass/
    plugin.json
    index-3f9a1c.js     built by the author
    style.css
    texts/en.json
    img/icon.png
themes/
  neon/
    theme.json
    cards.css
    img/frame.png
    index.js            only for a theme with code
```

**In the emulator folder,** only when the plugin has a server part: `plugins/battlepass.dll`.

**The two settings** in `ui-config.json`:

```json
{
  "plugins.enabled": ["battlepass", "clock"],
  "theme.active": "",
  "theme.choices": ["liquid-glass"]
}
```

- `theme.active` is the theme of a player who did not choose. Empty means the standard look of Volt.
- `theme.choices` lists the themes that a player can pick in the settings. An empty list means no choice: every player gets `theme.active`.

A web server cannot tell Volt which folders exist, so the config names them. To switch a plugin off, the owner removes its name. Without the two settings Volt starts with no plugins and the standard look.

**The manifest of a client plugin,** `plugin.json`:

```json
{
  "id": "battlepass",
  "name": "Battle Pass",
  "version": "1.0.0",
  "authors": ["Example Author"],
  "api": "1.1",
  "entry": "index-3f9a1c.js",
  "styles": ["style.css"],
  "texts": { "en": "texts/en.json", "de": "texts/de.json" },
  "messages": 1
}
```

Rules:

- The folder name is the plugin id. It follows the rule of the server: lower-case letters and digits, 3 to 24 characters, the first one a letter. The names `core` and `volt` are reserved. The id is the prefix of everything the plugin adds: windows, buttons, commands, texts, messages and saved values.
- `entry` is the file that Volt runs. The project template gives it a name with a hash, and writes that name into `plugin.json`. So a new build has a new address, and a browser never runs an old copy.
- `api` is the version of the stable plugin API that the plugin was built for. Volt refuses a plugin that needs a newer version and reports it.
- `messages` is a whole number. A client part that states it needs its server part, which has the same id and states the same number. A client part without `messages` has no server part and starts on its own. The author raises the number when the messages change in a way that the other part cannot read. Volt starts the client part only when both numbers are equal. So an old client part never talks to a new server part.
- A client part with `messages` needs plugin API 1.1 and a `version` of 1 to 32 characters.
- A plugin that uses open access (section 8) also states the Volt version it was built for.
- The `theme.json` file is described in section 12.

## 6. How Volt loads plugins and themes

**Start order in Volt:**

1. The page starts and shows the loading screen of Volt, as today. Volt applies the theme values that it saved in the browser on the last visit. On a first visit the standard look shows for a moment.
2. The start fetches `ui-config.json` early, next to the download of the game code. As soon as Volt knows the two settings, it fetches `theme.json` of the active theme and `plugin.json` of each plugin in the list. The start does not wait for the plugins.
3. Volt applies the theme: values, images and CSS.
4. For a theme with code, Volt waits for the code before it draws the interface. The wait runs next to the start of the game and ends after 10 seconds at most. The loading screen stays visible during the wait. Theme code that comes later is not used in that session: Volt draws its own interface and tells staff. A theme that fails or is late is undone as a whole: its values, its CSS files and the parts it replaced are taken back, so no half theme stays. Plugins start only after the start of the theme code is done.
5. Volt downloads the plugin files next to the rest of the start.
6. When the game is ready, Volt runs each plugin and calls `activate`. The order is the plugin id. Volt does not wait for a slow plugin. A plugin that is ready later adds its parts then, and they appear in the running client.
7. After login the emulator sends the list of its active plugins (section 10). A client plugin that states `messages` starts only when its server part is in that list with the same `messages` number. Volt checks this each time the list arrives and each time a `plugin.json` is loaded, in any order.
8. When `activate` of a plugin is done, Volt tells the emulator that this client part is ready (section 10).

**Addresses.** All addresses of plugin and theme files start at the address where the Volt files are, also when Volt runs under a path such as `/client/`. Nothing is taken from the page address.

**Fresh files after an update.** Three rules work together, so a player never gets an old file:

- The entry file and every extra file that the build makes have a hash in their name.
- Volt asks the web server on each load whether a manifest has changed.
- The installer sets the web server to check every file in the two folders on each load. An unchanged file costs one short question and no download. For a web server without this rule, Volt adds the version from the manifest to the address of each CSS, text and image file that the manifest names.

**The installers:**

- add `plugins` and `themes` of Volt to the backup. On an update they keep both folders already;
- add the cache rule for both folders to the site, also on a hotel that is already installed;
- never get files in these two folders from a Volt release.

**Changes while players are online.**

- A new or changed client plugin, a changed list and a changed theme take effect when the player loads the page again.
- When a server part stops or starts, the emulator sends its list again. Volt stops or starts the client part that needs it. So `plugins disable <id>` on the server also stops the client part for all online players at once.
- When a server part comes back with another `messages` number, the client part stays off. The player sees a short notice that the feature is back after a page reload.

**Loading on demand.** A plugin entry file should be small. A large window can be a separate file that the plugin loads when the window opens for the first time. This works with a normal `import()` in the plugin.

**Build modes of Volt.** Volt has a protected build mode and a mode that loads its config in a protected way. Plugins and themes work in each mode. The two settings come from the config in the way that mode reads it. The plugin and theme files themselves are always plain files in the Volt folder.

## 7. A client plugin

A client plugin is one JavaScript module. Its default export has `activate` and, if needed, `deactivate`.

```tsx
import { definePlugin, Window, Text, ProgressBar, Button } from 'volt-plugin-sdk';

interface PassState { level: number; xp: number; xpForNext: number; unclaimed: number[]; }

export default definePlugin({
    activate(volt) {
        const pass = volt.store<PassState | null>(null);

        const button = volt.toolbar.add({
            id: 'battlepass.button',
            icon: volt.asset('img/icon.png'),
            label: 'battlepass.title',
            onClick: () => volt.windows.toggle('battlepass.main')
        });

        volt.messages.on<PassState>('battlepass.state', state => {
            pass.set(state);
            button.setBadge(state.unclaimed.length);
        });

        volt.windows.register('battlepass.main', () => {
            const state = pass.use();
            if (!state) return null;

            return (
                <Window title={volt.text('battlepass.title')} width={420}>
                    <Text>{volt.text('battlepass.level', { level: state.level })}</Text>
                    <ProgressBar value={state.xp} max={state.xpForNext} />
                    {state.unclaimed.map(tier => (
                        <Button key={tier} onClick={() => volt.messages.send('battlepass.claim', { tier })}>
                            {volt.text('battlepass.claim', { tier })}
                        </Button>
                    ))}
                </Window>
            );
        });
    }
});
```

How it works:

- **One React.** The plugin does not bring its own React. Two React copies in one page do not work together, so this rule is fixed.
  - The SDK package has small stand-in files for `react`, its JSX parts, its compiler part and `react-dom`. They pass on the copies of Volt. A tool makes them from the React package that Volt uses, so no export is missing.
  - Volt puts its copies into one shared object before it runs any plugin file.
  - The project template tells the build tool to use the stand-in files everywhere, also inside libraries that the plugin brings.
  - The template builds for production. A plugin built for development does not fit the React of Volt.
  - The main React version is part of the main API version. When Volt moves to a new main React version, the plugin API gets a new main version.
- **The `volt` object** is the stable API.
- **Interface parts.** `Window`, `Button`, `Text`, `ProgressBar` and the others are a small public set (section 9). They are thin covers over the parts Volt uses itself. A plugin window therefore looks like a Volt window and follows the theme.

## 8. Two kinds of access

A plugin or a theme with code can use two things. The author chooses.

| | Stable API | Open access |
|---|---|---|
| What it is | The `volt` object and the public interface parts | The Renderer, and the shared code of Volt: its hooks, helpers, stores and components. The same things the interface of Volt is built from |
| How code gets it | `import ... from 'volt-plugin-sdk'` | `import ... from 'volt-plugin-sdk/renderer'` and `'volt-plugin-sdk/volt'` |
| What it gives | Plain data and clear functions. No Renderer objects | Everything. The room engine, the connection, sessions, avatars, every hook of Volt |
| Promise between versions | Yes. Version with two numbers. A new function raises the second number, a breaking change raises the first. A plugin for 1.2 runs on 1.2 and 1.5, not on 1.1 or 2.0 | No. It changes when Volt and the Renderer change. The plugin states the Volt version it was built for. On another version Volt still runs it and tells staff |
| Good for | Features: battle pass, levels, tools, shops | A theme that replaces parts of the interface. A plugin that needs something the stable API does not have |

How open access works:

- **One shared object.** One module of Volt takes the Renderer and the shared code of Volt (`api`, `hooks`, `common`, `state`) and puts them into the shared object, next to React. The SDK package has stand-in files for them.
- **Shared libraries.** Volt also hands over the libraries that keep state: the query library, the store library, the animation library and the drawing library of the Renderer. A second copy of one of them in a theme would have its own state and would not work with Volt.
- **No second copy of Volt code.** A theme must not bring its own copy of a store or a shared hook of Volt. The template makes the build fail when it would.
- **Nothing loads early.** Some hooks belong to windows that load later, such as the camera. Volt hands them over in a way that does not load them at the start.
- **Types.** The SDK package holds the types of the Renderer and of the shared code of Volt. A build step makes them from the two repositories. Phase V0 proves this step.
- **Writing a component.** An author writes a component in the same way as the components of Volt are written. A component copied from the Volt source needs its imports pointed at the SDK and its images copied into the theme.
- **Tailwind.** Volt CSS holds only the Tailwind classes that Volt uses. The templates build the Tailwind classes that a theme or plugin uses into its own CSS file, at the right place in the layer order (section 12.5).
- **Cost.** Volt must keep every export of the Renderer and of its shared code in the build, also those it does not use itself. The estimate is 5 to 10 percent more for the Renderer file. It is not measured. Phase V0 measures it.
- A missing function in the stable API is a reason to add it there. Open access is the way to go on without waiting.

## 9. What a client plugin can do

| Area | Shape |
|---|---|
| Lifecycle | `activate(volt)` and `deactivate()` |
| Windows | `windows.register`, `open`, `close`, `toggle`. The window uses the normal Volt frame, can be dragged, and remembers its position |
| Dialogs | A question with confirm and cancel, and a notice with one button, in the look of Volt |
| Toolbar | `toolbar.add` with icon, label, order and a number badge |
| Room tools | An entry in the room tools panel |
| Menus | Entries in the menu of another player, the own avatar, a pet and a bot, and in the "me" menu. A furni has no pop-up menu: its entries are buttons in the furni panel |
| Chat commands | `chat.registerCommand(':battlepass-open', ...)` for commands that only need the client. A command is `:<id>-<word>`. Commands of Volt and of the emulator have no hyphen, so a plugin cannot take one over |
| Settings | An entry in the settings menu under the purse, which opens a window of the plugin, and saved values per plugin. The values share the storage limit of the plugin |
| Screen parts | Fixed places for small parts: next to the purse, in the room view, on the hotel view |
| Notifications | Bubbles and alerts in the look of Volt |
| Wired | An editor for a plugin box (section 13) |
| Links | A handler for links such as `battlepass/open`, so texts, buttons and other plugins can open a window |
| Events | After something happened: room entered and left, avatar clicked, furni clicked, chat received, purse changed |
| Hooks | Before something happens, with cancel or change: chat is sent, a link opens, a menu opens, a notification shows. A plugin can take over a window of Volt this way: it cancels the link and opens its own window. A hook that answers with a promise has 500 ms; after that the action goes on and the hook counts as an error. Links that start with `volt/` and the staff notices of the plugin system skip hooks. Achievement bubbles, the message of the day and web addresses that open in a new tab skip them too |
| State | Read only: the player, permissions, the room, currencies, inventory, config values. As React hooks and as plain reads. Config values never change while the page runs, so they have a plain read only |
| Game data | The name and the picture of a furni, a badge or a currency, by its id |
| Messages | `messages.on`, `messages.send` and `messages.request` to the server part (section 10) |
| Texts | `text(key, values)`. The plugin brings its texts per language. The hotel can replace any of them in its own text file |
| Files | `asset(path)` gives the address of a file in the plugin folder |
| Storage | Saved values in the browser, separate per plugin |
| Timers | `timers.every` and `timers.after`. Volt stops them when the plugin stops |
| Sounds | Play a sound of the hotel or of the plugin |
| Interface parts | `Window`, `Tabs`, `Button`, `Text`, `Input`, `Checkbox`, `Dropdown`, `Flex`, `Column`, `Grid`, `FormGroup`, `Slider`, `ScrollArea`, `ProgressBar`, `AvatarImage`, `FurniImage`, `BadgeImage`, `PetImage`, `CurrencyIcon`, `LoadingSpinner` and the Wired form parts |

Rules:

- **Names.** Every id starts with the plugin id and a dot. Two plugins cannot use the same id. Volt reports a clash and keeps the first one.
- **Order.** Where order matters, it is a declared number first, then the plugin id. The result is the same on every load.
- **The server decides.** A client plugin only shows things. Each action that gives or changes something goes to the server part as a message, and the server part checks it. A player can change client code in the browser, so the client is never the place for a check.
- **Plain text.** A text that a plugin gives to a public interface part is shown as plain text, never as HTML. So a player name or a motto in a plugin window cannot carry code.
- **Language.** The config key `base.locale` names the language of the hotel. Volt loads the plugin texts for it, then for its base language (`de` for `de-AT`), and the English texts when the plugin has neither.
- **Not in the stable API in this release:** catalog page layouts, parts that follow an avatar or a furni in the room, new furniture graphics and new avatar effects. Open access can reach them.

## 10. Messages between the two parts

- **Names.** A message has a name, such as `battlepass.state`, and a JSON body. The name starts with the plugin id.
- **One packet pair.** One packet from the server to the client and one from the client to the server carry all plugin messages: the name, a request number, then the body as a block of bytes with its own length. They get two free ids in the custom range `client_extensions`, in the emulator, in the Renderer and in the packet contract file. The packet code on both sides gets a way to write and read a block of bytes.
- **Limits.** 64 KB for a message to the client, 8 KB for a message from the client. A larger message is dropped and counted.
- **Server side.** As in the server specification: `[Message("battlepass.state")]` data records and a handler class. The emulator checks size and rate per player before a message reaches the plugin.
- **Client side.** `volt.messages.on(name, handler)` and `volt.messages.send(name, body)`.
- **Question and answer.** `volt.messages.request(name, body)` sends a message and waits for the answer of the server part, 5 seconds at most. The request number links the answer to the question. A claim button uses it to show the result.
- **List of server plugins.** After login the emulator sends the list of its active plugins, also when the list is empty. Each entry has the `messages` number and a start counter. It sends the list again when a plugin starts or stops. Volt uses it to start and stop the client parts that need a server part. The start counter goes up when the owner stops and starts a plugin or loads it again. It shows Volt that this happened, also when both steps fall between two lists. Volt then stops the client part and starts it with a fresh `volt` object. Volt listens for the list before it releases the login packets, so the first list is not lost. When no list comes within 10 seconds, the client parts that need a server part stay off and staff see a notice.
- **Ready signal.** When `activate` of a plugin is done, Volt tells the emulator: this client part, this version, this `messages` number, started for this start counter of the plugin, is ready. The emulator ignores a signal for another start counter, so a late signal of an older client part does not count for the new one. For an `activate` that returns a promise, that is when the promise is done. Plugins that become ready at the same time go into one message. The ready signal does not count for the message limit of the player. The server part gets the event "client part ready" for that player. It sends its first data then, not at login. Volt sends the signal once for each start of the client part, and the emulator remembers it. After a restart of the plugin process the emulator gives the event again itself, for all online players whose client part is ready.
- **No client part.** A message for a player whose client part is not ready is dropped and counted. An older Volt without plugin support ignores plugin packets.
- **Messages of Volt itself.** The list of server plugins, the ready signal, the error reports and the Wired editor list use the same packet pair, with names that start with `volt.`. No plugin can use these names.
- **Types.** In this release the author writes the message types in both parts by hand. A tool that writes the TypeScript types from the C# records comes later.
- **Error reports.** Volt sends the errors of a client part to the emulator when the plugin has a server part: plugin id, kind and a short text. The emulator limits them per player and shows them in `plugins info`. Errors of plugins without a server part and of the theme are shown in the plugin status window (section 11).

## 11. When a plugin fails

A client plugin runs in the page, next to Volt. Volt cannot put it in a separate process, because the plugin must draw into Volt windows. So the safety nets are these:

| Net | What it does |
|---|---|
| Guard around each plugin part | An error while a plugin window, button or menu entry is drawn removes only that part. A part that waits for data shows its own small loading sign |
| Guard around each replaced part | An error in a part that the theme put in the place of a Volt part brings the Volt part back |
| Guard around each call | An error in a plugin event handler, hook, command or message handler is caught and counted |
| Errors outside the guards | The public interface parts catch errors in the handlers a plugin gives them, for example a click handler. An error in a timer or a promise of a plugin is caught at page level. Volt finds the plugin by the address of its file |
| Switch-off | After 3 errors in one session the plugin is stopped for that session. Staff see a notice |
| Start check | An error in the plugin file or in `activate` stops the plugin. Volt removes what it had added |
| Time limits | A plugin file that does not load in 10 seconds is skipped. An `activate` that is not done after 3 seconds is reported. Volt does not wait for it |
| Freeze at start | Volt sets a mark per plugin and for the theme code before it loads and runs them, and removes it after the first drawn picture. It also removes it when the player closes the page. A mark that is still there on the next load means the page died. Volt then starts the marked ones one by one. A plugin or theme is switched off only when the page dies a second time while it starts alone. So one closed tab or one reload at a bad moment does not switch anything off. It stays off on that device until it has a new version |
| Start without plugins | A button on the error screen, a button on the loading screen when the start takes too long, and `?safe=1` in the address start Volt without plugins and with the standard look. This works in each build mode of Volt. It only affects the player who uses it |
| Switch for the owner | Remove the name from the config: off at the next page load. `plugins disable <id>` on the server: the server part and the client part that needs it stop at once for all online players |

**Plugin status window.** Staff can open a window in Volt that lists the theme and every plugin: version, kind of access, state, load time, size and the last errors. The owner sees problems without the browser tools.

**Clean-up.** Volt writes down everything a plugin adds through the API: windows, buttons, menu entries, commands, handlers, message listeners, timers, CSS, texts, stores and replaced parts. When the plugin stops, Volt removes all of it. After that the `volt` object of the plugin does nothing anymore. `deactivate()` is only for things the plugin made outside the API.

**Speed.** Plugins download next to the normal start, share React with Volt and can load large parts on demand. Volt never waits for a plugin before it shows the client.

## 12. Themes

### 12.1 What a theme is

A theme is a folder with a `theme.json` file. The hotel names its themes in the config, and each player picks one.

- **The choice.** The settings window of Volt has a "Theme" option when `theme.choices` is not empty. It lists "Standard" (the look of Volt) and each theme of `theme.choices` with the name from its `theme.json`. A pick applies at once, without a new login.
- **Where the choice is kept.** In the browser of the player, per device. Volt must know the theme before the login, so a theme never shows up late over the standard look. A player on a new device starts with `theme.active`.
- **What the hotel controls.** Only themes in `theme.choices` and the theme in `theme.active` can run. A stored choice that the hotel no longer offers is dropped, and the player gets `theme.active` again.
- **A theme that fails.** A theme that fails or freezes is switched off on that device, as before. The player then sees the standard look and a notice, and can pick another theme.
- **Standard themes.** Volt ships its own themes in its `themes` folder. The first one is `liquid-glass`: the same interface with a modern glass look. The standard look of Volt stays the default.

```json
{
  "id": "neon",
  "name": "Neon",
  "version": "1.0.0",
  "contract": "1.0",
  "tokens": {
    "--habbo-blue-header": "#2a0f4d",
    "--volt-card-surface": "#1b1033",
    "--volt-card-text": "#f4e9ff"
  },
  "images": {
    "window.frame": { "file": "img/frame.png", "slice": [28, 8, 8, 8] },
    "toolbar.icon.catalog": "img/catalog.png"
  },
  "styles": ["cards.css"],
  "entry": "index.js"
}
```

### 12.2 Four levels

A theme uses as many levels as it needs. The first three need no code.

| Level | What the author writes | What it changes | Stays stable in a Volt update |
|---|---|---|---|
| 1. Values | `tokens`: values for the named CSS variables of Volt | Colours, text colours, borders, corner sizes and shadows that have a name | Yes. The list of names is part of the contract |
| 2. Images | `images`: a file for a named image | Window frame, header, close button, tabs, buttons, form fields, scroll bars, toolbar icons | Yes. The list of names is part of the contract |
| 3. Free CSS | `styles`: CSS files | Anything that CSS can change, also fonts and parts without a name | Only when the CSS uses the public part names |
| 4. Code | `entry`: a module, as a plugin has | Any part of the interface, or all of it | The ids of the parts are stable. Code with open access is checked after each Volt update |

### 12.3 Levels 1 to 3: the look

- **Values cover named things only.** A colour that is fixed in the CSS of Volt today has no name. A theme changes it with free CSS. More names are added by demand.
- **Images.** An image with the size of the standard image needs only the file. An image with another size also gives its border sizes, as in the example.
- **Public part names.** Volt marks its main building blocks with a fixed name, for example `data-volt-part="window"`, `window-header`, `tab`, `button`, `toolbar`, `toolbar-item`, `menu` and `notification`. Theme CSS should point at these names. The internal class names of Volt can change in any update.
- **The contract** is four lists: the value names, the image names, the part names and the ids of the interface parts (section 12.4). It has its own version. Names are only added inside one version. A theme says which version it was made for.
- **Plugins follow the theme.** Plugin windows use the public interface parts, so they get the theme without extra work. Each plugin part has `data-volt-plugin="<id>"`, so a theme can also style one plugin.

### 12.4 Level 4: a theme with code

This is the level for a complete look of its own. The theme code is a module like a plugin. It can do everything a plugin can do. It is written like the interface of Volt: React components on top of the Renderer, with open access (section 8).

**Three layers.** The interface of Volt is split into three layers:

| Layer | What it is | Can a theme replace it? |
|---|---|---|
| The shell | Everything that must always run: the start, the login, the lost-connection screen, the place where windows are drawn, the loading screen and the error screen | No |
| The jobs | Work that a part does for the whole client, for example packets that arrive once at login, or links that open a window | No. Volt always runs them |
| The parts | What the player sees: the toolbar, the hotel view, the room view, the right side, and each window, such as the navigator, the catalog and the inventory | Yes |

Each part gets an id, for example `core.toolbar`, `core.hotel-view`, `core.navigator`, `core.catalog` and `core.inventory`. The ids are part of the contract.

A theme can:

- **replace a part:** its own component is drawn in the place of the Volt part. The theme's toolbar instead of the toolbar of Volt, for example;
- **replace the root:** the theme draws the whole interface itself, inside the shell. It places single Volt parts where it wants them, for example the inventory window of Volt next to its own toolbar;
- keep everything else as Volt has it. A theme that replaces three parts gets all other parts, and all new parts of later Volt versions, without work.

Rules:

- **Jobs stay.** A replaced part does not have to do the jobs that other parts need. Volt runs them. The data of a part lives outside the part, in the shared hooks and stores of Volt, so a new part and the Volt part read the same data.
- **Named places.** Some parts hold a place for another part: the toolbar holds the chat field and the friend bar. These places have names in the contract. A theme's toolbar says where the chat field goes. If it does not, Volt puts the chat field at a standard place. Only a theme takes a named place: `Place` in a plugin window is a plain element.
- **Windows of Volt draw themselves** into the window layer of the shell. A theme places them by showing or hiding them, not by layout.
- **Only the theme replaces parts.** A plugin adds things. A plugin that wants its own navigator takes over the link with a hook (section 9).
- **The first set of ids** is the 46 parts of the interface list and the root. Smaller pieces, such as the purse, the chat field and single room widgets, get an id when a theme needs it. Until then a theme copies the Volt component and changes it.
- **Loading and error screens** are always those of Volt. A theme styles the loading screen with levels 1 to 3.
- **Fall-back.** When a replaced part fails, Volt draws its own part in that place. A theme part that is not drawn after 3 seconds counts as failed, and the Volt part stays for the session. When the root of a theme fails, Volt draws its own interface. Staff see a notice for each failed part, and the status window shows that the theme runs with a failed part. This works because the jobs and the data are outside the parts.

### 12.5 Work in Volt that themes need

1. **Loader.** Read the active theme from the config, set the values on the page root, load the CSS files and the code.
2. **One place for standard values.** Today many values are set on the part itself, and some again inside single windows. They move to the page root, so a theme value wins.
3. **Image names.** The frame, the close button, the tabs, the buttons, the check boxes and the radio buttons already use variables for their images. The same is done for form fields, scroll bars and toolbar icons. Some places name the frame image directly: the shadow frame of windows, which also has fixed border sizes in code, some CSS files of single windows, and a few windows that import the image. All of them read the theme image and its border sizes instead.
4. **Part names.** Add the public names to the building blocks.
5. **CSS layers, so the rule for "who wins" is clear.** A build step puts all Volt CSS into one CSS layer. Volt declares one more layer in front of all others, `volt-theme-force`. Theme CSS itself is loaded outside every layer. Then:
   - A normal theme rule wins over every normal Volt rule, however exact the Volt rule is.
   - A Volt rule that is marked `!important` wins over every theme rule outside a layer, also over a theme rule with `!important`. For these, the theme writes its rule with `!important` inside `@layer volt-theme-force { ... }`. Rules in that layer win over everything. The theme template and the documentation explain this with an example.
   - Plugin CSS gets its own layer, after Volt CSS. Theme CSS wins over it, so a theme can restyle a plugin.
   - The layers of Tailwind stay where they are, in front of the Volt layer. So Volt rules and Tailwind rules keep the order they have today.
   - Phase V0 proves that the standard look does not change when Volt CSS moves into the layer.
6. **Shell, jobs and parts.** This is the largest single piece of work, and it is not mechanical.
   - Move the shared jobs out of the interface list into the shell.
   - Go through the 46 parts. Where a part does a job that others need, or keeps data from a packet that arrives only once, move that out of the part.
   - Make the places for the chat field and the friend bar named places.
   - Draw the interface from the list of named parts. Each part gets its own guard. This also helps Volt itself: today an error in one window can replace the whole client with the error screen.
7. **Open access.** Put the Renderer, the shared code of Volt and the shared libraries into the shared object, and make their types part of the SDK package.

**Scope for the release.** All four levels work. Level 1 covers every value that has a name today, about 120, plus the names that the work above adds. Level 2 covers the window frame, header, close button, tabs, buttons, form fields, scroll bars and toolbar icons. Other pictures get no image name in this release; a theme changes them with free CSS or with code. Level 4 covers the root and the 46 parts of the interface list.

## 13. Wired boxes from plugins

A plugin box needs an editor window in Volt. There are three ways. The first two need no client code.

| Way | Who writes what | When to use it |
|---|---|---|
| 1. An existing editor | The server part names one of the editors Volt has | The box needs the same fields as a box that exists |
| 2. A described form | The server part describes its fields. Volt builds the editor from its own Wired form parts. No client code | Most custom boxes |
| 3. Its own editor | The client plugin registers an editor component, built from the Wired form parts | A box with special interface needs |

- **What a box can store.** A Wired box stores a list of whole numbers, one text, picked furni, a delay and player sources. A described form maps each field to one of these. Number fields, check boxes and choice lists use the numbers. So a described form can have one text field.
- **How Volt finds the editor.** For ways 2 and 3 the emulator gives each plugin editor a number in a reserved range. The number is separate for each kind of box: trigger, effect and condition. The emulator sends the list after login. Volt looks in this list when it gets a number it does not know.
- The Wired design note of server phase 0 settles the details.

## 14. The battle pass, end to end

Two things to install: the folder `plugins/battlepass/` in the Volt folder with its name in the config, and `battlepass.dll` in the `plugins` folder of the emulator. No change in the emulator source and no change in the Volt source.

The pass has two reward tracks over one line of tiers: a free track for every player, and a gold track for players with the gold pass of the season.

**Server part:**

- Tables for seasons, tiers and rewards. Every reward belongs to a tier and a track, free or gold. A tier can have several rewards per track. A hotel without a season gets a small example season with rewards on both tracks; a hotel with seasons keeps them, and an older reward row counts as free.
- Player data for the experience points. A table for the claims of each track, and a table for the gold pass of each player and season. The gold pass ends with its season.
- Event handlers give experience points: time in rooms, chat, achievements, games.
- A reward is given with a "once only" key, so a player never gets it twice. A free reward needs the tier; a gold reward needs the tier and the gold pass. A player who gets the gold pass later can claim the gold rewards of every tier already reached.
- The player buys the gold pass or the next tier in the client, at a price that the owner sets (a currency and an amount; 0 stops the sale). Each payment takes the currency with a "once only" key before it gives anything, so a request that is repeated after a crash never takes twice and never gives twice. The request names the price that the player confirmed, so a changed price is refused.
- Staff give the gold pass with `:givegoldpass <name>`, and a website gives it with the RCON command `battlepass.give_gold_pass <player id>`, for example after a payment on the website.
- Messages: `battlepass.season` (the tiers, the rewards of both tracks, the end of the season and the prices) and `battlepass.state` (the points, the tier, the gold pass and the claims of each track) to the client. The requests `battlepass.claim`, `battlepass.buy_gold_pass` and `battlepass.buy_level` from the client, each with a typed answer and a short code when it is refused.
- Settings for the prices and the points, texts for what the server says, a schedule that ends the season, a staff command to give points.

**Client part:**

- A toolbar button with a badge for the rewards that can be claimed on both tracks.
- One wide window. The header shows the season, the time until its end, the tier and the bar to the next tier, a "Level up" button with its price, and a "Get the gold pass" button with its price, or a "Gold pass active" mark.
- Below it, the gold track on top, the line of tiers in the middle and the free track at the bottom, beside a fixed column with the names of the tracks. The tracks scroll sideways and open at the tier of the player. The line is filled up to the points of the player.
- A card per tier and track shows the pictures and the amounts of its rewards, from the game data lookup. A card is not reached yet, ready (a click claims it), claimed (a tick), or locked because the player has no gold pass (a padlock; a click offers the gold pass).
- Buying asks first, with the price. A refused request says why in plain words.
- A small bar next to the purse with the tier, and a bubble with a link to the window when the player reaches a tier or gets the gold pass.
- Texts in English, German and Dutch. The window takes its colours from the values of the theme, and has two colours of its own, for gold and for free, that a theme can set.

**Flow:**

1. The player logs in. The emulator sends its list of plugins. Volt sees `battlepass` with the same `messages` number, starts the client part and sends the ready signal.
2. The server part gets "client part ready". It sends `battlepass.season` and `battlepass.state`. The button shows the badge.
3. The player chats. The server part adds points and sends the new state; the line moves. At a new tier the client shows a bubble.
4. The player clicks a ready card. The client sends `battlepass.claim` with the tier and the track. The server part checks the tier, the track and the gold pass, gives the rewards once and answers.
5. The player clicks "Get the gold pass" and confirms the price. The client sends `battlepass.buy_gold_pass` with that price. The server part takes the price once, stores the gold pass and sends the new state; the gold cards of the reached tiers are ready.

The theme of the hotel restyles the battle pass window without extra work, because the window uses the public interface parts and the values of the theme.

## 15. Tools for authors

- **SDK package** for npm: the types of the stable API, the interface parts, the stand-in files for React, and the stand-in files and types for open access. Its version shows the API version and the Volt version it was made from.
- **Templates:** a plugin project and a theme project that build with the right settings. The theme project has every name of the contract with its standard value.
- **Development mode.** A switch in `ui-config.json` lets Volt load one plugin or theme from the author's own computer and start it again when a file changes. It is off by default and is never set through the page address.
- **Example plugins and an example theme** in the repository. One plugin uses every extension point. The theme uses all four levels and replaces the toolbar. They are also the check for each release.
- **Documentation:** first plugin, first theme, each extension point, messages, the contract lists, the list of interface parts.

## 16. Limits of this design

| Limit | Why | What reduces it |
|---|---|---|
| A client plugin is trusted code. It can do what the player can do in the page | The same decision as on the server: the owner chooses which plugins to trust | Players cannot add plugins. Addresses come only from the hotel config |
| A plugin with both parts is installed in two places | Volt and the emulator are separate | The same id on both sides, the `messages` number, the notice to staff when a part is missing |
| The owner must name each plugin and the theme in the config | A web server cannot list a folder | One line per plugin |
| A new or changed client plugin or theme reaches a player at the next page load | The files come from a plain web server | Stopping a server part still stops its client part at once |
| A plugin that freezes the page after the start cannot be stopped by Volt | It runs in the page | The check at start, start without plugins, the switches of the owner |
| The code of a stopped plugin stays in memory until the page reloads | A browser cannot unload a module | It is small. Everything the plugin added is removed |
| All players get all client plugins, staff tools too | The list is the same for everyone | The plugin shows parts by permission. The server part checks every message |
| Code with open access can break in a Volt update | It uses the inside of Volt and the Renderer | The stable API for features. The stated Volt version and the notice to staff. The guards |
| The client gets larger, by an estimate of 5 to 10 percent for the Renderer file | Open access keeps every export in the build | Phase V0 measures it |
| On a first visit the standard look shows for a moment | The theme loads after the page starts | From the second visit the saved values are used at once |
| Theme code cannot replace the loading screen and the error screen | They must work when theme code fails | Values, images and CSS style the loading screen |
| Only the theme can replace parts of the interface. Smaller pieces inside a part have no id yet | Two owners of one part need rules that nobody asked for. Each id is a promise | A plugin takes over a window with a link hook. A theme copies the Volt component. Ids are added by demand |
| In the protected build mode of Volt, plugin and theme files are not protected | They are added after the build | Later |
| A theme value changes named things only | Many colours in the CSS of Volt have no name yet | Free CSS, code, and more names by demand |
| A described Wired form has one text field | A Wired box stores one text | Its own editor, or numbers and lists |
| A message is 64 KB at most | The packet size | Send long lists in pages |

## 17. Changes and delivery

**Volt:**

- The plugin runtime: config reader, loader, the shared object for React, the Renderer and the shared code of Volt, the `volt` API object, the record of what each plugin added, guards, limits, the start check, the plugin status window.
- Lists that plugins can add to, with named places in the toolbar, menus, settings, screen and hotel view.
- The interface as a shell, jobs and a list of named parts that can be replaced (section 12.5, point 6).
- The early fetch of `ui-config.json` in the start.
- The public interface parts as thin covers.
- The theme loader, the contract lists, the work of section 12.5.
- Wired: the lookup for numbers Volt does not know, the described form.
- The error screen and the loading screen get the button "start without plugins".
- Removed: `VoltPluginApi.ts`, `ExternalPluginLoader.tsx`, their use in the room tools panel, the `external.plugins` setting, `public/plugins/room-builder.js`, and the old text in `custom-themes/README.md`. The demo theme moves to the new format. A Volt release ships no files in `plugins` and `themes`.
- The SDK package, the templates, the examples and the documentation.

**Renderer:** the packet pair (the two ids, the message table, one composer, one event and one parser, the contract file), a way to write and read a block of bytes in a packet, and a way to remove texts that a plugin added.

**Emulator:** the packet pair, the list of active plugins for the client, the ready signal with its event, the error reports, and the Wired editor list. It does not store or serve client files. The server specification lists the same work.

**Installers:** add `plugins` and `themes` of Volt to the backup, and add the cache rule for both folders to new and to installed hotels. The Windows site already checks files outside `assets` on each load; phase V1 confirms that.

**Phases.** Each phase can merge on its own. There is one public release, together with the server plugin system.

| Phase | Content | Proof | Size |
|---|---|---|---|
| V0. Paper API and tests of the risky parts | The stable API as TypeScript types. The battle pass client, a level bar, a wardrobe window and a Wired editor written against them. A built plugin loaded into a finished Volt build with the shared React and with open access, in each build mode of Volt. The size of the client with open access. The shell, and two hard parts moved into the list of named parts: the toolbar with the chat field, and the navigator. A test theme replaces both. The type package for open access. The guards and the start check. The CSS layer step. The two packet ids. The first contract lists | The examples compile. The loaded plugin draws a window, uses React state and reads the room through open access, in each build mode. With the test theme the chat field and the navigator links still work, and a part that throws an error gives way to the Volt part. The standard look is the same before and after the CSS layer step. The size is known | large |
| V1. Core | Config list, loader, API object, record and clean-up, guards, limits, start check, start without plugins, plugin status window. Windows, dialogs, toolbar, links, texts, files, CSS, storage, timers. First interface parts. The old API is removed. The installer changes | A plugin adds a button and a window to a finished build. Fault plugins: error at start, error while drawing, error in a click handler, a part that waits forever, freeze at start, missing file. Volt keeps running each time. An update with the installer keeps the plugin, and a changed file reaches the player on the next load | large |
| V2. Messages | Packet pair, list of server plugins, ready signal, `messages`, error reports | An echo plugin with both parts. The first data arrives after a slow start and after a restart of the plugin process. A wrong `messages` number keeps the client part off. `plugins disable` reaches an online player | medium |
| V3. More extension points | Menus, chat commands, settings, screen parts, notifications, state, game data, events, hooks | The example plugin uses each one | large |
| V4. Themes: the look | Loader, values, images, CSS layers, part names, the release scope of levels 1 to 3 | The demo theme in the new format changes every part of that scope. The standard look is unchanged without a theme | large |
| V5. Themes: code | The shell, the jobs and all 46 parts in the list of named parts, replace, the root, the named places, the fall-back to the Volt part, open access with its types | The example theme replaces the toolbar and one window. A second example theme replaces the root and still shows the inventory window of Volt. A part that throws an error gives way to the Volt part. Without a theme, Volt works as before in every window | very large |
| V6. Wired editors | The described form and plugin editors | A plugin box with a described form, and one with its own editor | medium |
| V7. Author tools and battle pass | SDK package, templates, development mode, documentation | The battle pass runs with both parts. A new author builds a plugin and a theme from the documentation alone | medium |

V4 does not depend on V2, V3 or V6. It can run next to them. V5 needs V1 and V4. V2 needs the client messages of the emulator, which the server specification has in its phase 5. That part of the server work is done earlier, together with V2. V6 needs server phase 4. V7 is the same step as server phase 5.

**How each phase is proven.** Volt and the Renderer get no new test files. Each phase is proven by a build, a run in a real client and screenshots. For the look, screenshots of the same windows are compared before and after a change. The emulator parts get normal tests.

**Later, after the release:** update of plugins without a page reload, the tool that writes message types, more names for values and images, ids for smaller pieces of the interface, parts replaced by plugins, and more of the open access moved into the stable API by demand.

## 18. Decisions of the project owner

All decided:

- The old plugin API of Volt is removed. Nobody uses it.
- Client plugins and themes sit in the Volt folder. The emulator handles its own plugins and the messages only.
- The hotel names the themes it offers, and each player picks one in the settings. The choice is kept per device. The standard look of Volt is the default. (This replaces the earlier decision "a hotel serves one theme, players do not choose".)
- A theme can be a complete interface of its own, built on the Renderer like the interface of Volt.
- Plugins are trusted code. There is no approval step. There is one release.

No decision is open.

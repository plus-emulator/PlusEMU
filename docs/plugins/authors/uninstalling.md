# Uninstalling a plugin

A plugin has no code for its uninstall. The emulator cleans up, from records that it keeps itself. So a plugin that is broken or blocked can be removed too, and the owner sees before the delete what goes and what stays.

This is about plugins that the owner installs from the marketplace. The owner chooses: keep what the plugin saved, or delete it. The delete is the command [`plugins purge`](rcon-commands.md#delete-the-data-of-a-plugin). Plus Manager uses it.

**The rule: what belongs to the plugin and nothing else points at goes. The rest stays, and the answer says what stays and why.**

| What | What happens |
|---|---|
| The tables of the plugin, `plg_<id>_*` | Go. |
| The plugin folder, its copies and `.data/<id>` | Go. The plugin folder stays when its `.managed` marker names another installation. |
| Settings and texts, `plugin.<id>.*` | Go. A new installation starts with the default values. |
| Once-only keys | Go. A reward that a player already got can be claimed again when the plugin is installed again. |
| [Permission keys](permission-keys.md) `<id>.*`, with what ranks and players hold of them | Go when the plugin registered them. A key stays when a catalogue page, a navigator category, a room model, a chat style or a badge still needs it. It goes on working without the plugin, so nothing that was locked becomes open. It ends at the next start of the emulator after the last of them is gone. |
| A right with a wildcard, such as `fishing.*` | Stays. |
| A key with this word that the plugin did not register, and every key when the id is a [reserved word](manifest.md#the-id) | Stays. |
| [Furniture rows](furniture.md#furniture-rows) that the plugin added | Go when nothing points at them: no furni of a player, catalogue offer, gift, marketplace offer, crafting recipe, prize, music disc, reward, quest, collectible or Wired contract. |
| Furni of players | Stay, with their furniture row. They become plain furni, and a ball is no ball any more. |
| Catalogue entries that the plugin added | Go. A page stays when something else is on it. An offer stays when the hotel shows it on another page, or as a targeted offer, a club gift, a limited offer or a promotion. |
| Wired boxes, interactions and balls | Go, also in rooms that are loaded. |
| The number of the last saved event | Goes. |

What this means for your plugin:

- **Use only the names that the SDK gives you.** The emulator finds data by the plugin id. It never deletes a row that another plugin or the hotel made, also when the name looks like yours.
- **A furniture row counts as yours only when your plugin added it** with `[FurniDefinition]`, in the installation that is removed. A row that the owner imported stays. So does a row from before the emulator kept records: "Kept, no record says who made it."
- **An owner who renames your furniture row, catalogue page or offer keeps it.** The purge only deletes a row that still has the name that the plugin gave it.
- **Write no file outside `PluginInfo.DataDirectory`.** The emulator does not know about other files, so they stay.

Furniture and catalogue entries that had to stay can go later: install the plugin again and delete it with its data when nothing uses them any more.

Something that the emulator cannot delete, such as a file on a broken disk, does not stop the clean-up. It stays, and the answer says so.

When the owner keeps the data, all of this stays. An install again goes on with it, and the plugin gets no old events a second time. An install after a delete is a new installation: it gets no data and no waiting events of the one before.

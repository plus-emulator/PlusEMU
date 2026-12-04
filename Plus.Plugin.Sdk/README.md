# Plus.Plugin.Sdk

The contract that plugins for the Plus emulator are built against: commands, events, hooks, storage, messages to the client part in Volt, and more.

The package also:

- puts `plugin.json` into the plugin DLL;
- writes `messages.json` from the message records, for the client part;
- checks plugin code with analyzers (`PLUS0001` to `PLUS0006`).

Start with `dotnet new install Plus.Plugin.Templates` and `dotnet new plus-plugin -n <Name>`. The guide for plugin authors is in the PlusEMU repository: `docs/plugins/authors/`.

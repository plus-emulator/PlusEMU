# Build checks

The SDK package checks your plugin while it builds. The checks find mistakes that compile but break the rules of a plugin. Each check says what to do instead.

## Warnings

| Id | What it finds | What to do |
|---|---|---|
| `PLUS0001` | A call in the `Handle` method of a hook, such as `WhisperAsync`, also one whose task you throw away. The same goes for `Run` of a Wired effect, `Check` of a Wired condition and the steps of a furni interaction. | Hand the work to `IPluginQueue.Post`. See [Hooks](hooks.md). |
| `PLUS0002` | A `[Message]` name that does not start with the plugin id from `plugin.json` and a dot. | Use `<id>.<name>`, such as `guide.state`. |
| `PLUS0003` | A permission key written as text in `Has` or `Number`. | Declare the key as a `const string` field with `[PermissionKey]`, and pass the field. See [Permission keys](permission-keys.md). |
| `PLUS0004` | A field or an auto-property with a setter that can change, in a hook class, a Wired effect, a Wired condition or a furni interaction. Hooks run at the same time on several threads. | Make the field `readonly` or the property get-only, or keep shared state in a service that is safe for threads. |
| `PLUS0006` | `DateTime.Now`, `DateTime.UtcNow` or `DateTime.Today`. | Read the time from `TimeProvider`. See [How plugin code runs](how-code-runs.md#the-time). |

A request whose `IRequest<TAnswer>` does not match its handler does not compile at all, so it needs no warning.

To make the warnings stop the build, build with `-warnaserror`:

```sh
dotnet build -warnaserror
```

## Errors

| Id | What it finds | What to do |
|---|---|---|
| `PLUS0100` | A message record breaks a rule of `messages.json`: a name of another plugin, two records with one name, or a field type that a message cannot carry. The messages tool also stops with this error when it cannot read `plugin.json` or the plugin. | Fix the record, or the file that the error names. The error names the record and the field. See [Messages to the client part](client-messages.md). |
| `PLUS0101` | In a CI build (`ContinuousIntegrationBuild=true`), `messages.json` is not current. | Build once on your machine and commit `messages.json`. |

## Switch a check off

A check that does not fit one place can be switched off there with `#pragma warning disable PLUS0004`, or for the project with `<NoWarn>$(NoWarn);PLUS0004</NoWarn>`. Write down why.

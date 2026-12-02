# Messages between a server plugin and its client part

This file is the contract between the emulator and Volt. A server plugin and its client part talk with named JSON messages. One packet pair carries all of them. Volt uses the same pair for its own messages, whose names start with `volt.`.

## The packets

| Direction | Id | Emulator name |
|---|---|---|
| Client to server | 4090 | `PluginMessageEvent` |
| Server to client | 4090 | `PluginMessageComposer` |

Both ids are in the custom range `client_extensions` (client to server 4080 to 4099, server to client 4050 to 4099).

- The emulator sends packet 4090 only to clients on the web socket. A client on the Flash socket never gets it, and the emulator ignores it from such a client.
- The emulator handles packet 4090 only after the login of the player.
- An older Volt that does not know packet 4090 ignores it.

### Byte layout

Both packets have the same layout. Numbers are big-endian, as in every other packet.

| Field | Type | Bytes |
|---|---|---|
| Name | string | 2 bytes with the length in bytes, then the name in UTF-8 |
| Request number | int | 4 |
| Body length | int | 4 |
| Body | bytes | as many as the body length, JSON in UTF-8 |

Example: the server sends `{"level":3}` as `battlepass.state`, without a request number.

```
00 10                                  name length 16
62 61 74 74 6C 65 70 61 73 73 2E 73 74 61 74 65   "battlepass.state"
00 00 00 00                            request number 0
00 00 00 0B                            body length 11
7B 22 6C 65 76 65 6C 22 3A 33 7D       {"level":3}
```

A packet whose body length is below 0 or longer than the rest of the packet is dropped. A packet that ends too early is dropped. Neither closes the connection.

## Names

- A name is the plugin id, a dot, then 1 to 64 letters, digits, dots, hyphens or underscores. Example: `battlepass.claim_result`.
- The plugin id has 3 to 24 lower-case letters and digits and starts with a letter.
- Names that start with `volt.` belong to Volt and the emulator. No plugin can send or get them, because `volt` is a reserved plugin id.
- A plugin can only send names that start with its own id. A message from a client goes only to the plugin whose id starts the name.

## Request numbers

- 0 means the message is no question and no answer.
- Volt gives each question (`volt.messages.request`) its own number above 0.
- The answer of the server part has the same request number. Its name is the name of the answer record, for example `battlepass.claim_result` for the question `battlepass.claim`.
- A question whose handler fails gets no answer. Volt stops waiting after 5 seconds.
- A request number below 0 is dropped.

## Body

The body is one JSON object in UTF-8. A message without data has the body `{}`.

How the server part writes and reads its message records:

| C# | JSON |
|---|---|
| Property `XpForNext` | `"xpForNext"` (camel case) |
| `bool`, `int`, `long`, `double` | `true`, `3`, `3.5` |
| `string` | `"text"` |
| Typed ids such as `PlayerId`, `RoomId`, `FurniId`, `AvatarId` | a number, such as `42` |
| Enum | the name of the member, exactly as in C#, such as `"Happy"`. A number is not accepted |
| `DateTime` (UTC) | ISO 8601 text, such as `"2026-12-02T10:00:00Z"` |
| A nullable value | the value or `null` |
| A list | an array |
| Another record | an object |

A message from a client must fit the record of its handler:

- Every property that the record needs must be there. A property with a default value in the record may be left out.
- `null` is accepted only where the record allows it.
- A value of a wrong type is not accepted.
- Unknown properties are ignored.

## Limits

| Limit | Value |
|---|---|
| Body of a message from a client | 8 KB (8192 bytes) |
| Body of a message to a client | 64 KB (65536 bytes) |
| Messages from one player to plugins | 10 per second. `volt.ready` and `volt.error` do not count. Volt does not hold messages back: the emulator drops the extra ones and counts them |
| `volt.ready` from one player | 10 per minute |
| `volt.error` from one player | 10 per minute |
| Client parts in one `volt.ready` | 64 |

## What the emulator drops

A message from a client is dropped when one of these is true. A dropped message is counted for the plugin that its name names, when the emulator knows that plugin. It never disconnects the player.

- The body is larger than 8 KB.
- The name does not follow the rule, or names a plugin that does not run.
- The request number is below 0.
- The body is not one JSON object.
- The player sent more than 10 messages in the last second.
- The plugin has no handler for the name, or the body does not fit the record.

A message from a server part to a client is dropped when one of these is true:

- The client part of the plugin is not ready for that player, and the message is no answer.
- The player is not online, or is on the Flash socket.
- The body is larger than 64 KB, or the name does not belong to the plugin. The plugin then gets an error.

## Messages of Volt

### `volt.plugins` (server to client)

The list of server plugins.

```json
{"plugins":[{"id":"battlepass","messages":1,"start":2}]}
```

| Field | Meaning |
|---|---|
| `id` | The plugin id |
| `messages` | The `messages` number of the plugin's `plugin.json`. Volt starts a client part only when its own number is the same |
| `start` | The start counter of the plugin. It goes up each time the owner starts the plugin, switches it on, restarts it or loads it again. It stays the same when the plugin process ends and starts again on its own. A plugin that shares a process with a plugin that the owner restarts or loads again gets a new start counter too |

- The emulator sends the list to a client right after the login, also when it is empty: `{"plugins":[]}`.
- It sends the list again to every online client when it changes: a plugin starts or stops, or its start counter goes up.
- A plugin whose process ended and starts again on its own stays in the list. Its client parts keep running.
- When the start counter of a plugin changed, Volt stops the client part and starts it again with a fresh `volt` object.
- The request number is always 0.

### `volt.ready` (client to server)

The client parts that became ready. Several parts that become ready at the same time go into one message.

```json
{"parts":[{"id":"battlepass","version":"1.0.0","messages":1}]}
```

| Field | Meaning |
|---|---|
| `id` | The plugin id |
| `version` | The version of the client part, 1 to 32 characters. Volt does not load a client part with `messages` whose version is empty or longer |
| `messages` | The `messages` number of the client part |

- Send it when `activate` of the client part is done, once for each start of the client part.
- The server part gets the event `ClientPartReady` with the player and the version. Messages from the server part to this player go through from then on.
- A part with another `messages` number than the server plugin is ignored and counted.
- A part for a plugin that is not in the list is ignored.
- The emulator remembers the ready client parts of a player until the player logs out. After a new login in the same page, Volt sends `volt.ready` again for the client parts that run, when the next list arrives.
- After the plugin process ends and starts again, the emulator gives the server part the event again for every online player whose client part is ready. Volt does not send `volt.ready` again for that.
- When the start counter goes up, the emulator forgets the ready client parts of that plugin. The new client part sends `volt.ready` again.

### `volt.error` (client to server)

An error of a client part, for a plugin that has a server part.

```json
{"id":"battlepass","kind":"render","text":"Cannot read properties of undefined"}
```

| Field | Meaning |
|---|---|
| `id` | The plugin id |
| `kind` | A short word for where the error happened, such as `activate`, `render`, `message` or `timer`. 1 to 32 characters. Volt sends an error at the start as `activate`, and an error while a window draws as `render` with the id of the window at the start of `text` |
| `text` | A short text. The emulator keeps the first 200 characters |

- The emulator counts the reports per plugin and keeps the last 5. The owner sees them with `plugins info <id>`.
- A report for a plugin that the emulator does not know is ignored.

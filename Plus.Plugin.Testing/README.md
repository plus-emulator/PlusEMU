# Plus.Plugin.Testing

A small fake emulator for unit tests of Plus plugins. It loads the plugin's classes the way the emulator does, without a server and without a plugin process.

```csharp
await using var hotel = await FakeHotel.StartAsync<GreeterPlugin>();
var frank = await hotel.LoginAsync("Frank");
Assert.Equal("Welcome to the hotel, Frank!", frank.Whispers[0]);
```

The guide is in the PlusEMU repository: `docs/plugins/authors/testing.md`.

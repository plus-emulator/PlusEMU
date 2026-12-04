# Plus plugin templates

Makes a new plugin for the Plus emulator, with a test project that runs it in the fake hotel.

```sh
dotnet new install Plus.Plugin.Templates
dotnet new plus-plugin -n Greeter
cd Greeter
dotnet build
dotnet test
```

The guide for plugin authors is in the PlusEMU repository: `docs/plugins/authors/`.

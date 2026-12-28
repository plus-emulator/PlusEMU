using System.Diagnostics;
using System.Net.Sockets;
using Plus.Plugins;
using Xunit;

namespace Plus.Tests.Plugins;

/// <summary>What a marketplace folder may hold, and what makes a folder one of the marketplace when the start list is broken.</summary>
public sealed class PluginFolderTests : IDisposable
{
    private const string Special = "The plugin folder holds a special file, such as a pipe. A marketplace plugin can only have real files and folders.";
    private const string BadName = "The name of a file in the plugin folder is not valid text.";
    private const string BrokenMarker = "The .managed marker is broken.";

    private readonly CancellationTokenSource _over = new();

    public void Dispose() => _over.Cancel();

    internal static void Run(string program, params string[] arguments)
    {
        using var process = Process.Start(program, arguments);
        process.WaitForExit();
        Assert.Equal(0, process.ExitCode);
    }

    private void PutPipe(string path)
    {
        File.Delete(path);
        Run("mkfifo", path);
        _ = LetGoAsync(path);
    }

    /// <summary>Who opens a pipe to read waits for a writer. After a while a writer comes, so a test can fail and does not hang.</summary>
    private async Task LetGoAsync(string path)
    {
        await Task.Delay(TimeSpan.FromSeconds(10), _over.Token);

        while (File.Exists(path)) {
            File.OpenHandle(path, FileMode.Open, FileAccess.ReadWrite).Dispose();
            await Task.Delay(100, _over.Token);
        }
    }

    /// <summary>Makes a file or folder whose name is one byte that is no letter in UTF-8.</summary>
    private static void PutBadName(string folder, string command) => Run("sh", "-c", $"""{command} "$1/$(printf '\377')" """, "sh", folder);

    private static void AssertRefused(MarketplaceHotel hotel, string reason)
    {
        var refused = Assert.Single(hotel.Harness.Manager.List(), plugin => plugin.Id == "echo");
        Assert.Equal((PluginState.Rejected, reason), (refused.State, refused.Detail));
        Assert.False(Directory.Exists(Path.Combine(hotel.Harness.Root, ".staging", "echo")));
        Assert.Equal(["keeper"], hotel.Fake!.Children.Select(child => child.Group));
    }

    [Theory]
    [InlineData("pipe", Special)]
    [InlineData("deep pipe", Special)]
    [InlineData("socket", Special)]
    [InlineData("pipe as the plugin file", Special)]
    [InlineData("pipe as the marker", BrokenMarker)]
    [InlineData("file name", BadName)]
    [InlineData("folder name", BadName)]
    public async Task AFolderWithSomethingElseThanRealFilesIsRefusedBeforeItIsCopied(string holds, string reason)
    {
        if (OperatingSystem.IsWindows()) {
            return;
        }

        await using var hotel = new MarketplaceHotel().Install("echo").Install("keeper");
        var folder = hotel.Folder("echo");
        using var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);

        switch (holds) {
            case "pipe":
                PutPipe(Path.Combine(folder, "data"));
                break;
            case "deep pipe":
                PutPipe(Path.Combine(Directory.CreateDirectory(Path.Combine(folder, "a", "b")).FullName, "data"));
                break;
            case "socket":
                socket.Bind(new UnixDomainSocketEndPoint(Path.Combine(folder, "data")));
                break;
            case "pipe as the plugin file":
                PutPipe(Path.Combine(folder, "echo.dll"));
                break;
            case "pipe as the marker":
                PutPipe(Path.Combine(folder, ".managed"));
                break;
            case "file name":
                PutBadName(folder, "touch");
                break;
            case "folder name":
                PutBadName(folder, "mkdir");
                break;
        }

        await hotel.Started();

        AssertRefused(hotel, reason);
        Assert.Equal(reason switch { BadName => "invalid_file_name", BrokenMarker => "other_marker", _ => "special_file" }, (await hotel.Ask("status", "echo")).Text("reasonCode"));
    }

    [Fact]
    public async Task AStartIsRefusedWhenASpecialFileCameIntoTheFolder()
    {
        if (OperatingSystem.IsWindows()) {
            return;
        }

        await using var hotel = await new MarketplaceHotel().Install("echo").Started();
        await hotel.Do("echo", "5d0e", "stop", "echo", "5d0e");
        PutPipe(Path.Combine(hotel.Folder("echo"), "data"));

        var status = await hotel.Do("echo", "77aa", "start", "echo", "77aa", "after", "5d0e");

        Assert.Equal(("failed", Special, false), (status.Text("result"), status.Text("reason"), status.Ran()));
        Assert.Equal("special_file", status.Text("reasonCode"));
        Assert.Equal("done", (await hotel.Ask("stop", "echo", "5d0e")).Text("result"));
    }

    [Fact]
    public async Task ALoosePipeDoesNotHoldUpTheOtherPlugins()
    {
        if (OperatingSystem.IsWindows()) {
            return;
        }

        await using var hotel = new MarketplaceHotel().Install("keeper");
        PutPipe(Path.Combine(hotel.Harness.Root, "echo.dll"));

        await Task.Run(hotel.Started).WaitAsync(TimeSpan.FromSeconds(8));

        AssertRefused(hotel, "The file could not be read as a plugin.");
        Assert.Equal(PluginState.Active, hotel.Harness.Status("keeper").State);
    }

    [Theory]
    [InlineData("pipe")]
    [InlineData("socket")]
    public async Task AnUploadedFolderWithASpecialFileDoesNotHoldUpTheOtherPlugins(string holds)
    {
        if (OperatingSystem.IsWindows()) {
            return;
        }

        await using var hotel = new MarketplaceHotel().Install("keeper");
        hotel.PutFiles("echo");
        File.Delete(Path.Combine(hotel.Folder("echo"), ".managed"));
        using var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);

        if (holds == "pipe") {
            PutPipe(Path.Combine(hotel.Folder("echo"), "data"));
        }
        else {
            socket.Bind(new UnixDomainSocketEndPoint(Path.Combine(hotel.Folder("echo"), "data")));
        }

        await Task.Run(hotel.Started).WaitAsync(TimeSpan.FromSeconds(8));

        AssertRefused(hotel, "The plugin folder holds a special file, such as a pipe.");
        Assert.Equal(PluginState.Active, hotel.Harness.Status("keeper").State);
    }

    /// <summary>A special file can come into the folder after it was checked. The copy then meets it.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ACopyDoesNotWaitForAPipe(bool marketplace)
    {
        if (OperatingSystem.IsWindows()) {
            return;
        }

        await using var hotel = new MarketplaceHotel().Install("echo");
        var folder = hotel.Folder("echo");
        PutPipe(Path.Combine(folder, "data"));
        var assembly = Path.Combine(folder, "echo.dll");
        var candidate = new PluginCandidate(folder, assembly, PluginManifestReader.Read(assembly), null) { Marker = marketplace ? new("echo", 1) : null };

        var copy = Task.Run(() => new PluginStaging(Path.Combine(hotel.Harness.Root, ".copies")).Stage(candidate)).WaitAsync(TimeSpan.FromSeconds(8));

        var refused = await Assert.ThrowsAsync<PluginRejectedException>(() => copy);
        Assert.Equal(marketplace ? Special : "The plugin folder holds a special file, such as a pipe.", refused.Message);
    }

    [Fact]
    public async Task APipeInPlaceOfTheStartListMakesItABrokenList()
    {
        if (OperatingSystem.IsWindows()) {
            return;
        }

        await using var hotel = new MarketplaceHotel().Install("echo");
        PutPipe(hotel.StartList);

        var list = await Task.Run(() => PluginStartList.Read(hotel.StartList)).WaitAsync(TimeSpan.FromSeconds(8));

        Assert.Equal(PluginStartList.Broken, list.Problem);
    }

    [Fact]
    public async Task AFileWhoseKindCannotBeReadCountsAsSpecial()
    {
        if (!OperatingSystem.IsLinux()) {
            return;
        }

        await using var hotel = new MarketplaceHotel().Install("echo");
        var folder = hotel.Folder("echo");
        File.CreateSymbolicLink(Path.Combine(folder, "loop"), Path.Combine(folder, "loop"));

        Assert.True(PluginFolder.IsSpecial(Path.Combine(folder, "loop")));
        Assert.False(PluginFolder.IsSpecial(Path.Combine(folder, "content.txt")));
        Assert.False(PluginFolder.IsSpecial(Path.Combine(folder, "nothing")));
        Assert.False(PluginFolder.IsSpecial(Path.Combine(folder, "content.txt", "nothing")));
    }

    [Fact]
    public async Task ACopyKeepsWhoMayRunAFile()
    {
        if (OperatingSystem.IsWindows()) {
            return;
        }

        await using var hotel = new MarketplaceHotel().Install("echo");
        const UnixFileMode Mode = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute | UnixFileMode.GroupRead;
        File.SetUnixFileMode(Path.Combine(hotel.Folder("echo"), "content.txt"), Mode);

        await hotel.Started();

        var copy = Assert.Single(Directory.GetFiles(Path.Combine(hotel.Harness.Root, ".staging"), "content.txt", SearchOption.AllDirectories));
        Assert.Equal((Mode, "one"), (File.GetUnixFileMode(copy), File.ReadAllText(copy)));
    }

    [Fact]
    public async Task ANameWithTheSignForAnUnknownLetterIsAValidName()
    {
        await using var hotel = new MarketplaceHotel().Install("echo");
        File.WriteAllText(Path.Combine(hotel.Folder("echo"), "a\uFFFDb.txt"), "text");
        hotel.List("echo");

        await hotel.Started();

        Assert.Equal(PluginState.Active, hotel.Harness.Status("echo").State);
    }

    [Theory]
    [InlineData("pipe")]
    [InlineData("link")]
    [InlineData("name")]
    public async Task ThereIsNoHashForAFolderThatCannotStart(string holds)
    {
        if (OperatingSystem.IsWindows()) {
            return;
        }

        await using var hotel = new MarketplaceHotel().Install("echo");
        var folder = hotel.Folder("echo");
        Assert.NotNull(PluginFilesHash.Of(folder));

        switch (holds) {
            case "pipe":
                PutPipe(Path.Combine(folder, "data"));
                break;
            case "link":
                File.CreateSymbolicLink(Path.Combine(folder, "data"), Path.Combine(folder, "content.txt"));
                break;
            case "name":
                PutBadName(folder, "touch");
                break;
        }

        Assert.Null(await Task.Run(() => PluginFilesHash.Of(folder)).WaitAsync(TimeSpan.FromSeconds(10)));
    }

    private static void Break(MarketplaceHotel hotel, string fault)
    {
        switch (fault) {
            case "a key twice":
                hotel.WriteList("""{ "format": 1, "format": 1, "plugins": { "echo": {}, "keeper": {} } }""");
                break;
            case "no JSON":
                hotel.WriteList("{");
                break;
            case "gone":
                File.Delete(hotel.StartList);
                break;
        }
    }

    [Theory]
    [InlineData("a key twice")]
    [InlineData("no JSON")]
    [InlineData("gone")]
    public async Task AMarketplacePluginStaysOneWhenTheListIsBrokenAndItsMarkerIsGone(string fault)
    {
        await using var hotel = await new MarketplaceHotel().Install("echo").Install("keeper").Started();
        Break(hotel, fault);
        File.Delete(Path.Combine(hotel.Folder("echo"), ".managed"));

        await hotel.Run("reload");

        Assert.All(hotel.Harness.Manager.List(), plugin => Assert.Equal(PluginState.Rejected, plugin.State));
        Assert.Equal(2, hotel.Fake!.Children.Count);
        var start = await hotel.Do("echo", "77aa", "start", "echo", "77aa");
        Assert.Equal(("failed", 2), (start.Text("result"), hotel.Fake.Children.Count));

        hotel.PutFiles("echo");
        hotel.List("echo");
        Assert.Equal("done", (await hotel.Do("echo", "88bb", "start", "echo", "88bb")).Text("result"));
    }

    [Fact]
    public async Task ARestartAfterACrashIsRefusedWhenTheListIsBrokenAndTheMarkerIsGone()
    {
        await using var hotel = await new MarketplaceHotel(configure: options => options.FirstRestartDelayMs = 200).Install("echo").Started();
        Break(hotel, "a key twice");
        File.Delete(Path.Combine(hotel.Folder("echo"), ".managed"));

        hotel.Fake!.Current.Kill();

        await hotel.Harness.WaitFor("echo", PluginState.Rejected);
        Assert.Equal("The start list is broken.", hotel.Harness.Status("echo").Detail);
        Assert.Single(hotel.Fake.Children);
    }

    [Fact]
    public async Task AnUploadedPluginGoesOnWhenTheListIsBroken()
    {
        await using var hotel = new MarketplaceHotel().Install("keeper").Install("echo");
        hotel.Harness.Add("faulty");
        await hotel.Started();

        // The list names "echo" no more, so its folder without a marker is an upload.
        hotel.WriteList("""{ "format": 1, "plugins": {} }""");
        await hotel.Run("reload");
        File.Delete(Path.Combine(hotel.Folder("echo"), ".managed"));
        Break(hotel, "a key twice");
        await hotel.Run("reload");

        Assert.Equal([PluginState.Active, PluginState.Active, PluginState.Rejected], new[] { "echo", "faulty", "keeper" }.Select(id => hotel.Harness.Status(id).State));
    }
}

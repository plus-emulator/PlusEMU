using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace Plus.Plugins;

/// <summary>A pipe, a socket or a device stands where a plugin file was expected.</summary>
internal sealed class SpecialFileException(string path) : IOException($"{path} is a special file.");

/// <summary>What a folder of a marketplace plugin may hold.</summary>
internal static class PluginFolder
{
    private const int CurrentDirectory = -100;
    private const uint AskKind = 1;
    private const int AskOpenFile = 0x1000;
    private const int BytesOfAnswer = 256;
    private const int PlaceOfKind = 28;
    private const int KindBits = 0xF000;
    private const int Folder = 0x4000;
    private const int RealFile = 0x8000;
    private const int DoNotWait = 0x800;
    private const int CloseForNewProgram = 0x80000;
    private const int SetFileFlags = 4;
    private const int NoSuchFile = 2;
    private const int NoSuchFolder = 20;

    private static readonly UTF8Encoding Strict = new(false, throwOnInvalidBytes: true);

    /// <summary>Why the files of a folder cannot be used, or null. The search reads no file and does not follow a link.</summary>
    public static PluginReason? Problem(string folder)
    {
        if (!Directory.Exists(folder)) {
            return null;
        }

        foreach (var entry in new DirectoryInfo(folder).EnumerateFileSystemInfos("*", new EnumerationOptions { AttributesToSkip = 0, RecurseSubdirectories = true, IgnoreInaccessible = false })) {
            if (entry.LinkTarget != null) {
                return new(ReasonCode.HoldsLink, PluginStartRule.HoldsLink);
            }

            if (!IsText(entry)) {
                return new(ReasonCode.InvalidFileName, PluginStartRule.BadFileName);
            }

            if (IsSpecial(entry.FullName)) {
                return new(ReasonCode.SpecialFile, PluginStartRule.HoldsSpecialFile);
            }
        }

        return null;
    }

    /// <summary>
    /// True for a pipe, a socket or a device. Opening one can wait without end. A link counts as what it points to.
    /// A file that is there and does not say what it is counts too. Only Linux can say it, so everywhere else the answer is false.
    /// </summary>
    public static bool IsSpecial(string path)
    {
        if (!OperatingSystem.IsLinux()) {
            return false;
        }

        return KindOf(CurrentDirectory, path, 0) is not { } kind ? Marshal.GetLastPInvokeError() is not (NoSuchFile or NoSuchFolder) : kind is not (Folder or RealFile);
    }

    /// <summary>Opens a file to read it. A special file is refused, and the call never waits for one, also when it came after an earlier check.</summary>
    /// <exception cref="SpecialFileException">The file is a pipe, a socket or a device.</exception>
    public static FileStream Open(string path)
    {
        if (!OperatingSystem.IsLinux()) {
            return File.OpenRead(path);
        }

        if (IsSpecial(path)) {
            throw new SpecialFileException(path);
        }

        // The file can have been replaced since the line above. An open that does not wait gives a pipe back at once.
        var number = OpenFile(Encoding.UTF8.GetBytes(path + '\0'), DoNotWait | CloseForNewProgram);

        if (number < 0) {
            // It says in its own words why the file cannot be opened.
            return IsSpecial(path) ? throw new SpecialFileException(path) : File.OpenRead(path);
        }

        var handle = new SafeFileHandle(number, ownsHandle: true);

        if (KindOf(number, "", AskOpenFile) is var kind && kind != RealFile) {
            handle.Dispose();

            throw kind == Folder ? new UnauthorizedAccessException($"{path} is a folder.") : new SpecialFileException(path);
        }

        // A stream over a file that does not wait reads on from where it was and forgets where it was moved to.
        SetFlags(number, SetFileFlags, 0);

        return new(handle, FileAccess.Read);
    }

    /// <summary>Reads a whole file by the rules of <see cref="Open"/>.</summary>
    public static byte[] ReadAll(string path)
    {
        using var file = Open(path);
        using var content = new MemoryStream();
        file.CopyTo(content);

        return content.ToArray();
    }

    /// <summary>Copies a file by the rules of <see cref="Open"/>. The copy keeps who may read, change and run the file.</summary>
    public static void Copy(string source, string destination)
    {
        using var from = Open(source);
        using var to = File.Create(destination);
        from.CopyTo(to);

        if (!OperatingSystem.IsWindows()) {
            File.SetUnixFileMode(to.SafeFileHandle, File.GetUnixFileMode(from.SafeFileHandle));
        }
    }

    /// <summary>Deletes a folder with everything in it. A link is removed and not followed. A folder that the plugin closed for reading is opened first.</summary>
    public static void Delete(string path)
    {
        var folder = new DirectoryInfo(path);

        if (folder.LinkTarget != null) {
            folder.Delete();
        }
        else if (folder.Exists) {
            Unlock(folder);
            folder.Delete(recursive: true);
        }
    }

    private static void Unlock(DirectoryInfo folder)
    {
        if (!OperatingSystem.IsWindows()) {
            folder.UnixFileMode |= UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
        }

        foreach (var inner in folder.EnumerateDirectories("*", new EnumerationOptions { AttributesToSkip = 0, IgnoreInaccessible = false }).Where(inner => inner.LinkTarget == null)) {
            Unlock(inner);
        }
    }

    /// <summary>Null when the question failed. An old system does not know the question, and there every file counts as a real one.</summary>
    private static int? KindOf(int directory, string path, int flags)
    {
        var answer = new byte[BytesOfAnswer];

        try {
            return FileStatus(directory, Encoding.UTF8.GetBytes(path + '\0'), flags, AskKind, answer) == 0 ? BitConverter.ToUInt16(answer, PlaceOfKind) & KindBits : null;
        }
        catch (EntryPointNotFoundException) {
            return RealFile;
        }
    }

    /// <summary>A name that is no text is read with a sign for the unknown letter, and nothing has that name then.</summary>
    private static bool IsText(FileSystemInfo entry)
    {
        try {
            Strict.GetByteCount(entry.Name);
        }
        catch (EncoderFallbackException) {
            return false;
        }

        return !entry.Name.Contains('\uFFFD') || Path.Exists(entry.FullName);
    }

    [DllImport("libc", EntryPoint = "open", SetLastError = true)]
    private static extern int OpenFile(byte[] path, int flags);

    [DllImport("libc", EntryPoint = "fcntl")]
    private static extern int SetFlags(int file, int command, int flags);

    [DllImport("libc", EntryPoint = "statx", SetLastError = true)]
    private static extern int FileStatus(int directory, byte[] path, int flags, uint asked, byte[] answer);
}

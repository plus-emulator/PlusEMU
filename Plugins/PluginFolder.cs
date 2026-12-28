using System.Runtime.InteropServices;
using System.Text;

namespace Plus.Plugins;

/// <summary>What a folder of a marketplace plugin may hold.</summary>
internal static class PluginFolder
{
    private const int CurrentDirectory = -100;
    private const uint AskKind = 1;
    private const int BytesOfAnswer = 256;
    private const int PlaceOfKind = 28;
    private const int KindBits = 0xF000;
    private const int Folder = 0x4000;
    private const int RealFile = 0x8000;

    private static readonly UTF8Encoding Strict = new(false, throwOnInvalidBytes: true);

    /// <summary>Why the files of a folder cannot be used, or null. The search reads no file and does not follow a link.</summary>
    public static string? Problem(string folder)
    {
        if (!Directory.Exists(folder)) {
            return null;
        }

        foreach (var entry in new DirectoryInfo(folder).EnumerateFileSystemInfos("*", new EnumerationOptions { AttributesToSkip = 0, RecurseSubdirectories = true, IgnoreInaccessible = false })) {
            if (entry.LinkTarget != null) {
                return PluginStartRule.HoldsLink;
            }

            if (!IsText(entry)) {
                return PluginStartRule.BadFileName;
            }

            if (IsSpecial(entry.FullName)) {
                return PluginStartRule.HoldsSpecialFile;
            }
        }

        return null;
    }

    /// <summary>
    /// True for a pipe, a socket or a device. Opening one can wait without end. A link counts as what it points to.
    /// Only Linux can say it, so everywhere else the answer is false.
    /// </summary>
    public static bool IsSpecial(string path)
    {
        if (!OperatingSystem.IsLinux()) {
            return false;
        }

        var answer = new byte[BytesOfAnswer];

        try {
            return FileStatus(CurrentDirectory, Encoding.UTF8.GetBytes(path + '\0'), 0, AskKind, answer) == 0 && (BitConverter.ToUInt16(answer, PlaceOfKind) & KindBits) is not (Folder or RealFile);
        }
        catch (EntryPointNotFoundException) {
            return false;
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

    [DllImport("libc", EntryPoint = "statx")]
    private static extern int FileStatus(int directory, byte[] path, int flags, uint asked, byte[] answer);
}

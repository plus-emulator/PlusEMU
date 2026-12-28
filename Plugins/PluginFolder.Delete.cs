using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace Plus.Plugins;

internal static partial class PluginFolder
{
    private const int RemoveFolder = 0x200;
    private const int IsFolder = 21;
    private const uint OwnerDoesAll = 0x1C0;
    private const int PlaceOfName = 19;

    /// <summary>Opens a folder and follows no link. ARM and PowerPC have other numbers for this than the other processors.</summary>
    private static readonly int OpenFolder = RuntimeInformation.ProcessArchitecture is Architecture.Arm64 or Architecture.Ppc64le ? 0x4000 | 0x8000 | CloseForNewProgram : 0x10000 | 0x20000 | CloseForNewProgram;

    /// <summary>
    /// Deletes a folder with everything in it. A link is removed and not followed. A folder that the plugin closed for reading is opened first.
    /// On Linux the names are taken as they are, so a name that is no text and a path that is too long go too.
    /// </summary>
    /// <param name="removed">Called each time something in the folder is gone.</param>
    /// <exception cref="IOException">Something in the folder cannot be deleted. The rest is gone.</exception>
    public static void Delete(string path, Action? removed = null)
    {
        var folder = new DirectoryInfo(path);

        if (folder.LinkTarget != null) {
            folder.Delete();
        }
        else if (folder.Exists) {
            if (OperatingSystem.IsLinux() && Environment.Is64BitProcess) {
                folder.UnixFileMode |= UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;

                var name = Encoding.UTF8.GetBytes(path + '\0');

                using (var opened = Opened(OpenFile(name, OpenFolder), name)) {
                    Empty(opened, removed);
                }

                folder.Delete();
            }
            else {
                Unlock(folder);
                folder.Delete(recursive: true);
                removed?.Invoke();
            }
        }
    }

    private static void Unlock(DirectoryInfo folder)
    {
        var all = new EnumerationOptions { AttributesToSkip = 0, IgnoreInaccessible = false };

        if (!OperatingSystem.IsWindows()) {
            folder.UnixFileMode |= UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
        }
        else {
            foreach (var entry in folder.EnumerateFileSystemInfos("*", all).Where(entry => entry.Attributes.HasFlag(FileAttributes.ReadOnly))) {
                entry.Attributes &= ~FileAttributes.ReadOnly;
            }
        }

        foreach (var inner in folder.EnumerateDirectories("*", all).Where(inner => inner.LinkTarget == null)) {
            Unlock(inner);
        }
    }

    private static void Empty(SafeFileHandle folder, Action? removed)
    {
        while (NamesIn(folder) is { Count: > 0 } names) {
            var gone = 0;
            IOException? problem = null;

            foreach (var name in names) {
                try {
                    Remove(folder, name);
                }
                catch (IOException e) {
                    problem ??= e;

                    continue;
                }

                gone++;
                removed?.Invoke();
            }

            if (gone == 0) {
                throw problem!;
            }
        }
    }

    /// <summary>Removes a file or a folder. The folders inside it move up first, so the depth of a folder does not matter.</summary>
    private static void Remove(SafeFileHandle top, byte[] name)
    {
        if (Unlink(top, name, 0) == 0) {
            return;
        }

        if (Marshal.GetLastPInvokeError() != IsFolder) {
            throw NotRemoved(name);
        }

        ChangeRights(top, name, OwnerDoesAll, 0);
        IOException? problem = null;

        using (var folder = Opened(OpenAt(top, name, OpenFolder), name)) {
            foreach (var inner in NamesIn(folder)) {
                if (Unlink(folder, inner, 0) == 0) {
                    continue;
                }

                if (Marshal.GetLastPInvokeError() == IsFolder) {
                    ChangeRights(folder, inner, OwnerDoesAll, 0);

                    if (Rename(folder, inner, top, Encoding.ASCII.GetBytes(Guid.NewGuid().ToString("N") + '\0')) == 0) {
                        continue;
                    }
                }

                problem ??= NotRemoved(inner);
            }
        }

        if (problem != null) {
            throw problem;
        }

        if (Unlink(top, name, RemoveFolder) != 0) {
            throw NotRemoved(name);
        }
    }

    private static SafeFileHandle Opened(int number, byte[] name) => number >= 0 ? new(number, ownsHandle: true) : throw NotRemoved(name);

    /// <summary>The names in a folder as the disk has them, each with a zero at its end.</summary>
    private static List<byte[]> NamesIn(SafeFileHandle folder)
    {
        var names = new List<byte[]>();
        var self = ".\0"u8.ToArray();
        using var opened = Opened(OpenAt(folder, self, OpenFolder), self);
        var list = OpenList(opened);

        if (list == IntPtr.Zero) {
            throw NotRemoved(self);
        }

        // The list closes the folder now.
        opened.SetHandleAsInvalid();

        try {
            while (ReadList(list) is var entry && entry != IntPtr.Zero) {
                var length = 0;

                while (Marshal.ReadByte(entry, PlaceOfName + length) != 0) {
                    length++;
                }

                var name = new byte[length + 1];
                Marshal.Copy(entry + PlaceOfName, name, 0, length);

                if (!name.AsSpan().SequenceEqual(self) && !name.AsSpan().SequenceEqual("..\0"u8)) {
                    names.Add(name);
                }
            }

            return Marshal.GetLastPInvokeError() == 0 ? names : throw NotRemoved(self);
        }
        finally {
            CloseList(list);
        }
    }

    private static IOException NotRemoved(byte[] name)
    {
        var error = Marshal.GetLastPInvokeError();

        return new($"'{Encoding.UTF8.GetString(name.AsSpan(0, name.Length - 1))}' cannot be deleted: {Marshal.GetPInvokeErrorMessage(error)}", error);
    }

    [DllImport("libc", EntryPoint = "openat", SetLastError = true)]
    private static extern int OpenAt(SafeFileHandle folder, byte[] name, int flags);

    [DllImport("libc", EntryPoint = "unlinkat", SetLastError = true)]
    private static extern int Unlink(SafeFileHandle folder, byte[] name, int flags);

    [DllImport("libc", EntryPoint = "fchmodat", SetLastError = true)]
    private static extern int ChangeRights(SafeFileHandle folder, byte[] name, uint rights, int flags);

    [DllImport("libc", EntryPoint = "renameat", SetLastError = true)]
    private static extern int Rename(SafeFileHandle folder, byte[] name, SafeFileHandle newFolder, byte[] newName);

    [DllImport("libc", EntryPoint = "fdopendir", SetLastError = true)]
    private static extern IntPtr OpenList(SafeFileHandle folder);

    [DllImport("libc", EntryPoint = "readdir", SetLastError = true)]
    private static extern IntPtr ReadList(IntPtr list);

    [DllImport("libc", EntryPoint = "closedir")]
    private static extern int CloseList(IntPtr list);
}

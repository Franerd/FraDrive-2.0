using Microsoft.Win32;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

[SupportedOSPlatform("windows")]
sealed class DriveIcon : IDisposable
{
    readonly string Key;
    readonly string icon = Path.Combine(AppContext.BaseDirectory, "FraDrive.ico");
    bool owned;

    [DllImport("shell32.dll", EntryPoint = "SHChangeNotify", ExactSpelling = true, CharSet = CharSet.Unicode)]
    static extern void NotifyPath(int change, uint flags, string path, IntPtr other);

    [DllImport("shell32.dll", ExactSpelling = true)]
    static extern int SHGetSpecialFolderLocation(IntPtr owner, int folder, out IntPtr pidl);

    [DllImport("shell32.dll", EntryPoint = "SHChangeNotify", ExactSpelling = true)]
    static extern void NotifyFolder(int change, uint flags, IntPtr pidl, IntPtr other);

    // Refresh Explorer views by PIDL. A removed path may no longer resolve in Explorer.
    internal static void RefreshViews()
    {
        RefreshFolder(0x11); // This PC
        RefreshFolder(0x12); // Network
    }

    static void RefreshFolder(int folder)
    {
        if (SHGetSpecialFolderLocation(IntPtr.Zero, folder, out var pidl) != 0 || pidl == IntPtr.Zero) return;
        try { NotifyFolder(0x1000, 0x2000, pidl, IntPtr.Zero); } // UPDATEDIR, IDLIST | FLUSHNOWAIT
        finally { Marshal.FreeCoTaskMem(pidl); }
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Volume
    {
        public uint Size, DeviceType, Reserved, UnitMask;
        public ushort Flags;
    }

    [DllImport("user32.dll")]
    static extern IntPtr GetShellWindow();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr SendMessageTimeout(IntPtr window, uint message, IntPtr change,
        ref Volume volume, uint flags, uint timeout, out IntPtr result);

    // Notify only the desktop shell, after WinFsp has released the network letter.
    static void NotifyDesktop(char letter)
    {
        var shell = GetShellWindow();
        if (shell == IntPtr.Zero || Environment.GetLogicalDrives().Contains(letter + @":\")) return;
        var volume = new Volume { Size = (uint)Marshal.SizeOf<Volume>(), DeviceType = 2,
            UnitMask = 1u << (letter - 'A'), Flags = 2 }; // DBT_DEVTYP_VOLUME, DBTF_NET
        SendMessageTimeout(shell, 0x219, new IntPtr(0x8004), ref volume, 2, 500, out _);
    }
    public static bool NotifyRemoved(string root)
    {
        if (root.Length != 3 || root[0] is < 'D' or > 'Z' || root[1] != ':' || root[2] != '\\')
            return false;
        if (Environment.GetLogicalDrives().Contains(root, StringComparer.OrdinalIgnoreCase)) return false;
        NotifyDesktop(root[0]);
        // SHCNE_DRIVEREMOVED, SHCNF_PATHW | SHCNF_FLUSH
        NotifyPath(0x80, 0x1005, root, IntPtr.Zero);
        RefreshViews();
        return true;
    }

    public DriveIcon(char letter='G')
    {
        if(letter<'D'||letter>'Z')throw new ArgumentOutOfRangeException(nameof(letter));
        Key=$@"Software\Classes\Applications\Explorer.exe\Drives\{letter}\DefaultIcon";
        if (!File.Exists(icon)) return;
        using var existing = Registry.CurrentUser.OpenSubKey(Key);
        if (existing != null) return;
        using var value = Registry.CurrentUser.CreateSubKey(Key);
        value.SetValue("", icon + ",0");
        owned = true;
        NotifyPath(0x2000, 0x2005, letter + @":\", IntPtr.Zero); // SHCNE_UPDATEITEM
    }
    public void Dispose()
    {
        if (!owned) return;
        using var value = Registry.CurrentUser.OpenSubKey(Key, true);
        if (value?.GetValue("") as string != icon + ",0") return;
        value.DeleteValue("", false);
        if (value.ValueCount == 0 && value.SubKeyCount == 0) Registry.CurrentUser.DeleteSubKey(Key, false);
    }
}

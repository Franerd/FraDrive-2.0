global using System.IO;
using System.Windows;
using System.Threading;
using System.Globalization;

namespace FraDrive;

internal static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        CultureInfo.CurrentCulture = new CultureInfo("pt-BR");
        var folder = AppContext.BaseDirectory;
        if (args is ["--update-check"])
        {
            try
            {
                foreach (var name in EngineLease.Hashes.Keys) EngineLease.Check(name);
                foreach (var file in new[] { "FraDrive.ico", "GoogleLab.dll" })
                    if (!File.Exists(Path.Combine(folder,file))) return 3;
                using var icon = new System.Drawing.Icon(Path.Combine(folder,"FraDrive.ico"));
                return 0;
            }
            catch { return 3; }
        }
        if (File.Exists(Path.Combine(folder,".trial"))) return 4;
        using var mutex = new Mutex(true, @"Local\FraDrive.Desktop.v2", out var first);
        if (args is ["--startup"] && (!first || !Reconnect.Any)) return 0;
        if (!first) { MessageBox.Show("Abra o FraDrive pelo ícone na bandeja do Windows.", "FraDrive"); return 2; }
        EngineLease.Sweep();
        if (args is ["--check-engines"])
        {
            try
            {
                foreach (var name in EngineLease.Hashes.Keys)
                {
                    using var firstLease = EngineLease.Open(name);
                    using var shared = EngineLease.Open(name);
                    if (shared.FileName != firstLease.FileName) return 5;
                    using var child = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(
                        shared.FileName,"mount --help") { UseShellExecute=false, CreateNoWindow=true })!;
                    if (!child.WaitForExit(15000)) { child.Kill(); return 5; }
                    if (child.ExitCode != 0) return 5;
                }
                return 0;
            }
            catch { return 5; }
        }
        // Read existing profiles in parallel with WPF. Migration and writes stay on the UI thread.
        var catalog = args.Length == 0 || args is ["--startup"]
            ? Task.Run(() => UnitStore.HasCatalog ? UnitStore.Load() : null)
            : null;
        var app = new Application();
        return args is ["--mega"] ? app.Run(new MegaWindow()) : app.Run(new Dashboard(args, catalog));
    }
}

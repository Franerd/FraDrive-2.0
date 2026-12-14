using System.Diagnostics;
using Forms = System.Windows.Forms;
namespace FraDrive;

public partial class Dashboard
{
    static readonly string updateOptOut = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "FraDrive2","updates.disabled");

    void AddUpdateChoice(Forms.ContextMenuStrip menu)
    {
        var item = new Forms.ToolStripMenuItem("Atualizar automaticamente ao sair")
        { Checked = !File.Exists(updateOptOut), CheckOnClick = true };
        item.Click += (_,_) =>
        {
            try
            {
                if (item.Checked) File.Delete(updateOptOut);
                else
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(updateOptOut)!);
                    using var marker = File.Open(updateOptOut,FileMode.OpenOrCreate,FileAccess.Write);
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                item.Checked = !File.Exists(updateOptOut);
                System.Windows.MessageBox.Show("Não foi possível salvar a preferência de atualização.","FraDrive");
            }
        };
        menu.Items.Add(item);
    }

    void ScheduleUpdate()
    {
        if(!standard || readOnlyCatalog || File.Exists(updateOptOut)) return;
        try
        {
            var current = new DirectoryInfo(AppContext.BaseDirectory);
            if(!current.Name.Equals("current",StringComparison.OrdinalIgnoreCase) ||
                !File.Exists(Path.Combine(current.FullName,"version.txt")) || current.Parent is not {} root) return;
            var exe = Path.Combine(root.FullName,"FraDriveUpdate.exe");
            if(File.Exists(exe))
                Process.Start(new ProcessStartInfo(exe,"--auto")
                {UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=root.FullName})?.Dispose();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or InvalidOperationException)
        { /* A failed check must never prevent exit. */ }
    }
}

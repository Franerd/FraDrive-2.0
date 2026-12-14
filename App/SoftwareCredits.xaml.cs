using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Navigation;

namespace FraDrive;

public partial class SoftwareCredits : UserControl
{
    public SoftwareCredits() => InitializeComponent();

    private void Visit(object sender, RequestNavigateEventArgs e)
    {
        e.Handled = true;
        if (!e.Uri.IsAbsoluteUri || e.Uri.Scheme != Uri.UriSchemeHttps || e.Uri.Host != "github.com")
            return;

        try
        {
            Process.Start(new ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            MessageBox.Show(Window.GetWindow(this), "Abra este endereço no navegador:\n" + e.Uri.AbsoluteUri,
                "FraDrive", MessageBoxButton.OK, MessageBoxImage.Information);
        }
    }
}

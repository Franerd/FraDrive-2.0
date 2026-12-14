using System.Windows;
namespace FraDrive;

public partial class MegaWindow : Window
{
    readonly Trial trial = new();
    bool busy, finished;
    public MegaWindow()
    {
        InitializeComponent();

        Letter.Items.Add("N:");
        Letter.SelectedIndex = 0;
        Closing += (_, e) => e.Cancel = busy;
    }

    async void Switch(object sender, RoutedEventArgs e)
    {
        if (busy) return;
        busy = true;
        bool read = trial.Created;
        Toggle.IsEnabled = Inputs.IsEnabled = false;
        Hint.Text = "Verificando a pasta de teste. Aguarde.";
        try
        {
            bool ok = await trial.Run(null, engine =>
            {
                var task = engine.StartMega(Email.Text.Trim(), Password.Password, Otp.Password, 'N');
                Password.Clear();
                Otp.Clear();
                return task;
            });
            finished = read;
            Hint.Text = !read ? "Primeira sessão encerrada. Monte novamente com a mesma conta para verificar e limpar."
                : ok ? "Nome e conteúdo confirmados. Pasta removida." : "O nome antigo voltou. Pasta removida.";
        }
        catch (Exception ex)
        {
            Trial.Log(ex.GetType().Name);
            Hint.Text = ex is MegaLoginException ? ex.Message : "Teste interrompido. Mantenha a janela aberta para diagnóstico.";
        }
        finally
        {
            Password.Clear();
            Otp.Clear();
            busy = false;
            Toggle.IsEnabled = Inputs.IsEnabled = !finished;
        }
    }
}
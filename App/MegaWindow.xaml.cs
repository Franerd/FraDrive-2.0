using System.Windows;
using System.Diagnostics;
using System.Windows.Threading;

namespace FraDrive;

public partial class MegaWindow : Window
{
    MountEngine? engine;
    internal MountEngine? CurrentEngine => engine;
    bool busy, polling;
    internal string? Volume => engine?.Alive == true ? engine.Root[..2] : null;
    internal string? SelectedLetter => Volume ?? Letter.SelectedItem as string;
    internal string? Capacity { get; private set; }
    internal double UsagePercent { get; private set; }
    internal void OpenDrive() => Explore(this,new RoutedEventArgs());
    internal void Disconnect()
    {
        if (engine == null || busy) return;
        Show();
        Activate();
        Switch(this,new RoutedEventArgs());
    }
    async Task ReadCapacity(MountEngine current)
    {
        try
        {
            var (total, free) = await Task.Run(() =>
            {
                var drive = new DriveInfo(current.Root);
                return (drive.TotalSize, drive.AvailableFreeSpace);
            }).WaitAsync(TimeSpan.FromSeconds(8));
            if (current != engine || total <= 0) return;
            UsagePercent = Math.Clamp(100d * (total - free) / total, 0, 100);
            Capacity = $"Capacidade: {(total - free) / 1073741824d:F1} / {total / 1073741824d:F1} GiB";
            Changed?.Invoke();
        }
        catch (Exception ex) when (ex is TimeoutException or IOException or UnauthorizedAccessException) { }
    }
    internal bool Writable => engine?.Writable == true;
    internal double Speed { get; private set; }
    internal int Uploads { get; private set; }
    internal bool Active => busy || engine != null;
    internal event Action? Changed;
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(2) };

    readonly ProviderCard? card;
    internal MegaWindow(ProviderCard target):this()
    {
        card=target;Owner=target.Host;Title=target.Profile.Name;
        Email.Text=target.Profile.User;
        Email.IsReadOnly=!string.IsNullOrWhiteSpace(target.Profile.User);
        Hint.Text=Email.IsReadOnly
            ? "E-mail vinculado a esta unidade. Para usar outra conta, adicione outra unidade MEGA."
            : "A primeira montagem salva o e-mail no perfil protegido do Windows. O motor MEGA usa a senha e o código apenas nesta sessão.";
        Mode.SelectedIndex=target.Profile.Write?1:0; RememberSession.IsEnabled=true; RememberSession.IsChecked=MegaSessionStore.Exists(target.Profile.Id); if(RememberSession.IsChecked==true)Hint.Text="Sessão protegida disponível. Deixe senha e 2FA vazios para reutilizar.";
        Letters();
    }
    public MegaWindow()
    {
        InitializeComponent(); RememberSession.IsEnabled=false;
        Icon = new System.Windows.Media.Imaging.BitmapImage(new Uri(Path.Combine(AppContext.BaseDirectory, "FraDrive.ico")));
        Letters();
        Loaded += (_, _) => Email.Focus();
        Closing += (_, e) =>
        {
            if (busy || engine != null)
            {
                e.Cancel = true;
                Hint.Text = busy ? "Aguarde a operação terminar." : "Desmonte a unidade antes de fechar.";
            }
        };
        timer.Tick += async (_, _) =>
        {
            if (!busy && engine is { Alive: false })
            {
                Reset();
                Hint.Text = "A sessão foi encerrada. Confira a conexão antes de tentar novamente.";
                Changed?.Invoke();
            }
            if (busy || polling || engine is not { Alive:true } current) return;
            polling = true;
            try
            {
                var activity = await current.Stats();
                var pending = await current.Pending();
                if (current != engine || busy) return;
                Speed = activity.Count > 0 ? activity.Speed : 0;
                Uploads = pending.Count;
                var status = pending.Errors > 0 ? $"Falhas na fila: {pending.Errors}" :
                    pending.Count > 0 ? $"Enviando · {pending.File}" : activity.Count > 0 ? activity.Name : "Sem transferências pendentes";
                Hint.Text = $"MEGA {Volume} · {(Writable ? "Leitura e escrita" : "Somente leitura")}\n{status}";
            }
            catch { if (engine == current && !busy) Hint.Text = "Aguardando resposta do motor…"; }
            finally { polling = false; }
        };
    }

    void Letters()
    {
        var occupiedDrives = Environment.GetLogicalDrives();
        var free = Enumerable.Range('D', 23).Select(i => (char)i + ":")
            .Where(s => !occupiedDrives.Contains(s + "\\")).ToArray();
        if(card!=null)free=free.Where(d=>card.Host.CanUse(card,d[0])).ToArray();
        Letter.ItemsSource = free;
        Letter.SelectedItem = card!=null && free.Contains(card.Preferred)?card.Preferred:free.Contains("M:") ? "M:" : free.Contains("N:") ? "N:" : free.FirstOrDefault();
        Toggle.IsEnabled = free.Length != 0;
    }

    void Reset()
    {
        Capacity = null;
        UsagePercent = 0;
        Speed = Uploads = 0;
        timer.Stop();
        engine?.Dispose();
        engine = null;
        Inputs.Visibility = Visibility.Visible;
        Letters();
    }

    async void Switch(object sender, RoutedEventArgs e)
    {
        if (busy || Letter.SelectedItem is not string letter) return;
        busy = true;
        Toggle.IsEnabled = Open.IsEnabled = Inputs.IsEnabled = false;
        try
        {
            if (engine != null)
            {
                await engine.Stop(text => MessageBox.Show(this, text, "FraDrive • MEGA", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes);
                Reset();
                Hint.Text = "Unidade desmontada. A sessão local terminou.";
                return;
            }
            var email = Email.Text.Trim();
            if (!Core.MegaSettings.MatchesProfile(card?.Profile.User,email))
            {
                Hint.Text = "E-mail diferente do perfil. Adicione outra unidade MEGA.";
                return;
            }
            Hint.Text = "Conectando ao MEGA…";
            var candidate = new MountEngine();
            try
            {
                var saved=card!=null && RememberSession.IsChecked==true && Password.Password.Length==0 ? MegaSessionStore.Read(card.Profile.Id,email) : null;
                var login = saved!=null ? candidate.StartMegaSession(saved,letter[0],Mode.SelectedIndex==1) : candidate.StartMega(email, Password.Password, Otp.Password, letter[0], Mode.SelectedIndex == 1);
                Password.Clear();
                Otp.Clear();
                await login;
            }
            catch { candidate.Dispose(); throw; }
            if(card!=null)
            {
                card.Profile=card.Profile with {User=email};
                var saved=card.RememberMega(candidate,RememberSession.IsChecked==true); card.Attached(candidate,letter); if(!saved)MessageBox.Show(this,"Sessão montada, mas não foi possível guardar o acesso no Windows."); busy=false;DialogResult=true;return;
            }
            engine = candidate;
            _ = ReadCapacity(candidate);
            timer.Start();
            Inputs.Visibility = Visibility.Collapsed;
            Hint.Text = $"MEGA montado em {letter} · {(Writable ? "Leitura e escrita" : "Somente leitura")}.";
            Explore(this, e);
        }
        catch (Exception ex)
        {
            Hint.Text = ex switch
            {
                OperationCanceledException => "Desmontagem cancelada.",
                MegaLoginException login => login.Message,
                TimeoutException => "O MEGA demorou para responder. Aguarde antes de tentar novamente.",
                ArgumentException => "Confira e-mail, senha e o código de seis dígitos, se ativado.",
                FileNotFoundException or InvalidDataException => "Confira a instalação do motor protegido do MEGA.",
                InvalidOperationException when engine != null => "Há leituras em andamento. Tente desmontar quando terminarem.",
                _ when engine != null => "Não foi possível confirmar a desmontagem. Confira a unidade.",
                _ => "A conexão falhou. Confira e-mail, senha e código de dois fatores. Se persistir, verifique a rede e o WinFsp."
            };
            if (engine == null) Letters();
        }
        finally
        {
            Password.Clear();
            Otp.Clear();
            busy = false;
            Inputs.IsEnabled = engine == null;
            if (engine == null) Password.Focus();
            Toggle.IsEnabled = engine != null || Letter.SelectedItem != null;
            Toggle.Content = engine == null ? "_Montar" : "_Desmontar";
            Open.IsEnabled = engine?.Alive == true;
            Changed?.Invoke();
        }
    }

    void Explore(object sender, RoutedEventArgs e)
    {
        if (engine is not { Alive: true }) return;
        try { Process.Start("explorer.exe", engine.Root); }
        catch { Hint.Text = "Abra Este Computador para acessar " + engine.Root; }
    }
}
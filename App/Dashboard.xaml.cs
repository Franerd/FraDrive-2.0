using System.Diagnostics;
using FraDrive.Core;
using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace FraDrive;

public partial class Dashboard : Window
{
    DriveAccount account;
    readonly bool second;
    Forms.NotifyIcon? notification;
    Forms.NotifyIcon tray => notification ??= CreateTray();
    void EnsureTray() => _ = tray;
    void OnFirstRender(object? sender, EventArgs args)
    {
        ContentRendered -= OnFirstRender;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
        {
            if (IsLoaded && !exit) EnsureTray();
        }));
    }
    void DisposeTray()
    {
        if (notification == null) return;
        notification.Visible = false;
        notification.ContextMenuStrip?.Dispose();
        notification.Icon?.Dispose();
        notification.Dispose();
    }
    Forms.NotifyIcon CreateTray()
    {
        var icon = Path.Combine(AppContext.BaseDirectory, "FraDrive.ico");
        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("Abrir FraDrive", null, (_, _) => Restore());
        menu.Items.Add("Abrir no Explorer", null, (_, _) => {if(!standard)Explore(this,new RoutedEventArgs());else if(extras.FirstOrDefault(c=>c.Mounted) is {} active)active.OpenFolder(this,new RoutedEventArgs());else Restore();});
        menu.Items.Add("Desativar reconexão e esquecer acessos WebDAV/S3",null,(_,_) =>
        {
            foreach (var item in extras) item.Forget();
        });
        if (standard) AddUpdateChoice(menu);
        menu.Items.Add("Sair", null, (_, _) => Quit());
        var result = new Forms.NotifyIcon { Icon = new System.Drawing.Icon(icon), Text = "FraDrive 2.0", Visible = true, ContextMenuStrip = menu };
        result.DoubleClick += (_, _) => Restore();
        return result;
    }
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(2) };
    readonly List<Folder> path = [new("root", "Meu Drive")];
    readonly int[] speeds = [0, 1, 2, 5, 10, 25, 50, 100], buffers = [0, 4, 8, 16, 32, 64];
    MountEngine? engine;
    bool busy, online, loading, polling, exit;
    string Route => string.Join("  /  ", path.Select(p => p.Name));
    public Dashboard(string[] args) : this(args, null) { }
    internal Dashboard(string[] args, Task<List<UnitProfile>?>? catalog)
    {
        standard=args is not (["--second"] or ["--authorize-second"] or ["--qa"] or ["--pair-qa"] or ["--mount-google"]);
        second = args is ["--second"] or ["--authorize-second"];
        account = new DriveAccount(second);
        InitializeComponent();
        SetupPanel(catalog);
        if (second) { Title += " • Google 2"; Second.Visibility = Visibility.Collapsed; }
        Activated += (_, _) => { if ((!standard || googleTarget != null) && !busy && engine == null && IsLoaded) Letters(); };
        var icon = Path.Combine(AppContext.BaseDirectory, "FraDrive.ico");
        Icon = Logo.Source = new BitmapImage(new Uri(icon));
        // A hidden startup or an immediate close must always leave a working tray icon.
        if (args.Length != 0) EnsureTray();
        else ContentRendered += OnFirstRender;
        Closing += (_, e) => { if (!exit) { e.Cancel = true; EnsureTray(); Hide(); } };
        Closed += (_, _) => { DisposeTray(); account.Dispose(); };
        timer.Tick += async (_, _) => await RefreshActivity();
        Bandwidth.ItemsSource = speeds.Select(n => n == 0 ? "Sem limite" : $"{n} MiB/s");
        Buffer.ItemsSource = buffers.Select(n => n == 0 ? "Desativado" : $"{n} MiB");
        Buffer.SelectedIndex = 3; Bandwidth.SelectedIndex = 0;
        if (!standard) Letters();
        Loaded += async (_, _) =>
        {
            if (args is ["--startup"] && !readOnlyCatalog) Hide();
            if (args.Length == 0 || args is ["--startup"])
                {
                    foreach (var card in extras) card.Resume();
                    if (standard && !readOnlyCatalog) await RestoreSession();
                }
            if(standard)return;
            await Execute(() => ConnectAccount(args is ["--authorize-second"]));
            if (args is ["--pair-qa"]) await PairTest();
            else if (args is ["--qa"]) await Check();
            else if (args is ["--mount-google"] && online && Letter.SelectedItem as string == "G:") await Execute(Mount);
        };
    }
    readonly DispatcherTimer display = new() { Interval = TimeSpan.FromSeconds(2) };
    readonly double[] samples = new double[15];
    readonly List<string> notes = new();
    double googleSpeed;
    int googleUploads;
    void GoogleConnections(object sender, RoutedEventArgs e)
    {
        const string url = "https://myaccount.google.com/connections";
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        { MessageBox.Show(this, "Abra no navegador " + url); }
    }
    void GoogleModeChanged(object sender,SelectionChangedEventArgs e)
    {
        if (WriteInfo == null) return;
        var write = GoogleMode.SelectedIndex==1;
        ReadInfo.Visibility = write ? Visibility.Collapsed : Visibility.Visible;
        WriteInfo.Visibility = write ? Visibility.Visible : Visibility.Collapsed;
        Folders.IsEnabled = !write;
        FolderLabel.Content = write ? "Raiz · Meu Drive" : "Pasta do Google Drive";
        Folders.Visibility = Up.Visibility = write ? Visibility.Collapsed : Visibility.Visible;
        if(standard && googleTarget!=null && IsLoaded)State();
    }
    string last = "";
    Button? filter;
    MegaWindow? Mega => standard ? null : Application.Current.Windows.OfType<MegaWindow>().FirstOrDefault();

    readonly List<ProviderCard> extras = new();
    void SetupPanel(Task<List<UnitProfile>?>? catalog)
    {
        if (!standard)
        {
            DrivePalette.Apply(GoogleCard,GoogleLetter,GooglePercent,Usage,GoogleCategory,"drive");
            DrivePalette.Apply(MegaCard,MegaLetter,MegaPercent,MegaUsage,MegaCategory,"mega");
        }
        var flow = (Brush)FindResource("Flow");
        var idle = new SolidColorBrush(Color.FromRgb(63,99,139));
        idle.Freeze();
        for(int i=0;i<samples.Length;i++)
            Bars.Children.Add(new Border { Height=2,Margin=new Thickness(2,0,2,0),
                CornerRadius=new CornerRadius(3),VerticalAlignment=VerticalAlignment.Bottom,Background=idle });
        if(standard)
        {
            Cards.Children.Remove(GoogleCard);Cards.Children.Remove(MegaCard);
            Second.Visibility=Visibility.Collapsed;
            LoadUnits(catalog);
        }
        filter = All;
        GoogleTitle.Text = second ? "Google Drive 2" : "Google Drive";
        SizeChanged += (_, _) => ArrangeCards();
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == System.Windows.Input.Key.Escape && Overlay.IsVisible)
            {
                Dismiss(this, new RoutedEventArgs());
                if(standard)AddUnit.Focus();else GoogleGear.Focus();
                e.Handled = true;
            }
        };
        Letter.SelectionChanged += (_, _) => {if(googleTarget!=null) State();else UpdatePanel();};
        display.Tick += (_, _) =>
        {
            UpdatePanel();
            var mega = Mega;
            if (!quitting) foreach (var item in extras) _ = item.Poll();
            var speed = extras.Sum(item => item.Speed) + (engine?.Alive == true ? googleSpeed : 0) + (mega?.Speed ?? 0);
            HeaderFlow.Text = "↕  " + Size((long)speed) + "/s";
            Speed.Text = Size((long)speed) + "/s";
            Uploads.Text = (googleUploads + extras.Sum(c=>c.Uploads) + (mega?.Uploads ?? 0)).ToString();
            Array.Copy(samples, 1, samples, 0, samples.Length - 1);
            samples[^1] = speed;
            var peak = Math.Max(1, samples.Max());
            for(int i=0;i<samples.Length;i++)
            {
                var bar=(Border)Bars.Children[i];
                bar.Height=2+Math.Max(0,Bars.Height-4)*samples[i]/peak;
                bar.Background=samples[i]>0 ? flow : idle;
            }
        };
        display.Start();
        Closed += (_, _) => { display.Stop(); if (Mega != null) Mega.Changed -= UpdatePanel; };
        UpdatePanel();
    }

    bool list;
    (bool, bool, bool, bool, bool, bool)? lastLayout;
    void ArrangeCards()
    {
        if (filter == Network && ActualWidth < 950) { Filter(All, new RoutedEventArgs()); return; }
        var compact = list || ActualWidth < 980 || Cards.Children.Cast<UIElement>().Count(c=>c.Visibility == Visibility.Visible) < 2;
        var key = (list, compact, ActualWidth >= 980, ActualWidth >= 990, ActualWidth >= 950, ActualWidth >= 970);
        if (key == lastLayout) return;
        lastLayout = key;
        Cards.Columns = compact ? 1 : 2;
        EngineBadge.Visibility = ActualWidth < 970 ? Visibility.Collapsed : Visibility.Visible;
        Network.Visibility = ActualWidth < 950 ? Visibility.Collapsed : Visibility.Visible;
        bool row = list && ActualWidth >= 980;
        foreach (var layout in new[] { GoogleLayout, MegaLayout }.Concat(extras.Select(item => item.ProviderLayout)))
        {
            var meter = (StackPanel)layout.Children[1];
            var actions = (Border)layout.Children[2];
            if (layout.Parent is Border card)
                card.Padding = row ? new Thickness(9,6,9,6) : new Thickness(10);
            layout.ColumnDefinitions[0].Width = new GridLength(row ? 1.24 : 1,GridUnitType.Star);
            layout.ColumnDefinitions[1].Width = row ? new GridLength(1,GridUnitType.Star) : new GridLength(0);
            layout.ColumnDefinitions[2].Width = new GridLength(row ? 290 : 0);
            Grid.SetRow(meter, row ? 0 : 1);
            Grid.SetColumn(meter, row ? 1 : 0);
            Grid.SetRow(actions, row ? 0 : 2);
            Grid.SetColumn(actions, row ? 2 : 0);
            meter.Margin = row ? new Thickness(6,0,6,0) : new Thickness(0,8,0,0);
            actions.Margin = row ? new Thickness(0) : new Thickness(0,8,0,0);
            actions.BorderThickness = row ? new Thickness(1,0,0,0) : new Thickness(0,1,0,0);
            actions.Padding = row ? new Thickness(8,0,0,0) : new Thickness(0,7,0,0);
        }
        GridView.Background = (Brush)new BrushConverter().ConvertFromString(list ? "#20314A" : "#133449")!;
        ListViewButton.Background = (Brush)new BrushConverter().ConvertFromString(list ? "#133449" : "#20314A")!;
        GridView.Foreground = list ? Brushes.White : Brushes.Cyan;
        ListViewButton.Foreground = list ? Brushes.Cyan : Brushes.White;
        HeaderFlow.Visibility = ActualWidth < 990 ? Visibility.Collapsed : Visibility.Visible;
    }
    void ViewMode(object sender, RoutedEventArgs e)
    {
        list = sender == ListViewButton;
        ArrangeCards();
    }
    void AddDrive(object sender, RoutedEventArgs e)
    {
        if(standard){Edit(null);return;}
        DialogTitle.Text = "MONTAR NOVA UNIDADE VIRTUAL";
        Page.IsEnabled = false;
        Overlay.Visibility = Visibility.Visible;
        Overlay.UpdateLayout();
        if (!online) Connect.Focus(); else if (Letter.IsEnabled) Letter.Focus(); else Action.Focus();
    }
    void GoogleOptions(object sender, RoutedEventArgs e)
    {
        AddDrive(sender,e);
        DialogTitle.Text = "CONFIGURAR UNIDADE  /  GOOGLE DRIVE";
    }
    void Dismiss(object sender, RoutedEventArgs e)
    {
        if(standard && busy)return;
        googleTarget=null;
        Overlay.Visibility = Visibility.Collapsed;
        Page.IsEnabled = true;
    }
    void QuickGoogle(object sender, RoutedEventArgs e)
    {
        if (online || engine != null) Toggle(sender,e);
        else GoogleOptions(sender,e);
    }
    void QuickMega(object sender, RoutedEventArgs e)
    {
        if (Mega is { Volume: not null } w) w.Disconnect();
        else ShowMega(sender,e);
    }
    void ExploreMega(object sender, RoutedEventArgs e) => Mega?.OpenDrive();
    async void MountAll(object sender, RoutedEventArgs e)
    {
        if(standard){
            foreach(var c in extras.Where(c=>!c.Active&&c.IsVisible).ToArray()){
                c.Configure(sender,e);if(!c.Mounted)return;
            }
            return;
        }
        if (GoogleCard.Visibility == Visibility.Visible && engine == null && online) await Execute(Mount);
        if (GoogleCard.Visibility == Visibility.Visible && !online) { GoogleOptions(sender,e); return; }
        foreach (var item in extras.Where(item => !item.Mounted && item.Visibility == Visibility.Visible))
        {
            item.Configure(sender,e);
            if (!item.Mounted) return;
        }
        if (Mega?.Volume == null && MegaCard.Visibility == Visibility.Visible) ShowMega(sender,e);
    }
    async void UnmountAll(object sender, RoutedEventArgs e)
    {
        if (engine != null) await Execute(Unmount);
        Mega?.Disconnect();
        foreach (var item in extras.ToArray()) await item.Disconnect();
    }

    void Filter(object sender, RoutedEventArgs e)
    {
        filter = (Button)sender;
        foreach (var b in new[] { All, On, Off, Cloud, Network })
        {
            b.Background = b == filter ? new SolidColorBrush(Color.FromRgb(18,72,104)) : new SolidColorBrush(Color.FromRgb(32,49,74));
            b.Foreground = b == filter ? Brushes.Cyan : Brushes.White;
        }
        UpdatePanel();
    }
    void SearchChanged(object sender, TextChangedEventArgs e) => UpdatePanel();
    void Clear(object sender, RoutedEventArgs e) { notes.Clear(); Events.Text = ""; }
    void UpdatePanel()
    {
        if (MegaCard == null || filter == null) return;
        var mega = Mega;
        bool g = engine?.Alive == true, m = mega?.Volume != null;
        int total = (standard?0:2) + extras.Count;
        GoogleLetter.Text = g ? engine!.Root[..2] : Letter.SelectedItem as string ?? "G";
        int active = (g ? 1 : 0) + (m ? 1 : 0) + extras.Count(c=>c.Mounted);
        Total.Text = $"ATIVAS  {active} / {total}";
        All.Content = $"Todas ({total})";
        On.Content = $"Conectadas ({active})";
        Off.Content = $"Desmontadas ({total-active})";
        GoogleSwitch.Tag = g ? "on" : "off";
        MegaSwitch.Tag = m ? "on" : "off";
        GoogleSwitch.IsEnabled = !busy;
        GoogleSwitch.ToolTip = g ? "Desmontar Google Drive" : "Montar Google Drive";
        MegaSwitch.ToolTip = m ? "Desmontar MEGA" : "Montar MEGA";
        MegaOpen.IsEnabled = m;

        Leave.IsEnabled = active > 0 && !busy;
        GoogleState.Text = g ? (engine!.Writable ? "● ONLINE  |  R/W" : "● ONLINE  |  R/O") : "● DESMONTADA";
        MegaState.Text = m ? "● ONLINE  |  " + (mega!.Writable ? "R/W" : "R/O") : "● DESMONTADA";
        GoogleState.Foreground = g ? Brushes.Cyan : Brushes.LightSteelBlue;
        MegaState.Foreground = m ? Brushes.Cyan : Brushes.LightSteelBlue;
        MegaPath.Text = m ? "MEGA / " + mega!.Volume : "MEGA / Conta pessoal";
        MegaLetter.Text = mega?.SelectedLetter ?? (Environment.GetLogicalDrives().Contains(@"M:\") ? "—" : "M:");
        MegaQuota.Text = mega?.Capacity ?? "Capacidade ao conectar";
        MegaUsage.Value = mega?.UsagePercent ?? 0;
        MegaPercent.Text = mega?.Capacity == null ? "—" : $"{MegaUsage.Value:F0}%";
        bool Match(string name, bool mounted, bool network=false) => (filter == All || (filter == Cloud && !network) || (filter == Network && network) ||
            filter == On && mounted || filter == Off && !mounted) &&
            name.Contains(Search.Text.Trim(), StringComparison.OrdinalIgnoreCase);
        GoogleCard.Visibility = !standard && Match("Google Drive " + GoogleLetter.Text, g) ? Visibility.Visible : Visibility.Collapsed;
        MegaCard.Visibility = !standard && Match("MEGA " + MegaLetter.Text, m) ? Visibility.Visible : Visibility.Collapsed;
        foreach (var card in extras)
            card.Visibility = Match(card.Profile.Name+" "+card.Spec.Name+" "+card.Preferred,card.Mounted,card.Spec.Network) ? Visibility.Visible : Visibility.Collapsed;
        Join.IsEnabled = !busy && ((GoogleCard.IsVisible && !g) || (MegaCard.IsVisible && !m) ||
            extras.Any(c=>c.IsVisible && !c.Active));
        Empty.Visibility = Cards.Children.Cast<UIElement>().All(c=>c.Visibility != Visibility.Visible) ? Visibility.Visible : Visibility.Collapsed;
        ArrangeCards();
        if(standard)
        {
            Empty.Text=readOnlyCatalog?"Configurações indisponíveis":total==0?"Você ainda não possui unidades configuradas.":"Nenhuma unidade encontrada.";
            CreateFirst.Visibility=total==0 && !readOnlyCatalog?Visibility.Visible:Visibility.Collapsed;
            return;
        }
        var state = (g ? "Google " + GoogleLetter.Text : online ? "Google conectado" : "Google inativo") + "  ·  " +
            (m ? "MEGA " + mega!.Volume + (mega.Writable ? " (R/W)" : " (R)") : "MEGA inativo");
        if (last == state) return;
        last = state;
        LogEvent(state);
    }
    void LogEvent(string state)
    {
        notes.Insert(0, DateTime.Now.ToString("HH:mm:ss") + "  " + state);
        if (notes.Count > 7) notes.RemoveAt(7);
        Events.Text = string.Join(Environment.NewLine, notes);
    }

    void Letters()
    {
        var previous = Letter.SelectedItem as string;
        var occupiedDrives = Environment.GetLogicalDrives();
        var free = Enumerable.Range('D', 23).Select(c => (char)c + ":").Where(x => (googleTarget==null||CanUse(googleTarget,x[0])) && !occupiedDrives.Contains(x + "\\")).ToArray();
        Letter.ItemsSource = free;
        Letter.SelectedItem = previous != null && free.Contains(previous) ? previous : free.Contains(second ? "H:" : "G:") ? (second ? "H:" : "G:") : free.FirstOrDefault();
    }
    void ShowMega(object sender, RoutedEventArgs e)
    {
        Dismiss(sender,e);
        var window = Application.Current.Windows.OfType<MegaWindow>().FirstOrDefault() ?? new MegaWindow();
        window.Changed -= UpdatePanel;
        window.Changed += UpdatePanel;
        if (!window.IsVisible) window.Owner = this;
        window.Show();
        window.WindowState = WindowState.Normal;
        window.Activate();
    }

    void Other(object sender, RoutedEventArgs e)
    {
        if (!File.Exists(DriveAccount.Primary)) { Login(sender,e); return; }
        var window = Application.Current.Windows.OfType<Dashboard>().FirstOrDefault(w => w.second);
        if (window != null) { window.Restore(); return; }
        bool import = !File.Exists(DriveAccount.Secondary);
        if (import && !ImportGoogle(false)) return;
        new Dashboard([import ? "--authorize-second" : "--second"]).Show();
    }
    bool ImportGoogle(bool primary)
    {
            var dialog = new Window { Owner = this, Title = "Adicionar Google Drive", Width = 470, Height = 340,
                WindowStartupLocation = WindowStartupLocation.CenterOwner };
            var panel = new StackPanel { Margin = new Thickness(22) };
            dialog.Content = panel;
            panel.Children.Add(new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0,0,0,14),
                Text = (primary ? "Escolha a conta desta unidade. " : "Use a segunda conta no navegador. ") + "No modo Pessoal, só a conta que criou o projeto pode entrar. Ative a API Drive e importe o JSON do cliente para computador dessa conta." });
            void Add(string text, System.Action click)
            {
                var b = new Button { Content = text, Margin = new Thickness(0,3,0,3), Padding = new Thickness(8) };
                b.Click += (_, _) => { try { click(); } catch { MessageBox.Show(dialog,"Não foi possível abrir o navegador ou o arquivo."); } };
                panel.Children.Add(b);
            }
            Add("1. Configurar projeto pessoal", () => Process.Start(new ProcessStartInfo("https://console.cloud.google.com/auth/overview/personal") { UseShellExecute = true }));
            Add("2. Ativar Google Drive API", () => Process.Start(new ProcessStartInfo("https://console.cloud.google.com/apis/library/drive.googleapis.com") { UseShellExecute = true }));
            Add("3. Importar JSON e continuar", () =>
            {
                var file = new Microsoft.Win32.OpenFileDialog { Filter = "Cliente OAuth (*.json)|*.json" };
                if (file.ShowDialog(dialog) != true) return;
                try {
                    if(googleTarget!=null)
                    {
                        if(new FileInfo(file.FileName).Length>65536) throw new InvalidDataException();
                        var bytes=File.ReadAllBytes(file.FileName);
                        foreach(var u in Profiles(googleTarget).Where(p=>p.Type=="drive"))
                            if(File.Exists(UnitStore.Client(u))&&!GoogleProfile.Distinct(LocalSession.Client(UnitStore.Client(u)),bytes))
                                throw new InvalidDataException();
                        LocalSession.Import(null,file.FileName,account.ClientFile);
                    }
                    else LocalSession.Import(primary ? (File.Exists(DriveAccount.Secondary) ? DriveAccount.Secondary : null) : DriveAccount.Primary,
                    file.FileName, primary ? Path.Combine(DriveAccount.Home,"google-1.dpapi") : DriveAccount.Secondary); }
                catch { MessageBox.Show(dialog, "Selecione o JSON de um cliente para computador exclusivo desta conta."); return; }
                dialog.DialogResult = true;
            });
            return dialog.ShowDialog() == true;
    }
    void Restore() { Show(); WindowState = WindowState.Normal; Activate(); }
    void State()
    {
        bool mounted = engine != null;
        GoogleMode.IsEnabled = Settings.IsEnabled = !mounted && !busy && (standard||online);
        Folders.IsEnabled=online && GoogleMode.SelectedIndex==0;
        Connect.IsEnabled = !busy && !mounted;
        Connect.Content = online ? "_Atualizar" : !second && !File.Exists(account.ClientFile) ? "_Configurar Google" : "_Conectar";
        Up.IsEnabled = path.Count > 1;
        Open.IsEnabled = mounted && !busy && engine!.Alive;
        Action.IsEnabled = !busy && (mounted || online && Letter.SelectedIndex >= 0);
        Action.Content = mounted ? "_Desmontar" : "_Montar unidade";
        if(standard)
        {
            bool write=GoogleMode.SelectedIndex==1;
            Connect.IsEnabled=!busy && Letter.SelectedIndex>=0;
            Connect.Content=write?"Autorizar e montar":online?"Atualizar pastas":"Conectar em leitura";
            Action.Visibility=write?Visibility.Collapsed:Visibility.Visible;
            Action.Content="Montar em leitura";
        }
        Status.Text = busy ? "Aguarde…" : mounted ? "Montada em " + engine!.Root[..2] : online ? "Conta conectada" : "Desconectada";
        Location.Text = engine?.Writable == true ? "Meu Drive" : Route;
        Location.ToolTip = Location.Text;
        UpdatePanel();
        tray.Text = mounted ? "FraDrive • " + engine!.Root[..2] : second ? "FraDrive • Google 2" : "FraDrive 2.0";
    }
    async Task Execute(Func<Task> job)
    {
        if (busy) return;
        busy = true; State();
        try { await job(); }
        catch (Exception ex)
        {
            Hint.Text = ex switch
            {
                FileNotFoundException => "Confira o cliente Google e os arquivos do aplicativo. Clique em Conectar para autorizar.",
                OperationCanceledException when ex is not TaskCanceledException => "Desmontagem cancelada.",
                UnauthorizedAccessException => "Acesso recusado. Confira a conta e o modo de montagem.",
                HttpRequestException { StatusCode: System.Net.HttpStatusCode.Forbidden } => "Acesso negado pelo Google. Confira se a Drive API está ativa no projeto da conta e se o acesso de leitura foi autorizado.",
                HttpRequestException => "Sem resposta do serviço. Confira a internet e tente novamente.",
                InvalidDataException => "Motor não reconhecido. Restaure a versão verificada do FraDrive.",
                InvalidOperationException => "Há leituras em andamento. Aguarde a conclusão e tente novamente.",
                TimeoutException or TaskCanceledException => "A operação demorou demais. Confira o estado da unidade antes de repetir.",
                _ => "Não foi possível concluir. Confira a letra livre, a sessão do Google e o WinFsp."
            };
            if (engine == null) Letters();
        }
        finally { busy = false; State(); }
    }
    static string Size(long bytes)
    {
        double n = bytes; string[] units = ["B", "KiB", "MiB", "GiB", "TiB", "PiB"]; int i = 0;
        while (n >= 1024 && i < units.Length - 1) { n /= 1024; i++; }
        return $"{n:0.##} {units[i]}";
    }
    void ReturnFromGoogle()
    {
        if (!IsVisible) return;
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
    }

    async Task ConnectAccount(bool login)
    {
        online = false;
        Hint.Text = login ? "Autorize o acesso de leitura pelo navegador." : "Verificando a sessão protegida…";
        await account.Connect(login, googleTarget?.Profile.GoogleIdentity);
        if (login) ReturnFromGoogle();
        if (Application.Current.Windows.OfType<Dashboard>().Any(w => w != this && w.online && w.account.Identity == account.Identity))
        {
            Hint.Text = "Esta conta já está aberta. Escolha outra conta Google.";
            return;
        }
        long used = account.Used, limit = account.Limit;
        Usage.Value = limit > 0 ? Math.Clamp(100d * used / limit, 0, 100) : 0;
        GooglePercent.Text = limit > 0 ? $"{Usage.Value:F0}%" : "—";
        Quota.Text = limit > 0 ? $"Capacidade: {Size(used)} / {Size(limit)}" : $"{Size(used)} usados   ·   Cota não informada";
        if(googleTarget?.Profile is {FolderIds:{Length:>0} ids,FolderNames:{} names} && ids.Length==names.Length)
        {
            try {await Navigate(ids.Zip(names,(id,name)=>new Folder(id,name)).ToList());}
            catch(HttpRequestException){await Navigate([new("root","Meu Drive")]);Hint.Text="Pasta anterior indisponível. Escolha a pasta antes de montar.";}
        }
        else await Navigate([new("root", "Meu Drive")]);
        Letters(); online = true;
    }
    async Task Navigate(List<Folder> next)
    {
        var list = await account.Children(next[^1]);
        loading = true;
        path.Clear(); path.AddRange(next);
        Folders.ItemsSource = new[] { path[^1] }.Concat(list).ToList();
        Folders.SelectedIndex = 0;
        loading = false;
        Hint.Text = list.Count == 0 ? "Esta pasta não contém subpastas." : "Use a chave para montar ou a engrenagem para escolher a pasta e a letra.";
    }
    async void Choose(object sender, SelectionChangedEventArgs e)
    {
        if (loading || busy || Folders.SelectedIndex <= 0 || Folders.SelectedItem is not Folder choice) return;
        await Execute(() => Navigate([.. path, choice]));
        Folders.SelectedIndex = 0;
    }
    async void Back(object sender, RoutedEventArgs e) => await Execute(() => Navigate(path.Take(path.Count - 1).ToList()));
    async void Login(object sender, RoutedEventArgs e)
    {
        if (!second && !File.Exists(account.ClientFile) && !ImportGoogle(true)) return;
        if(standard && GoogleMode.SelectedIndex==1)
        {
            await ToggleGoogleWrite();
            return;
        }
        await Execute(async ()=>{
            if(!standard){await ConnectAccount(!online);return;}
            try {await ConnectAccount(false);}
            catch(Exception ex) when(ex is FileNotFoundException or DirectoryNotFoundException or UnauthorizedAccessException)
            {await ConnectAccount(true);}
        });
    }
    async Task ToggleGoogleWrite()
    {
        await Execute(Mount);
        if(googleTarget?.Mounted==true) Dismiss(this,new RoutedEventArgs());
    }
    async void Toggle(object sender, RoutedEventArgs e)
    {
        bool before = engine != null;
        await Execute(before ? Unmount : Mount);
        if (googleTarget?.Mounted==true || before != (engine != null)) Dismiss(sender,e);
    }
    async Task Mount()
    {
        if (Letter.SelectedItem is not string letter) throw new IOException();
        Hint.Text = "Montando a unidade de rede…";
        var candidate = new MountEngine();
        try
        {
            if (GoogleMode.SelectedIndex==1)
            {
                Hint.Text = "Autorize o acesso de leitura e escrita ao Meu Drive.";
                var identity=await candidate.StartGoogleWrite(account.ClientFile,googleTarget?.Profile.GoogleIdentity??account.Identity,
                    letter[0],speeds[Bandwidth.SelectedIndex],buffers[Buffer.SelectedIndex]);
                ReturnFromGoogle();
                if(googleTarget is {} writable)writable.Profile=writable.Profile with {GoogleIdentity=identity};
            }
            else await candidate.Start(await account.Credentials(), path[^1], letter[0], speeds[Bandwidth.SelectedIndex], buffers[Buffer.SelectedIndex]);
        }
        catch { candidate.Dispose(); throw; }
        if(googleTarget is {} target)
        {
            target.Profile=target.Profile with { Bandwidth=Bandwidth.SelectedIndex,Buffer=Buffer.SelectedIndex,
                GoogleIdentity=target.Profile.GoogleIdentity??account.Identity,
                FolderIds=candidate.Writable?null:path.Select(p=>p.Id).ToArray(),
                FolderNames=candidate.Writable?null:path.Select(p=>p.Name).ToArray()};
            target.Attached(candidate,letter);
            return;
        }
        engine = candidate;
        timer.Start();
        Hint.Text = engine.Writable ? "Meu Drive montado para leitura e escrita." : "Unidade pronta. O cache de leitura usa memória. Os arquivos originais estão protegidos contra gravação.";
    }
    async Task Unmount()
    {
        if (engine == null) return;
        timer.Stop();
        try { await engine.Stop(text=>MessageBox.Show(this,text,"FraDrive • Google Drive",MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)==MessageBoxResult.Yes); if(engine.TakeWarning())WarnDirect(engine.Warning); engine = null; googleUploads=0; GoogleMode.SelectedIndex=0; Letters(); Queue.Text = "Nenhuma leitura ativa"; Rate.Text = ""; Hint.Text = "Unidade desmontada. A sessão continua disponível."; }
        finally { if (engine != null) timer.Start(); }
    }
    void Explore(object sender, RoutedEventArgs e)
    {
        if (engine is not { Alive: true } || busy) return;
        try { Process.Start("explorer.exe", engine.Root); }
        catch { Hint.Text = "Não foi possível abrir o Explorer. Abra Este Computador."; }
    }
    internal void WarnDirect(string message)
    {
        Hint.Text=message;
        LogEvent(message);
        tray.ShowBalloonTip(8000,"FraDrive",message,Forms.ToolTipIcon.Warning);
    }
    async Task RefreshActivity()
    {
        var m = engine;
        if (m == null || busy || polling) return;
        polling = true;
        try
        {
            if (!m.Alive)
            {
                timer.Stop(); m.Dispose(); engine = null; googleUploads=0; GoogleMode.SelectedIndex=0; Letters(); State();
                Queue.Text = "Leitura interrompida"; Rate.Text = "";
                Hint.Text = "O motor foi encerrado. Confira os arquivos abertos e monte novamente."; return;
            }
            await m.CheckDestination();
            if(engine==m && !busy && m.TakeWarning())WarnDirect(m.Warning);
            var a = await m.Stats();
            var pending = await m.Pending();
            if (busy || m != engine) return;
            googleSpeed = a.Count > 0 ? a.Speed : 0;
            googleUploads=pending.Count;
            Queue.Text = m.DirectFailure ? m.Warning : pending.Errors>0 ? "Erro de envio no Google Drive" : pending.Count>0 ? "Enviando • "+pending.File : a.Count == 0 ? "Nenhuma transferência ativa" : $"{a.Count} em andamento   ·   {a.Name}";
            Rate.Text = a.Count == 0 ? Size(a.Bytes) + " transferidos" : Size((long)a.Speed) + "/s";
        }
        catch { if (m == engine) Queue.Text = "Não foi possível consultar o motor. Tentando novamente…"; }
        finally { polling = false; }
    }
    async Task PairTest()
    {
        var log = Path.Combine(AppContext.BaseDirectory, "pair.txt");
        void Log(string line) => File.AppendAllText(log, line + Environment.NewLine);
        var other = new Dashboard(["--second"]);
        other.Show();
        try
        {
            for (int i = 0; i < 150 && !other.online; i++) await Task.Delay(200);
            if (!online || !other.online || account.Identity == other.account.Identity) throw new UnauthorizedAccessException();
            Log("two distinct Google identities");
            if (!Letter.Items.Contains("G:") || !other.Letter.Items.Contains("H:")) throw new IOException();
            Letter.SelectedItem = "G:";
            other.Letter.SelectedItem = "H:";
            await Execute(Mount);
            if (engine == null) throw new IOException();
            await other.Execute(other.Mount);
            if (other.engine == null) throw new IOException();
            int Count(MountEngine m) => Directory.GetFileSystemEntries(m.Root).Length;
            int a = Count(engine), b = Count(other.engine);
            Log($"G={a} H={b}");
            await other.Execute(other.Unmount);
            if (other.engine != null || Count(engine) != a) throw new IOException();
            Log("G survives H release");
            await other.Execute(other.Mount);
            if (other.engine == null || Count(other.engine) != b) throw new IOException();
            Log("H remount OK");
            await Execute(Unmount);
            if (engine != null || Count(other.engine) != b) throw new IOException();
            await other.Execute(other.Unmount);
            if (other.engine != null) throw new IOException();
            Log("PASS both released");
        }
        catch (Exception ex) { Log("incomplete " + ex.GetType().Name); }
    }
    async Task Check()
    {
        var file = Path.Combine(AppContext.BaseDirectory, "qa.txt");
        void Log(string s) => File.AppendAllText(file, s + Environment.NewLine);
        try
        {
            if (!online) throw new IOException();
            await Dispatcher.InvokeAsync(() => UpdateLayout(), DispatcherPriority.ContextIdle);
            Log("quota=" + (account.Limit > 0));
            if (Folders.Items.Count > 1) { await Execute(() => Navigate([.. path, (Folder)Folders.Items[1]])); if (path.Count != 2) throw new IOException(); await Execute(() => Navigate([path[0]])); Log("navigation OK"); }
            foreach (double scale in new[] { 1d, 1.25, 1.5, 2 })
            {
                var v = new System.Windows.Media.DrawingVisual();
                using (var d = v.RenderOpen()) d.DrawRectangle(new VisualBrush(Panel), null, new Rect(0, 0, Panel.ActualWidth, Panel.ActualHeight));
                var bmp = new RenderTargetBitmap((int)(Panel.ActualWidth * scale), (int)(Panel.ActualHeight * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
                bmp.Render(v); Log("render " + scale);
            }
            Hide(); Restore(); Log("tray " + tray.Visible);
            GoogleOptions(this, new RoutedEventArgs());
            await Dispatcher.InvokeAsync(() => UpdateLayout(), DispatcherPriority.ContextIdle);
            if (!Letter.Focus()) throw new IOException("focus");
            foreach (var control in new Control[]{Letter,Bandwidth,Buffer})
            {
                if (!control.Focus() || !control.MoveFocus(new System.Windows.Input.TraversalRequest(System.Windows.Input.FocusNavigationDirection.Next)))
                    throw new IOException("traversal");
                Log("keyboard "+control.Name+" OK");
            }
            Log("keyboard OK");
            if (!Letter.Items.Contains("G:")) { Log("G occupied, mounting skipped"); return; }
            Letter.SelectedItem = "G:"; Bandwidth.SelectedIndex = 3; Buffer.SelectedIndex = 2;
            await Execute(Mount);
            if (engine == null) throw new IOException();
            Log("mount " + Directory.GetFileSystemEntries(engine.Root).Length);
            Explore(this, new RoutedEventArgs()); await Task.Delay(3500);
            await RefreshActivity();
            Log("stats " + (Rate.Text.Length > 0));
            await Execute(Unmount);
            if (engine != null || Directory.Exists(@"G:\")) throw new IOException();
            Log("released");
            Bandwidth.SelectedIndex = 0; Buffer.SelectedIndex = 3;
            await Execute(Mount);
            if (engine == null) throw new IOException();
            Log("remount " + Directory.GetFileSystemEntries(engine.Root).Length);
        }
        catch (Exception ex) { Log("failed " + ex.GetType().Name); }
    }
}
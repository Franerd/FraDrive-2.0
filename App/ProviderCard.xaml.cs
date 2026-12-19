using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using FraDrive.Core;
namespace FraDrive;

public partial class ProviderCard : UserControl
{
    internal StorageProvider Spec { get; }
    internal string Preferred { get; private set; }
    internal double Speed { get; private set; }
    internal int Uploads { get; private set; }
    MountEngine? engine;
    internal MountEngine? CurrentEngine => engine;
    ProviderWindow? dialog;
    bool busy, polling;
    internal bool Working => busy || dialog != null;
    internal void EndDialog() => dialog?.Close();
    internal bool Mounted => engine != null;
    internal bool Active => Mounted || dialog != null || busy;
    internal event Action<string>? Changed;

    internal UnitProfile Profile {get;set;}
    internal readonly Dashboard Host;
    internal void Apply(UnitProfile p)
    {
        Profile=p;
        Preferred=p.Letter+":";
        ProviderTitle.Text=p.Name;
        ProviderTitle.ToolTip=p.Name;
        System.Windows.Automation.AutomationProperties.SetName(ProviderSwitch,"Alternar "+p.Name);
        System.Windows.Automation.AutomationProperties.SetName(ProviderGear,"Editar "+p.Name);
        ProviderGear.ToolTip="Editar ou excluir "+p.Name;
        Refresh();
    }
    void EditUnit(object sender,RoutedEventArgs e)=>Host.Edit(this);
    internal ProviderCard(UnitProfile profile,Dashboard host)
    {
        Host=host;Profile=profile;
        var spec=profile.Provider();
        Spec = spec;
        Preferred = spec.Letter + ":";
        InitializeComponent();
        System.Windows.Automation.AutomationProperties.SetAutomationId(this,profile.Id);
        DrivePalette.Apply(Frame,ProviderLetter,ProviderPercent,Usage,Category,spec.Type);
        Category.Text = spec.Network ? "REDE" : "NUVEM";
        Apply(profile);
    }

    void Refresh()
    {
        if (!Mounted) Location.Text = Profile.Name==Spec.Name?Spec.Caption:Spec.Name+" · "+Spec.Caption;
        ProviderLetter.Text = Preferred;
        ProviderSwitch.Tag = Mounted ? "on" : "off";
        ProviderSwitch.ToolTip = (Mounted ? "Desmontar " : "Montar ") + Spec.Name;
        ProviderState.Text = Mounted ? (engine!.Writable ? "● ONLINE  |  R/W" : "● ONLINE  |  R/O") : Profile.Write ? "● DESMONTADA  |  R/W" : "● DESMONTADA  |  R/O";
        ProviderState.Foreground = Mounted ? Brushes.Cyan : Brushes.LightSteelBlue;
        ProviderGear.IsEnabled = !Active;
        ProviderSwitch.IsEnabled = !busy && dialog == null;
        OpenButton.IsEnabled = Mounted && !busy;
        ZipButton.Visibility = (Spec.Type=="drive" && engine?.Writable==true || Spec.Type=="terabox" && engine?.TeraDirectAvailable==true || Spec.Type=="mega" && engine?.MegaDirectAvailable==true) ? Visibility.Visible : Visibility.Collapsed;
        ZipButton.Content=Spec.Type=="mega" ? "Envios MEGA" : Spec.Type=="terabox" ? (engine?.TeraDirectPending==true ? "Retomar envio" : engine?.TeraDirectSuspended==true ? "Enviar / retomar" : "Enviar arquivo") : "Enviar ZIP";
        ZipButton.ToolTip=Spec.Type=="mega" ? "Envio direto experimental e retomada (4 GiB); o Explorador usa fila" : Spec.Type=="terabox" ? "Envio protegido de arquivo local até 4 GiB; cópia comum usa fila" : "Enviar ZIP sem cache integral";
        ZipButton.IsEnabled = !busy || sending!=null;
        Quota.Text = Mounted ? "Capacidade não informada" : "Capacidade ao conectar";
        Usage.Value = 0;
        ProviderPercent.Text = "—";
    }
    internal void Configure(object sender, RoutedEventArgs e)
    {
        if (Active) return; MegaManual();
        resume=false;
        if(Spec.Type=="drive"){Host.OpenGoogle(this);return;}
        if(Spec.Type=="mega")
        {
            busy=true;Refresh();
            try {new MegaWindow(this).ShowDialog();}
            finally {busy=false;Refresh();if(engine!=null)_=Capacity(engine);}
            return;
        }
        dialog = new ProviderWindow(this);
        Refresh();
        try { dialog.ShowDialog(); }
        finally { dialog=null; ProviderGear.IsEnabled=!Active; ProviderSwitch.IsEnabled=!busy; }
    }
    internal async void Toggle(object sender, RoutedEventArgs e)
    {
        if (Mounted) await Disconnect(); else Configure(sender,e);
    }
    internal void Attached(MountEngine current,string selected)
    {
        resume=false;
        engine=current; MegaAttached(current);
        Preferred=selected;
        Profile=(Profile with {Letter=selected[0],Write=current.Writable,AccessVersion=1}).AfterAttach(current.GoogleRenewal);
        Host.Persist();
        Refresh();
        Changed?.Invoke(Profile.Name+" montado em "+selected);
        _ = Capacity(current);
    }

    async Task Capacity(MountEngine current)
    {
        try
        {
            var (total, free) = await Task.Run(() =>
            {
                var d = new DriveInfo(current.Root);
                return (d.TotalSize,d.AvailableFreeSpace);
            }).WaitAsync(TimeSpan.FromSeconds(10));
            if (current != engine || busy || total <= 0 || total >= (1L << 50) || free > total) return;
            Usage.Value = 100d*(total-free)/total;
            ProviderPercent.Text = $"{Usage.Value:F0}%";
            Quota.Text = $"Capacidade: {(total-free)/1073741824d:F1} / {total/1073741824d:F1} GiB";
        }
        catch (Exception ex) when (ex is TimeoutException or IOException or UnauthorizedAccessException) { }
    }

    internal async Task Disconnect(bool exiting=false)
    {
        if (engine == null || busy) return;
        busy = true;
        Refresh();
        try { await engine.Stop(exiting ? null : text=>MessageBox.Show(Window.GetWindow(this),text,"FraDrive • "+Spec.Name,MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)==MessageBoxResult.Yes); if(engine.TakeWarning())Host.WarnDirect(engine.Warning); engine=null; MegaDetached(exiting); if(Spec.Type=="drive" && !exiting){Profile=Profile.AfterDetach(exiting);Host.Persist();} Uploads=0; Speed=0; Changed?.Invoke(Profile.Name+" desmontado"); }
        catch (OperationCanceledException) { if(exiting)return; Changed?.Invoke("Desmontagem cancelada • "+Spec.Name); }
        catch (InvalidOperationException) { Changed?.Invoke(Profile.Name+" com leitura em andamento"); }
        catch { Changed?.Invoke("Confira a desmontagem de "+Spec.Name); }
        finally { busy=false; Refresh(); if(engine!=null) _=Capacity(engine); }
    }

    bool resume;
    DateTime retry;
    internal void Resume(){resume=Spec.EndpointRequired && Reconnect.Exists(Profile.Id);ResumeMega();}
    internal void Forget()
    {
        if (!Spec.EndpointRequired) return;
        resume = false;
        try { Reconnect.Set(Profile.Id,null); }
        catch { MessageBox.Show("Não foi possível apagar a preferência de "+Spec.Name); }
        if (!Active) Refresh();
    }

    async Task Restore()
    {
        busy = true;
        Refresh();
        MountEngine? candidate = null;
        try
        {
            var profile = Reconnect.Read(Profile.Id);
            if (profile == null || !Profile.MatchesReconnect(profile.Revision,profile.Address,profile.User,
                profile.Certificate,profile.Write,profile.ReadCache,profile.Bucket,profile.Region))
            {
                resume=false;
                Location.Text="Preferências de reconexão divergentes. Conecte manualmente.";
                return;
            }
            profile=profile with {Letter=Profile.Letter};
            Preferred = profile.Letter + ":";
            ProviderLetter.Text = Preferred;
            if (StartupPolicy.Occupied(profile.Letter,Environment.GetLogicalDrives()))
            {
                Location.Text = "Letra ocupada • aguardando "+Preferred;
                return;
            }
            Location.Text = "Reconectando…";
            candidate = new MountEngine();
            await candidate.StartProvider(Spec,profile.Letter,profile.Address,profile.User,profile.Password,
                profile.Bucket,profile.Region,profile.Certificate,profile.Write,_=>{},_=>{},CancellationToken.None,profile.ReadCache);
            resume = false;
            busy = false;
            Attached(candidate,Preferred);
            candidate = null;
        }
        catch (Exception ex)
        {
            if (!StartupPolicy.Retry(ex))
                resume = false;
            Location.Text = resume ? "Aguardando conexão" : "Configure o acesso novamente";
        }
        finally
        {
            candidate?.Dispose();
            busy = false;
            ProviderGear.IsEnabled = !Active;
            ProviderSwitch.IsEnabled = dialog == null;
            retry = DateTime.UtcNow.AddSeconds(15);
        }
    }

    internal async Task Poll()
    {
        if(Spec.Type=="mega" && await PollMega())return;
        if (resume && !Active && DateTime.UtcNow >= retry) { await Restore(); return; }
        if (engine is not { } current || polling || busy) return;
        if (!current.Alive)
        {
            current.Dispose(); engine=null; Uploads=0; Speed=0; Refresh();
            Changed?.Invoke("Sessão encerrada • "+Spec.Name);
            return;
        }
        polling=true;
        try
        {
            await current.CheckDestination();
            if(engine==current && !busy && current.TakeWarning())Host.WarnDirect(current.Warning);
            var a = await current.Stats();
            var pending = await current.Pending(displayOnly:true);
            if (engine == current && !busy)
            {
                Speed = a.Count > 0 ? a.Speed : 0;
                Uploads = pending.Count;
                Location.Text = (Spec.Type=="mega"?current.MegaTransferNotice:null) ?? (current.DirectFailure ? current.Warning :
                    pending.Errors>0 ? "Erro de envio • confira a fila" :
                    pending.Count>0 ? (current.Streaming ? "Em trânsito • " : "Enviando • ")+pending.File : current.Streaming ? current.RouteText : Profile.Name==Spec.Name?Spec.Caption:Spec.Name+" · "+Spec.Caption);
            }
        }
        catch { if(engine==current){ Speed=0; Location.Text="Sem resposta do motor • confira a conexão"; } }
        finally { polling=false; }
    }
    internal void OpenFolder(object sender, RoutedEventArgs e)
    {
        if (engine is not {Alive:true}) return;
        try { Process.Start("explorer.exe",engine.Root); }
        catch { Changed?.Invoke("Abra "+Preferred+" em Este Computador"); }
    }
}
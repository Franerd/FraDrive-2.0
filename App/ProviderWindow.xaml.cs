using System.Windows;
using FraDrive.Core;

namespace FraDrive;

public partial class ProviderWindow : Window
{
    readonly ProviderCard card;
    readonly StorageProvider spec;
    CancellationTokenSource? active;
    bool launching;
    string original = "";
    string TeraNotice => card.Profile.TeraFingerprint == null
        ? "A primeira montagem vincula a conta do QR. " : "Use a conta já vinculada. ";
    string OneDriveNotice => card.Profile.OneDriveFingerprint == null
        ? "Confira a conta. A primeira montagem vincula a unidade a esse OneDrive. "
        : "Entre na conta já vinculada a esta unidade. ";

    void ModeChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (original.Length == 0) return;
        ReadCache.Visibility = spec.Type == "webdav" && Mode.SelectedIndex == 1 ? Visibility.Visible : Visibility.Collapsed;
        Notice.Text = Mode.SelectedIndex == 1 && spec.Type == "terabox" ?
            TeraNotice + "Experimental. A sessão QR é ampla. Escrita e exclusão em toda a conta, inclusive em arquivos existentes. Cache local sem criptografia adicional. Não use arquivos vazios." : Mode.SelectedIndex == 1 ?
            (spec.Type == "onedrive" ? OneDriveNotice + "O rclone pedirá leitura, escrita e renovação da sessão. " : "") +
            "Editar e excluir afeta o armazenamento remoto. O cache local pode manter cópias sem criptografia adicional."
            : original;
    }

    internal ProviderWindow(ProviderCard owner)
    {
        card = owner;
        spec = owner.Spec;
        InitializeComponent();
        Owner = Window.GetWindow(owner);
        Icon = Owner.Icon;
        Title = "FraDrive 2.0 • " + card.Profile.Name;
        Heading.Text = card.Profile.Name;Heading.TextWrapping=TextWrapping.Wrap;
        Notice.Text = spec.Type switch
        {
            "terabox" => TeraNotice + "Conector comunitário experimental. A sessão web do QR pode ter permissões maiores que as da unidade. A sessão não é salva pelo FraDrive.",
            "onedrive" => OneDriveNotice + "O rclone pedirá leitura dos arquivos e renovação da sessão em memória.",
            "s3" => "Serviço compatível com S3, com acesso por caminho. Informe o endereço do serviço sem o bucket.",
            _ => "Use a URL HTTPS da pasta WebDAV. A reconexão opcional usa proteção do Windows."
        };
        original = Notice.Text;
        NetworkFields.Visibility = spec.EndpointRequired ? Visibility.Visible : Visibility.Collapsed;
        BucketFields.Visibility = spec.Type == "s3" ? Visibility.Visible : Visibility.Collapsed;
        if (spec.Type == "s3") { UserLabel.Content = "Chave de acesso"; PasswordLabel.Content = "Chave secreta"; }
        var saved=card.Profile;
        Address.Text=saved.Address;User.Text=saved.User;Certificate.Text=saved.Certificate;
        Bucket.Text=saved.Bucket;if(saved.Region!="")Region.Text=saved.Region;
        Mode.SelectedIndex=saved.Write?1:0;ReadCache.IsChecked=saved.ReadCache;
        Remember.IsChecked=spec.EndpointRequired&&Reconnect.Exists(saved.Id);
        var occupiedDrives = Environment.GetLogicalDrives();
        var free = Enumerable.Range('D',23).Select(x=>(char)x + ":").Where(d=>card.Host.CanUse(card,d[0])&&!occupiedDrives.Contains(d+"\\")).ToArray();
        Letter.ItemsSource = free;
        Letter.SelectedItem = free.Contains(card.Preferred) ? card.Preferred : free.FirstOrDefault();
        Start.IsEnabled = free.Length != 0;
        Start.Content = spec.Type switch { "terabox" => "Gerar QR", "onedrive" => "Entrar e montar", _ => "Montar" };
        Closing += (_,e) => { if (active != null) { e.Cancel=true; if (!launching) active.Cancel(); } };
        Closed += (_,_) => Secret.Clear();
        if (spec.Type == "webdav")
        {
            // Share extraction with the mount while the user fills in the form.
            var prepare = Task.Run(() => EngineLease.Open("rclone.exe"));
            Closed += async (_,_) =>
            {
                try { (await prepare.ConfigureAwait(false)).Dispose(); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException) { }
            };
        }
    }
    void Dismiss(object sender, RoutedEventArgs e) => Close();

    async void Run(object sender, RoutedEventArgs e)
    {
        if (active != null || Letter.SelectedItem is not string selected) return;
        using var cancel = new CancellationTokenSource();
        active = cancel;
        Start.IsEnabled = Inputs.IsEnabled = false;
        Cancel.Content = "Cancelar";
        Note.Text = "Verificando conexão…";
        var candidate = new MountEngine();
        bool mounted = false;
        try
        {
            bool readCache = ReadCache.IsVisible && ReadCache.IsChecked == true;
            Guid? revision = spec.EndpointRequired ? Guid.NewGuid() : null;
            var profile = Remember.IsChecked == true ? new Reconnect(selected[0],Address.Text.Trim(),User.Text.Trim(),
                Secret.Password,Bucket.Text.Trim(),Region.Text.Trim(),Certificate.Text.Trim(),Mode.SelectedIndex==1,readCache,revision) : null;
            var task = candidate.StartProvider(spec,selected[0],Address.Text.Trim(),User.Text.Trim(),
                Secret.Password,Bucket.Text.Trim(),Region.Text.Trim(),Certificate.Text.Trim(),Mode.SelectedIndex==1,
                img => { Qr.Source=img; Qr.Visibility=img == null ? Visibility.Collapsed : Visibility.Visible; },
                message =>
                {
                    Note.Text = message;
                    if (message.StartsWith("Montando",StringComparison.Ordinal)) { launching=true; Cancel.IsEnabled=false; }
                }, cancel.Token,readCache,expectedOneDrive:card.Profile.OneDriveFingerprint,
                expectedTera:card.Profile.TeraFingerprint);
            Secret.Clear();
            await task;
            mounted = true;
            card.Profile=card.Profile with {Address=Address.Text.Trim(),User=User.Text.Trim(),Bucket=Bucket.Text.Trim(),
                Region=Region.Text.Trim(),Certificate=Certificate.Text.Trim(),ReadCache=readCache,ReconnectRevision=revision,
                OneDriveFingerprint=candidate.OneDriveFingerprint,TeraFingerprint=candidate.TeraFingerprint};
            card.Attached(candidate,selected);
            if (spec.EndpointRequired)
            {
                try { Reconnect.Set(card.Profile.Id,profile); }
                catch { MessageBox.Show(this,"Montado. Confira a reconexão na bandeja, pois a preferência não pôde ser atualizada."); }
            }
        }
        catch (Exception error)
        {
            Note.Text = error switch
            {
                OperationCanceledException when cancel.IsCancellationRequested => "Operação cancelada.",
                ArgumentException ex when ex.GetType() == typeof(ArgumentException) && spec.EndpointRequired => "Verifique o endereço HTTPS, os campos de acesso, o bucket e o certificado.",
                MissingBucketException when spec.Type=="s3" => "Bucket não encontrado. Confira o nome, o endereço e a região. O FraDrive não cria o bucket.",
                UnauthorizedAccessException when spec.Type=="s3" => "Acesso S3 recusado. Confira as chaves, a região e a permissão de listar o bucket.",
                FileNotFoundException or InvalidDataException => "Confira a instalação do conector ou a resposta do serviço.",
                UnknownTeraAccountException => "O TeraBox não confirmou a identidade da conta. A unidade não foi montada.",
                TeraMismatchException => "Esta unidade pertence a outra conta TeraBox. Use a conta original ou adicione outra unidade.",
                System.Net.Http.HttpRequestException => "Serviço inacessível. Confira a internet e o endereço.",
                TimeoutException or TaskCanceledException => spec.Type=="terabox" ? "QR expirado. Gere outro código e confirme no celular." : "Tempo esgotado. Confira a conexão e tente novamente.",
                OneDriveMismatchException => "Esta unidade está vinculada a outro OneDrive. Use a conta original ou adicione uma nova unidade.",
                UnauthorizedAccessException => "O provedor não confirmou o acesso.",
                _ => "Falha ao montar. Confira a autorização, a letra e a conexão com o serviço."
            };
        }
        finally
        {
            active = null;
            launching = false;
            Cancel.Content = "Fechar";
            Secret.Clear();
            Qr.Source=null;
            Qr.Visibility=Visibility.Collapsed;
            if (!mounted) candidate.Dispose();
            Start.IsEnabled = Inputs.IsEnabled = Cancel.IsEnabled = true;
        }
        if (mounted || cancel.IsCancellationRequested) Close();
    }
}
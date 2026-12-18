using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using System.Windows.Threading;
namespace FraDrive;

public partial class Dashboard
{
    void ShowTransfers(object sender,RoutedEventArgs e)
    {
        var panel=new StackPanel {Margin=new Thickness(22)};
        var window=new Window{Owner=this,Title="Fila e cache",Width=660,Height=680,
            WindowStartupLocation=WindowStartupLocation.CenterOwner,Background=Background,Foreground=Foreground,
            Content=new ScrollViewer{Content=panel,VerticalScrollBarVisibility=ScrollBarVisibility.Auto}};
        void Label(string value)=>panel.Children.Add(new TextBlock{Text=value,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,8,0,5)});
        var report=new TextBlock{TextWrapping=TextWrapping.Wrap,LineHeight=21};
        AutomationProperties.SetAutomationId(report,"TransferReport");
        Label("Atividade por unidade • até 20 transferências recentes por motor");
        panel.Children.Add(new ScrollViewer{Content=report,Height=150,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
        ComboBox Choice(string name,int[] values,string unit,int selected){
            Label(name);
            var box=new ComboBox{ItemsSource=values.Select(v=>v==0?"Sem limite":v+" "+unit),SelectedIndex=Array.IndexOf(values,selected)};
            AutomationProperties.SetName(box,name);
            panel.Children.Add(box);
            return box;
        }
        int[] sizes=[0,1,2,5,10,25,50,100], ages=[1,5,15,30,60,180];
        var rate=Choice("Banda por unidade • no Google prevalece o limite específico quando definido",speeds,"MiB/s",MountEngine.RateLimit);
        var disk=Choice("Meta de espaço em disco por unidade",sizes,"GiB",MountEngine.DiskLimit);
        var age=Choice("Limpeza automática de arquivos sincronizados e inativos após",ages,"min",MountEngine.Retention);
        Label("Meta de 15 GiB livres. Arquivos abertos e pendentes podem excedê-la. Para ZIP grande no Google Drive, use Enviar ZIP.");
        var direct=new CheckBox{Content="Envio direto protegido pelo Explorador (experimental)",Foreground=Foreground,
            IsChecked=MountEngine.EnableStreaming && MountEngine.EnableProtectedStreaming,IsEnabled=MountEngine.ProtectedAvailable,Margin=new Thickness(0,10,0,0)};
        panel.Children.Add(direct);
        if(!MountEngine.ProtectedAvailable)Label("Esta compilação não inclui o motor de envio protegido. A fila permanece disponível.");
        Label("O padrão continua sendo a fila com cache. O modo protegido é opcional, apenas para arquivos novos no Google Drive, e confere o conteúdo antes de publicar o nome final. Preserve a origem até a confirmação; não use recortar.");
        Label("A configuração vale para as próximas montagens. Para arquivos vazios, edição, substituição ou renomeação, desative a opção e remonte com fila. Interrupções exigem conferir o destino e podem exigir reenvio integral.");
        var controls=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right};
        var cancel=new Button{Content="Fechar",IsCancel=true};
        var apply=new Button{Content="Aplicar",Margin=new Thickness(8,0,0,0)};
        controls.Children.Add(cancel);controls.Children.Add(apply);panel.Children.Add(controls);
        apply.Click+=(_,_)=>{
            if(rate.SelectedIndex<0 || disk.SelectedIndex<0 || age.SelectedIndex<0) return;
            try { MountEngine.SaveQueue(new(speeds[rate.SelectedIndex],sizes[disk.SelectedIndex],ages[age.SelectedIndex])); }
            catch(Exception ex) when(ex is System.IO.IOException or UnauthorizedAccessException)
            {
                MessageBox.Show(window,"Não foi possível salvar os limites. Confira o espaço e as permissões do perfil.","FraDrive");
                return;
            }
            MountEngine.EnableStreaming=direct.IsChecked==true;
            MountEngine.EnableProtectedStreaming=direct.IsChecked==true;
            window.Close();
        };
        var clock=new DispatcherTimer{Interval=TimeSpan.FromSeconds(3)};
        bool reading=false;
        async void Update(object? source,EventArgs args){
            if(reading)return;
            reading=true;
            try{
                var results=await Task.WhenAll(extras.Select(x=>x.CurrentEngine).Append(engine).Append(Mega?.CurrentEngine)
                    .OfType<MountEngine>().Where(x=>x.Alive).Select(x=>x.Snapshot()));
                report.Text=results.Length==0?"Nenhuma unidade montada nesta janela.":string.Join("\n\n",results);
            }catch{report.Text="Aguarde a conexão e consulte a fila novamente.";}
            finally{reading=false;}
        }
        clock.Tick+=Update;
        window.Loaded+=(_,_)=>{Update(null,EventArgs.Empty);clock.Start();};
        window.Closed+=(_,_)=>clock.Stop();
        window.ShowDialog();
    }
}

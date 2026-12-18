using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace FraDrive;

internal sealed class MegaDirectWindow : Window
{
    readonly MountEngine engine;
    readonly string profile;
    readonly TextBox source=new(){MinWidth=280};
    readonly Button browse=new(){Content="Selecionar arquivo"};
    readonly Button send=new(){Content="Enviar direto"};
    readonly Button resume=new(){Content="Retomar tarefa"};
    readonly Button archive=new(){Content="Arquivar criação incerta"};
    readonly TextBlock status=new(){TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,10,0,10)};
    readonly ListBox history=new(){MinHeight=130,MaxHeight=230};
    bool running;
    internal MegaDirectWindow(Window owner,MountEngine engine,string profile)
    {
        Owner=owner;this.engine=engine;this.profile=profile;
        Title="FraDrive • Envios MEGA";Width=630;SizeToContent=SizeToContent.Height;WindowStartupLocation=WindowStartupLocation.CenterOwner;
        var panel=new StackPanel{Margin=new Thickness(16)};
        panel.Children.Add(new TextBlock{Text="Envio direto experimental: arquivos locais de até 4 GiB. A cópia pelo Explorador continua usando a fila recuperável.",TextWrapping=TextWrapping.Wrap});
        panel.Children.Add(status);
        var selection=new DockPanel{Margin=new Thickness(0,4,0,8)};
        DockPanel.SetDock(browse,Dock.Right);selection.Children.Add(browse);selection.Children.Add(source);panel.Children.Add(selection);
        var buttons=new WrapPanel();
        foreach(var b in new[]{send,resume,archive}){b.Margin=new Thickness(0,0,8,8);b.Padding=new Thickness(9,5,9,5);buttons.Children.Add(b);}
        panel.Children.Add(buttons);
        panel.Children.Add(new TextBlock{Text="Histórico de tarefas (local)",Margin=new Thickness(0,8,0,4)});
        panel.Children.Add(history);Content=panel;
        browse.Click+=(_,_)=>{var d=new OpenFileDialog{Title="Arquivo local (até 4 GiB)",CheckFileExists=true};if(d.ShowDialog(this)==true)source.Text=d.FileName;};
        send.Click+=async (_,_)=>await Execute(source.Text);
        resume.Click+=async (_,_)=>await Execute(null);
        archive.Click+=(_,_)=>{
            if(MessageBox.Show(this,"Arquivar apenas a criação sem upload? A possível pasta remota permanece intacta. Uma nova tarefa usará outro identificador.","FraDrive",MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
            try{engine.ArchiveMegaDirectCreation(profile);Reload("Criação arquivada. Nenhum objeto remoto foi excluído.");}
            catch{Reload("Não foi possível arquivar; a tarefa foi preservada.");}
        };
        Closing+=(_,e)=>{if(running)e.Cancel=true;};
        Reload();
    }
    static string Describe(MegaDirectJob.TaskInfo t)=> $"{t.Name}  |  {t.Phase switch{"confirmed"=>"Concluída","creating"=>"Criação pendente","ready"=>"Pronta","attempting"=>"Envio pendente","creation-uncertain"=>"Criação arquivada",_=>t.Phase}}  |  {t.Folder}";
    void Reload(string? message=null)
    {
        try{
            message??=engine.MegaTransferNotice;
            var (pending,rows)=engine.MegaDirectStatus(profile);
            status.Text=(message==null?"":message+"\n")+(pending==null?"Nenhuma tarefa ativa.":Describe(pending));
            history.ItemsSource=rows.Select(Describe).ToArray();
            send.IsEnabled=browse.IsEnabled=source.IsEnabled=!running&&(pending==null||pending.Phase=="confirmed");
            resume.IsEnabled=!running&&pending!=null;
            archive.IsEnabled=!running&&pending?.Phase=="creating";
        }catch{status.Text=(message==null?"":message+"\n")+"Sessão indisponível ou diário protegido. Remonte antes de retomar.";send.IsEnabled=browse.IsEnabled=source.IsEnabled=resume.IsEnabled=archive.IsEnabled=false;}
    }
    async Task Execute(string? file)
    {
        if(running)return;
        if(engine.MegaTransferRestricted){Reload(engine.MegaTransferNotice);return;}
        if(file!=null&&string.IsNullOrWhiteSpace(file)){status.Text="Selecione um arquivo local.";return;}
        running=true;Reload("Confirmando envio; preserve a origem.");
        try{
            var result=await engine.RunMegaDirect(profile,file);
            running=false;Reload("Arquivo confirmado: "+result.File+" | SHA-256 "+result.Sha);
        }
        catch{
            running=false;Reload(engine.MegaTransferNotice??"Envio não confirmado. Preserve a origem e a tarefa. Se necessário, feche esta janela, remonte e retome.");
        }
    }
}
public partial class ProviderCard
{
    void SendMegaDirect()
    {
        if(busy||engine is not {MegaDirectAvailable:true} current)return;
        busy=true;Refresh();
        try{new MegaDirectWindow(Host,current,Profile.Id).ShowDialog();}
        finally{busy=false;Refresh();if(engine==current)_=Capacity(current);}
    }
}

using System.Diagnostics;
using System.Windows;
using Microsoft.Win32;

namespace FraDrive;

sealed partial class MountEngine
{
    string? teraDirectCookie,teraDirectAccount,teraDirectDirectory;
    int teraDirectBusy;
    internal bool TeraDirectAvailable=>Writable && Alive && teraDirectCookie!=null &&
        (File.Exists(Path.Combine(AppContext.BaseDirectory,"TeraDirect.exe")) || File.Exists(Path.Combine(AppContext.BaseDirectory,"TeraDirect.exe.gz")));
    internal bool TeraDirectPending=>teraDirectDirectory!=null && File.Exists(Path.Combine(teraDirectDirectory,"job.json"));

    internal bool TeraDirectSuspended=>teraDirectDirectory!=null && Directory.Exists(teraDirectDirectory) &&
        Directory.EnumerateFiles(teraDirectDirectory,"suspended-*.json").Any();
    TeraDirectJob TeraJournal()
    {
        if(!TeraDirectAvailable || Volatile.Read(ref teraDirectBusy)!=0)throw new InvalidOperationException();
        return new TeraDirectJob(teraDirectDirectory!,"","",teraDirectAccount!);
    }
    internal TeraDirectJob.Suspended[] TeraSuspended()=>TeraJournal().ListSuspended();
    internal TeraDirectJob.Suspended SuspendTera()=>TeraJournal().Suspend();
    internal void RestoreTera(Guid id)=>TeraJournal().Restore(id);

    void ConfigureTeraDirect(ProcessStartInfo cfg,string account,string cache)
    {
        teraDirectCookie=cfg.Environment["RCLONE_CONFIG_LAB_COOKIE"];
        teraDirectAccount=account;
        teraDirectDirectory=Path.Combine(cache,"direct-v1");
    }
    void ClearTeraDirect()
    {
        teraDirectCookie=null;teraDirectAccount=null;teraDirectDirectory=null;
    }

    internal async Task<string> UploadTeraDirect(string? source,IProgress<string> report,CancellationToken ct)
    {
        if(!TeraDirectAvailable || Interlocked.CompareExchange(ref teraDirectBusy,1,0)!=0)throw new InvalidOperationException();
        try
        {
            string cookie=teraDirectCookie!,account=teraDirectAccount!,dir=teraDirectDirectory!;
            return await Task.Run(async ()=>{
                using var binary=EngineLease.Open("TeraDirect.exe");
                var cfg=new ProcessStartInfo(binary.FileName);
                cfg.Environment["RCLONE_CONFIG_LAB_COOKIE"]=cookie;
                try {if(await IdentifyTera(cfg,ct)!=account)throw new UnauthorizedAccessException();}
                finally {cfg.Environment.Clear();}
                var job=new TeraDirectJob(dir,binary.FileName,cookie,account,RateLimit);
                return await job.Run(source,s=>report.Report(s),ct);
            },ct).ConfigureAwait(false);
        }
        finally
        {
            // A refresh failure is not a transfer failure. Explorer can refresh separately.
            try {if(Alive)await Call("vfs/forget").ConfigureAwait(false);}catch { }
            Interlocked.Exchange(ref teraDirectBusy,0);
        }
    }
}

public partial class ProviderCard
{
    async Task SendTera()
    {
        if(sending!=null)
        {
            if(MessageBox.Show(Host,"Interromper o envio ou a conferência? O diário e a origem serão mantidos.",
                "FraDrive",MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)==MessageBoxResult.Yes)sending.Cancel();
            return;
        }
        if(busy || engine is not {TeraDirectAvailable:true} current)return;
        string? source=null;
        bool resume=current.TeraDirectPending;
        if(resume)
        {
            var choose=MessageBox.Show(Host,
                "Sim: retomar a conferência do mesmo envio.\nNão: suspender o acompanhamento (sem excluir nada).\nCancelar: manter o estado atual.",
                "FraDrive • Recuperação TeraBox",MessageBoxButton.YesNoCancel,MessageBoxImage.Question,MessageBoxResult.Yes);
            if(choose==MessageBoxResult.Cancel)return;
            if(choose==MessageBoxResult.No)
            {
                if(MessageBox.Show(Host,"Suspender não cancela uma tarefa remota já aceita. A origem, os objetos remotos e o diário ficarão preservados. O mesmo conteúdo não poderá ser enviado de novo pelo modo direto até reconciliar a pendência.",
                    "FraDrive • Suspender acompanhamento",MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
                try {var saved=current.SuspendTera();Refresh();Changed?.Invoke("Envio suspenso: "+saved.Folder);}
                catch{MessageBox.Show(Host,"Não foi possível suspender. O diário foi preservado.","FraDrive");}
                return;
            }
        }
        else if(current.TeraDirectSuspended)
        {
            var choice=MessageBox.Show(Host,"Existem envios suspensos.\nSim: escolher uma pendência para retomar.\nNão: enviar outro arquivo.\nCancelar: voltar.",
                "FraDrive • Pendências TeraBox",MessageBoxButton.YesNoCancel,MessageBoxImage.Question,MessageBoxResult.Yes);
            if(choice==MessageBoxResult.Cancel)return;
            if(choice==MessageBoxResult.Yes)
            {
                try
                {
                    var rows=current.TeraSuspended();
                    var list=new System.Windows.Controls.ListBox{ItemsSource=rows,DisplayMemberPath="Folder",MinHeight=120,SelectedIndex=0};
                    var name=new System.Windows.Controls.TextBlock{Margin=new Thickness(0,8,0,8)};
                    void ShowName()=>name.Text=list.SelectedItem is TeraDirectJob.Suspended x ? x.Name : "";
                    list.SelectionChanged+=(_,_)=>ShowName();ShowName();
                    var panel=new System.Windows.Controls.StackPanel{Margin=new Thickness(16)};
                    panel.Children.Add(list);panel.Children.Add(name);
                    var restore=new System.Windows.Controls.Button{Content="Retomar seleção",IsDefault=true};
                    panel.Children.Add(restore);
                    var window=new Window{Owner=Host,Title="Envios suspensos • TeraBox",Width=520,SizeToContent=SizeToContent.Height,WindowStartupLocation=WindowStartupLocation.CenterOwner,Content=panel};
                    restore.Click+=(_,_)=>{if(list.SelectedItem!=null)window.DialogResult=true;};
                    if(window.ShowDialog()!=true || list.SelectedItem is not TeraDirectJob.Suspended item)return;
                    current.RestoreTera(item.Key);resume=true;Refresh();
                }
                catch{MessageBox.Show(Host,"Não foi possível retomar. Os diários foram preservados.","FraDrive");return;}
            }
        }
        if(!resume)
        {
            var open=new OpenFileDialog{Title="Selecione um arquivo local pronto (até 4 GiB)",Filter="Todos os arquivos|*.*",CheckFileExists=true};
            if(open.ShowDialog(Host)!=true || current!=engine || busy)return;
            source=open.FileName;
        }
        string prompt=resume?
            "Retomar a conferência do envio anterior? Não será criada segunda promoção se a primeira estiver incerta.":
            $"Enviar {Path.GetFileName(source)} ao TeraBox em uma nova pasta FraDrive-Envio? O original será preservado. Limite: 4 GiB por arquivo. O envio comum pelo Explorador continua usando a fila.";
        if(MessageBox.Show(Host,prompt,"FraDrive • Envio direto",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes || current!=engine || busy)return;
        using var cancel=new CancellationTokenSource();
        busy=true;sending=cancel;Refresh();ZipButton.Content="Cancelar";Uploads=1;
        Location.Text="Conferindo envio direto...";
        string message;
        string? final=null;
        try
        {
            final=await current.UploadTeraDirect(source,new Progress<string>(s=>{if(sending==cancel)Location.Text=s;}),cancel.Token);
            message="Arquivo confirmado por tamanho e checksum de blocos. "+final;
        }
        catch(OperationCanceledException){message="Operação interrompida. Preserve a origem e use Retomar envio. Não repita a promoção manualmente.";}
        catch(TeraRecoveryException error){message=error.Message;}
        catch(InvalidOperationException){message="Selecione um arquivo regular no disco local de 1 byte a 4 GiB. A fila normal permanece disponível.";}
        catch{message="Envio sem confirmação. Preserve a origem e use Retomar envio. Se o estado continuar incerto, não envie outra cópia sem conferir a pasta provisória.";}
        finally {busy=false;sending=null;Uploads=0;Refresh();if(engine==current)_=Capacity(current);}
        Changed?.Invoke(message);
        if(Host.IsVisible)
        {
            MessageBox.Show(Host,message,"FraDrive • TeraBox");
            if(final!=null && current==engine && current.Alive)
                try {Process.Start("explorer.exe",Path.Combine(current.Root,Path.GetDirectoryName(final.Replace('/','\\'))!));}catch { }
        }
    }
}

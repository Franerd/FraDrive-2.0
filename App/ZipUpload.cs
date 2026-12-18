using System.Windows;
using FraDrive.Core;
using Microsoft.Win32;

namespace FraDrive;

sealed partial class MountEngine
{
    internal Task UploadZip(string path,string folder,IProgress<string> report,CancellationToken token)
    {
        if (!Writable || !Alive || GoogleRenewal==null || path.StartsWith(Root,StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException();
        return Task.Run(()=>DirectZip.Send(rc,path,folder,report,token));
    }
}

public partial class ProviderCard
{
    CancellationTokenSource? sending;
    async void SendZip(object sender,RoutedEventArgs e)
    {
        if(Spec.Type=="mega"){SendMegaDirect();return;} if(Spec.Type=="terabox"){await SendTera();return;}
        if (sending!=null)
        {
            if(MessageBox.Show(Host,"Interromper o envio ou a conferência? O original será mantido. Confira o destino antes de tentar de novo.",
                "FraDrive",MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)==MessageBoxResult.Yes)
                sending.Cancel();
            return;
        }
        if(busy || Spec.Type!="drive" || engine is not {Writable:true,Alive:true} current)return;
        var open=new OpenFileDialog {Title="Selecione um ZIP pronto no computador ou na rede",Filter="Arquivo ZIP|*.zip",CheckFileExists=true};
        if(open.ShowDialog(Host)!=true || current!=engine || busy)return;
        var folder=DirectZip.Folder();
        if(MessageBox.Show(Host,$"Enviar {Path.GetFileName(open.FileName)} para {Profile.Name} ({Preferred})?\n\nMeu Drive / {folder}\n\nO arquivo será lido diretamente da origem. Mantenha o computador e a origem disponíveis até o fim da conferência.",
            "FraDrive • Envio direto",MessageBoxButton.YesNo,MessageBoxImage.Question)!=MessageBoxResult.Yes || current!=engine || busy)return;
        using var cancel=new CancellationTokenSource();
        sending=cancel;
        busy=true;
        Refresh();
        ZipButton.Content="Cancelar";
        ZipButton.ToolTip="Interromper envio ou conferência";
        Location.Text="Preparando ZIP…";
        Uploads=1;
        string message;
        try
        {
            await current.UploadZip(open.FileName,folder,new Progress<string>(s=>{
                if(sending==cancel)Location.Text=s;
            }),cancel.Token);
            message="ZIP enviado e conferido (tamanho e MD5).";
        }
        catch(OperationCanceledException) when(cancel.IsCancellationRequested){message="Operação cancelada. O envio provisório pode aparecer como .fradrive-incomplete-. Preserve o original.";}
        catch(InsufficientCloudSpaceException){message="Envio não iniciado. Falta espaço no Google Drive para este ZIP.";}
        catch(UnknownCloudSpaceException){message="Envio não iniciado. Não foi possível verificar o espaço livre no Google Drive.";}
        catch(InvalidDataException){message="ZIP vazio, incompleto ou inválido. Aguarde o fim da compactação.";}
        catch(InvalidOperationException){message="Escolha o ZIP fora da unidade montada e confira a conexão.";}
        catch {message="Envio ou integridade sem confirmação. Preserve o original. Arquivos .fradrive-incomplete- ainda não foram publicados com o nome final. Confira a pasta antes de tentar outra vez.";}
        finally
        {
            busy=false;
            sending=null;
            ZipButton.Content="Enviar ZIP";
            ZipButton.ToolTip="Enviar sem copiar o ZIP para o cache de C:";
            Uploads=0;
            Refresh();
            if(engine==current)_=Capacity(current);
        }
        Changed?.Invoke(message+" "+folder);
        if(Host.IsVisible)MessageBox.Show(Host,message+"\n\nMeu Drive / "+folder,"FraDrive • Envio direto");
    }
}
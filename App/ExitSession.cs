using System.Windows;
using FraDrive.Core;

namespace FraDrive;

public partial class Dashboard
{
    bool quitting;
    bool restoring;
    void Waiting(string message)
    {
        tray.Text="FraDrive • "+message;
        Hint.Text=message;
    }

    async void Quit()
    {
        if (quitting) return;
        quitting=true;
        try
        {
            foreach(var c in extras.ToArray()) c.EndDialog();
            while (busy || restoring || extras.Any(c=>c.Working))
            {
                Waiting("Aguardando operação para sair");
                await Task.Delay(400);
                foreach(var c in extras.ToArray()) c.EndDialog();
            }
            if (engine!=null) await Unmount();
            if (Mega?.Active==true) Mega.Disconnect();
            if(engine!=null || Mega?.Active==true) throw new InvalidOperationException();
            var mounted=extras.Where(c=>c.Mounted).ToArray();
            IsEnabled=false;
            if(standard && !readOnlyCatalog && mounted.Length>0)
                UnitStore.Save(extras.Select(c=>c.Profile.Type=="mega"?c.Profile:c.Profile.RememberMount(c.Mounted,c.CurrentEngine?.GoogleRenewal)).ToList());
            Hide();
            Waiting("Desmontando unidades");
            int cycles=0;
            while(mounted.Any(c=>c.Mounted))
            {
                foreach(var c in mounted.Where(c=>c.Mounted))
                    await c.Disconnect(exiting:true);
                if(!mounted.Any(c=>c.Mounted)) break;
                Waiting("Aguardando arquivos e transferências");
                if(cycles++==0)
                    tray.ShowBalloonTip(5000,"FraDrive","Feche os arquivos em uso. O FraDrive sairá após concluir as transferências. Abra o painel para cancelar a saída.",System.Windows.Forms.ToolTipIcon.Info);
                await Task.Delay(2000);
                if(IsVisible) throw new OperationCanceledException();
            }
            Mega?.Close();
            exit=true;
            ScheduleUpdate();
            Close();
        }
        catch(Exception ex)
        {
            quitting=false;
            IsEnabled=true;
            Restore();
            if(standard && !readOnlyCatalog) Persist();
            Waiting(ex is OperationCanceledException ? "Saída cancelada. Confira as unidades." : "Saída pendente. Confira o perfil e as unidades.");
        }
    }

    async Task RestoreSession()
    {
        var pending=extras.Select(c=>(card:c,p:c.Profile)).Where(t=>t.p.ResumeOnOpen && t.p.Type!="mega").ToArray();
        if(pending.Length==0)return;
        restoring=true;
        IsEnabled=false;
        var manual=new List<string>();
        try
        {
            foreach(var (card,p) in pending) card.Profile=p.ClearMount();
            UnitStore.Save(Profiles());
            foreach(var (card,p) in pending)
            {
                if(p.Provider().EndpointRequired && Reconnect.Exists(p.Id)) continue;
                if(p.Type!="drive" || p.GoogleIdentity==null || p.Write && p.ResumeGoogle==null)
                { manual.Add(p.Name);continue; }
                MountEngine? m=null;
                try
                {
                    if(StartupPolicy.Occupied(p.Letter,Environment.GetLogicalDrives())) throw new IOException();
                    var client=UnitStore.Client(p);
                    m=new MountEngine();
                    if(p.Write)
                        await m.StartGoogleWrite(client,p.GoogleIdentity,p.Letter,speeds[p.Bandwidth],buffers[p.Buffer],p.ResumeGoogle);
                    else
                    {
                        using var a=new DriveAccount(client);
                        await a.Connect(false,p.GoogleIdentity);
                        var folder=new Folder(p.FolderIds?.LastOrDefault()??"root",p.FolderNames?.LastOrDefault()??"Meu Drive");
                        await m.Start(await a.Credentials(),folder,p.Letter,speeds[p.Bandwidth],buffers[p.Buffer]);
                    }
                    card.Attached(m,p.Letter+":");
                    m=null;
                }
                catch { manual.Add(p.Name); }
                finally { m?.Dispose(); }
            }
            if(manual.Count>0)
            {
                var msg="Confira a letra ou autorize novamente: "+string.Join(", ",manual);
                Hint.Text=msg;
                LogEvent(msg);
                tray.ShowBalloonTip(5000,"FraDrive",msg,System.Windows.Forms.ToolTipIcon.Info);
            }
        }
        catch { Hint.Text="Confira as configurações para retomar a sessão."; }
        finally { restoring=false; IsEnabled=true; }
    }
}

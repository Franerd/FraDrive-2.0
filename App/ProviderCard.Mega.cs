using System.Windows;
using FraDrive.Core;

namespace FraDrive;

public partial class ProviderCard
{
    MegaSession? megaSession;
    bool megaRecoveryPending;
    int megaFailures,megaQuietPolls,megaCycles;
    DateTime megaRetry;
    internal bool RememberMega(MountEngine current,bool persist)
    {
        megaSession=current.MegaSession;
        try{
            if(persist&&megaSession!=null){MegaSessionStore.Save(Profile.Id,megaSession);Profile=Profile with {ResumeOnOpen=true};}
            else {MegaSessionStore.Forget(Profile.Id);Profile=Profile with {ResumeOnOpen=false};}
            return true;
        }catch{Profile=Profile with {ResumeOnOpen=false};return false;}
    }
    void ResumeMega()
    {
        if(Spec.Type!="mega"||!Profile.ResumeOnOpen)return;
        try{if(!MegaSessionStore.Exists(Profile.Id))return;megaSession=MegaSessionStore.Read(Profile.Id,Profile.User);megaRecoveryPending=megaSession!=null;megaRetry=DateTime.UtcNow;}
        catch{megaRecoveryPending=false;Location.Text="Sessão MEGA indisponível. Autorize novamente.";}
    }
    void MegaManual()
    { megaCycles=0;
        megaRecoveryPending=false;megaFailures=megaQuietPolls=0;
    }
    void MegaAttached(MountEngine current)
    {
        if(Spec.Type!="mega")return;
        megaSession=current.MegaSession;
        megaRecoveryPending=false;megaFailures=megaQuietPolls=0;
    }
    void MegaDetached(bool exiting)
    {
        if(Spec.Type!="mega")return;
        MegaManual();
        if(!exiting){Profile=Profile with {ResumeOnOpen=false};Host.Persist();}
    }
    async Task<bool> PollMega()
    {
        if(Spec.Type!="mega")return false;
        if(busy||polling)return true;
        if(engine==null){
            if(megaRecoveryPending && !Active&&DateTime.UtcNow>=megaRetry)await RestoreMega();
            return megaRecoveryPending;
        }
        var current=engine;
        if(current.MegaTransferRestricted&&current.Alive){Speed=0;Location.Text=current.MegaTransferNotice;return true;}
        if(current.MegaSession==null)return false;
        polling=true;
        try{
            bool uncertain=!current.Alive||await current.MegaTransportUncertain();
            if(!uncertain){megaQuietPolls=0;var pending=await current.Pending(true);if(pending.Count==0&&pending.Errors==0)megaCycles=0;return false;}
            megaSession=current.MegaSession;
            if(megaCycles>=MegaRecoveryPolicy.MaxAttempts){Location.Text="Recuperação pendente • reconecte manualmente";return true;} Speed=0;
            if(!current.Alive)Location.Text="MEGA interrompido • recuperando fila";
            else {
                Location.Text="Confirmação incerta • feche os arquivos para retomar";
                if(DateTime.UtcNow<megaRetry||!await current.MegaCanRemount()){megaQuietPolls=0;return true;}
                if(++megaQuietPolls<2)return true;
            }
            if(DateTime.UtcNow<megaRetry)return true;
            busy=true;
            try{
                Location.Text="Recuperando MEGA • preservando cache";
                ProviderSwitch.IsEnabled=ProviderGear.IsEnabled=OpenButton.IsEnabled=false;
                // Never kill a running motor automatically. Stop verifies exit and
                // drive removal before releasing the account-specific cache lock.
                await current.Stop(_=>true);megaCycles++;
                engine=null;Uploads=0;Speed=0;
                megaRecoveryPending=true;megaFailures=megaQuietPolls=0;megaRetry=DateTime.UtcNow.AddSeconds(2);
                Refresh();Location.Text="Fila preservada • remontagem pendente";
                Changed?.Invoke(Profile.Name+" • fila preservada; remontando");
            }catch{
                megaRetry=DateTime.UtcNow.AddSeconds(10);megaQuietPolls=0;
                Location.Text="Aguardando desmontagem segura • cache preservado";
            }finally{busy=false;ProviderSwitch.IsEnabled=true;ProviderGear.IsEnabled=!Active;OpenButton.IsEnabled=engine?.Alive==true;}
            return true;
        }catch{
            Speed=0;
            Location.Text="Sem resposta do MEGA • cache preservado";
            return true;
        }finally{polling=false;}
    }
    async Task RestoreMega()
    {
        if(megaSession==null||!MegaSettings.MatchesProfile(Profile.User,megaSession.Email)){
            megaRecoveryPending=false;Location.Text="Autorize novamente • fila preservada";return;
        }
        if(StartupPolicy.Occupied(Profile.Letter,Environment.GetLogicalDrives())){
            megaRetry=DateTime.UtcNow.AddSeconds(10);Location.Text="Letra ocupada • aguardando "+Preferred;return;
        }
        busy=true;
        MountEngine? candidate=null;
        try{
            Refresh();Location.Text="Remontando MEGA • recuperando fila";
            candidate=new MountEngine();
            await candidate.StartMegaSession(megaSession,Profile.Letter,Profile.Write);
            busy=false;Attached(candidate,Profile.Letter+":");candidate=null;
            Changed?.Invoke(Profile.Name+" • remontado; conferindo fila");
        }catch(Exception ex){
            megaFailures++;
            if(ex is MegaLoginException && candidate?.MegaTransferNotice is string limitNotice){megaRecoveryPending=false;Location.Text=limitNotice;return;}
            if(megaFailures>=MegaRecoveryPolicy.MaxAttempts || ex is MegaLoginException or ArgumentException or InvalidDataException)megaRecoveryPending=false;
            megaRetry=DateTime.UtcNow+MegaRecoveryPolicy.Delay(megaFailures);
            Location.Text=megaRecoveryPending?"Aguardando conexão • fila preservada":"Remontagem pendente • conecte novamente";
        }finally{
            candidate?.Dispose();busy=false;ProviderSwitch.IsEnabled=true;ProviderGear.IsEnabled=!Active;OpenButton.IsEnabled=engine?.Alive==true;
        }
    }
}

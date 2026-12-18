using System.Windows;
using FraDrive.Core;
namespace FraDrive;
public partial class Dashboard
{
    bool standard,readOnlyCatalog;
    ProviderCard? googleTarget;
    List<UnitProfile> Profiles(ProviderCard? except=null)=>extras.Where(c=>c!=except).Select(c=>c.Profile).ToList();
    internal bool CanUse(ProviderCard card,char letter)=>extras.All(c=>c==card||c.Profile.Letter!=letter);
    void LoadUnits(Task<List<UnitProfile>?>? catalog)
    {
        try
        {
            var existing = catalog != null ? catalog.GetAwaiter().GetResult() :
                UnitStore.HasCatalog ? UnitStore.Load() : null;
            if (existing == null || existing.Any(u=>u.Id=="primary" && u.Type=="drive"))
            {
                try
                {
                    if (LocalSession.MigrateDesktop(DriveAccount.Home))
                        Hint.Text="Cliente Google protegido pelo Windows. O JSON antigo permanece em FraDrive2Dev. Guarde-o em local seguro.";
                }
                catch { Hint.Text="Não foi possível proteger o cliente antigo. Importe um JSON válido na unidade Google."; }
            }
            foreach(var u in existing ?? UnitStore.Load()) AddCard(u);
        }
        catch {readOnlyCatalog=true;Hint.Text="Não foi possível abrir as configurações. Os dados foram preservados. Confira o perfil do Windows.";}
    }
    ProviderCard AddCard(UnitProfile profile)
    {
        var card=new ProviderCard(profile,this);
        card.Changed+=msg=>{Hint.Text=msg;UpdatePanel();LogEvent(msg);};
        extras.Add(card);
        Cards.Children.Add(card);
        lastLayout=null;
        return card;
    }
    internal void Edit(ProviderCard? card)
    {
        if(readOnlyCatalog||busy||card?.Active==true||googleTarget!=null)return;
        var edit=new UnitEditor(this,card?.Profile,Profiles(card));
        if(edit.ShowDialog()!=true || card?.Active==true)return;
        var next=edit.Result;
        try
        {
            var list=Profiles();
            if(card==null)list.Add(next!);
            else if(next==null)list.Remove(card.Profile);
            else list[list.IndexOf(card.Profile)]=next;
            UnitStore.Save(list);
            if(card!=null && card.Spec.EndpointRequired && (next==null || next.Write!=card.Profile.Write))
            {
                try{Reconnect.Set(card.Profile.Id,null);}
                catch{MessageBox.Show(this,"Não foi possível remover a credencial local. Confira a reconexão na bandeja.");}
            }
        }
        catch {MessageBox.Show(this,"Falha ao salvar. Verifique o acesso ao perfil do Windows.");return;}
        if(next==null && card!=null)
        {
            extras.Remove(card);Cards.Children.Remove(card); if(card.Spec.Type=="mega")try{MegaSessionStore.Forget(card.Profile.Id);}catch{MessageBox.Show(this,"Não foi possível apagar a sessão MEGA protegida.");}
            if(card.Spec.Type=="drive")
            {
                try
                {
                    var client=UnitStore.Client(card.Profile);
                    if(File.Exists(client))
                    {
                        var id=GoogleProfile.DesktopId(LocalSession.Client(client));
                        try{LocalSession.Forget(id);}catch(DirectoryNotFoundException){}
                        if(client.EndsWith(".dpapi")) File.Delete(client);
                    }
                }
                catch {MessageBox.Show(this,"Unidade removida. Confira a autorização na sua conta Google.");}
            }
            Hint.Text=card.Profile.Name+" removida do painel.";
        }
        else if(next!=null)
        {
            if(card==null)card=AddCard(next);else card.Apply(next);
            Hint.Text=next.Name+" salva. Use a chave para conectar ou a engrenagem para editar.";
        }
        lastLayout=null;Search.Clear();Filter(All,new RoutedEventArgs());
        if(edit.ConnectNow)card!.Configure(this,new RoutedEventArgs());
    }
    internal void Persist()
    {
        try{UnitStore.Save(Profiles());}
        catch{MessageBox.Show(this,"Falha ao salvar as preferências da unidade.");}
    }
    internal void OpenGoogle(ProviderCard card)
    {
        if(busy||googleTarget!=null)return;
        googleTarget=card;
        var p=card.Profile;
        account.Dispose();account=new DriveAccount(UnitStore.Client(p));
        online=false;loading=true;Folders.ItemsSource=null;loading=false;
        path.Clear();path.Add(new("root","Meu Drive"));
        GoogleMode.SelectedIndex=p.Write?1:0;
        Bandwidth.SelectedIndex=p.Bandwidth;Buffer.SelectedIndex=p.Buffer;
        Letters();Letter.SelectedItem=card.Preferred;
        Page.IsEnabled=false;Overlay.Visibility=Visibility.Visible;
        DialogTitle.Text="GOOGLE DRIVE  /  "+p.Name;
        Hint.Text="Confira o modo, a letra e os limites antes de autorizar o Google.";
        State();

    }
}

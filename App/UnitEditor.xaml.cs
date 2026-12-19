using System.Windows;
using System.Windows.Controls;
using FraDrive.Core;
namespace FraDrive;

public partial class UnitEditor:Window
{
    readonly UnitProfile? original;
    readonly List<UnitProfile> others;
    StorageProvider? selected;
    internal UnitProfile? Result;
    internal bool ConnectNow;
    internal UnitEditor(Window owner,UnitProfile? unit,List<UnitProfile> remaining)
    {
        original=unit; others=remaining;
        InitializeComponent();
        Owner=owner; Icon=owner.Icon;
        Title=unit==null?"Adicionar unidade":"Editar unidade";
        foreach(var spec in UnitProfile.Providers)
        {
            if(unit!=null && spec.Type!=unit.Type) continue;
            var b=new Button{Content=spec.Name,Margin=new Thickness(3),MinHeight=44};
            if(unit==null)b.Click+=(_,_)=>Choose(spec,b);
            Choices.Children.Add(b);
            if(unit!=null){RemoveUnit.Visibility=Visibility.Visible;Choose(spec,b);}
        }
    }
    void Choose(StorageProvider spec,Button button)
    {
        selected=spec;AccessMode.SelectedIndex=original?.Write==true?1:0;
        foreach(Button b in Choices.Children)
            if(b==button)b.Background=(System.Windows.Media.Brush)FindResource("Prism");
            else b.ClearValue(BackgroundProperty);
        Fields.Visibility=SaveOnly.Visibility=SaveConnect.Visibility=Visibility.Visible;
        string name=spec.Name;
        for(int n=2;others.Any(u=>u.Name.Equals(name,StringComparison.OrdinalIgnoreCase));n++) name=spec.Name+" "+n;
        UnitName.Text=original?.Name??name;
        var occupiedDrives = Environment.GetLogicalDrives();
        var free=Enumerable.Range('D',23).Select(x=>(char)x).Where(c=>others.All(u=>u.Letter!=c) &&
            (original?.Letter==c || !occupiedDrives.Contains(c+@":\"))).ToArray();
        UnitLetter.ItemsSource=free.Select(c=>c+":").ToArray();
        UnitLetter.SelectedIndex=Math.Max(0,Array.IndexOf(free,original?.Letter??spec.Letter));
        Error.Text=free.Length==0?"Nenhuma letra disponível.":"";
        UnitName.Focus(); UnitName.SelectAll();
    }
    void Save(object sender,RoutedEventArgs e)
    {
        if(selected==null || UnitLetter.SelectedItem is not string letter)return;
        var next=(original??new UnitProfile(Guid.NewGuid().ToString("N"),selected.Type,"",letter[0]))
            with { Name=UnitName.Text.Trim(),Letter=letter[0],Write=AccessMode.SelectedIndex==1,AccessVersion=1 };
        next=next.AfterEdit(original); try { UnitProfile.Validate([..others,next]); }
        catch(InvalidDataException ex){Error.Text=ex.Message;return;}
        Result=next;ConnectNow=sender==SaveConnect;DialogResult=true;
    }
    void Remove(object sender,RoutedEventArgs e)
    {
        var extra = original?.Type == "drive"
            ? "\n\nExcluir a unidade não revoga o acesso no Google. Para revogá-lo, abra as conexões da Conta Google e confira o projeto. A remoção pode afetar outras unidades do mesmo projeto." : original?.Type == "onedrive"
            ? "\n\nA autorização do rclone continua na Microsoft. Revogá-la na conta Microsoft pode afetar outras unidades e aplicativos que usam o mesmo acesso." : "";
        if(MessageBox.Show(this,$"Excluir a configuração de {original!.Name}? Os arquivos remotos e o cache local serão preservados. Confira se há envios pendentes antes de continuar."+extra,
            "Excluir unidade",MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)==MessageBoxResult.Yes) DialogResult=true;
    }
}
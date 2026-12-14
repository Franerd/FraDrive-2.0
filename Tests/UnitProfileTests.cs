using FraDrive.Core;
using Xunit;
namespace FraDrive.Tests;
public class UnitProfileTests
{
    static UnitProfile New(string type,string name,char letter)=>new(Guid.NewGuid().ToString("N"),type,name,letter);
    [Fact] public void EmptyCatalog()=>UnitProfile.Validate([]);
    [Theory]
    [InlineData("drive")][InlineData("onedrive")][InlineData("mega")]
    [InlineData("terabox")][InlineData("webdav")][InlineData("s3")]
    public void SeparateAccounts(string type)
    {
        var first=New(type,"Pessoal",'G');
        var second=New(type,"Projetos",'H');
        UnitProfile.Validate([first,second]);
        var saved=System.Text.Json.JsonSerializer.Serialize(new[]{first,second});
        var units=System.Text.Json.JsonSerializer.Deserialize<UnitProfile[]>(saved)!;
        Assert.Equal(first,units[0]);
        Assert.Equal(second,units[1]);
        Assert.Throws<InvalidDataException>(()=>UnitProfile.Validate([first,second with{Id=first.Id}]));
        Assert.Throws<InvalidDataException>(()=>UnitProfile.Validate([first,second with{Name=" pessoal "}]));
        Assert.Throws<InvalidDataException>(()=>UnitProfile.Validate([first,second with{Letter='G'}]));
    }
    [Theory]
    [InlineData("../file","drive")][InlineData("primary","webdav")][InlineData("webdav","s3")]
    public void RejectForeignKeys(string id,string type)=>Assert.Throws<InvalidDataException>(()=>UnitProfile.Validate([new(id,type,"Teste",'R')]));
    [Fact] public void Legacy()=>UnitProfile.Validate([new("primary","drive","Google",'G'),new("secondary","drive","Outro",'H'),new("webdav","webdav","WebDAV",'R'),new("s3","s3","Bucket",'S')]);
}
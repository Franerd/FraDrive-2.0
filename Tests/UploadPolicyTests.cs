using FraDrive.Core;
using System.Text.Json;
using Xunit;

public class UploadPolicyTests
{
    [Theory]
    [InlineData(true,false,false,true,2)]
    [InlineData(true,false,false,false,2)]
    [InlineData(true,false,false,null,2)]
    [InlineData(true,false,true,true,2)]
    [InlineData(true,true,true,true,3)]
    [InlineData(true,true,false,true,3)]
    [InlineData(false,false,false,true,2)]
    public void SafeModes(bool enabled,bool full,bool previous,bool? capable,int expected)
        => Assert.Equal(expected,UploadPolicy.Mode(UploadPolicy.Select(enabled,full,previous,capable)));

    [Theory]
    [InlineData("{}",null)]
    [InlineData("null",null)]
    [InlineData("{\"Features\":{\"PutStream\":\"true\"}}",null)]
    [InlineData("{\"Features\":{\"PutStream\":false}}",false)]
    [InlineData("{\"Features\":{\"PutStream\":true}}",true)]
    public void ExplicitCapabilityOnly(string json,bool? expected)
    {
        using var info=JsonDocument.Parse(json);
        Assert.Equal(expected, UploadPolicy.PutStream(info.RootElement));
    }

    [Theory]
    [InlineData("vfs")]
    [InlineData("vfsMeta")]
    public void Residue(string part)
    {
        var root=Directory.CreateTempSubdirectory();
        try
        {
            var folder=root.CreateSubdirectory(part).CreateSubdirectory("volume");
            File.WriteAllText(Path.Combine(root.FullName,"session.lock"),"");
            Assert.False(UploadPolicy.HasFiles(root.FullName));
            File.WriteAllText(Path.Combine(folder.FullName,"pending"),"");
            Assert.True(UploadPolicy.HasFiles(root.FullName));
        }
        finally { root.Delete(true); }
    }

    [Theory]
    [InlineData(12,-1,12,false)]
    [InlineData(12,1024,12,false)]
    [InlineData(1024,1024,12,false)]
    [InlineData(1024,1024,1024,true)]
    [InlineData(0,0,0,true)]
    public void CompletionRequiresExpectedSize(long bytes,long expected,long remote,bool complete)
        => Assert.Equal(complete,UploadPolicy.Completed(bytes,expected,remote));

    [Fact] public void QueueOptionsRoundTrip()
    {
        var root=Directory.CreateTempSubdirectory();
        try
        {
            var file=Path.Combine(root.FullName,"options.json");
            Assert.Equal(QueueOptions.Default,QueueOptions.Load(file));
            var valid=new QueueOptions(10,25,15);
            valid.Save(file);
            Assert.Equal(valid,QueueOptions.Load(file));
            Assert.Throws<InvalidDataException>(()=>new QueueOptions(0,0,-1).Save(file));
            Assert.Equal(valid,QueueOptions.Load(file));
            File.WriteAllText(file,"{");
            Assert.Equal(QueueOptions.Default,QueueOptions.Load(file));
        }
        finally { root.Delete(true); }
    }
}

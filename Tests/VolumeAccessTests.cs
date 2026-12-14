using FraDrive.Core;
using System.Text.Json;
using Xunit;
namespace FraDrive.Tests;
public class VolumeAccessTests
{
    [Theory]
    [InlineData("drive",false)][InlineData("terabox",false)]
    [InlineData("s3",true)][InlineData("webdav",true)]
    [InlineData("onedrive",true)][InlineData("mega",true)]
    public void Upgrade(string provider,bool stillWrite)
    {
        var old=JsonSerializer.Deserialize<UnitProfile>($$"""{"Id":"{{Guid.NewGuid():N}}","Name":"QA","Type":"{{provider}}","Letter":"G","Write":true}""")!;
        Assert.Equal(stillWrite,old.UpgradeAccess().Write);
        Assert.False(new UnitProfile(old.Id,provider,"QA",'G').UpgradeAccess().Write);
        Assert.True((old.UpgradeAccess() with {Write=true}).UpgradeAccess().Write);
    }
    [Fact] public void RootCache()
    {
        Assert.NotEqual(VolumeAccess.TeraRootCache("21"),WriteCache.DirectoryFor("terabox","21"));
        Assert.NotEqual(VolumeAccess.TeraRootCache("21"),VolumeAccess.TeraRootCache("22"));
    }
    [Theory]
    [InlineData("{\"errno\":0,\"uk\":123}","123")]
    [InlineData("{\"errno\":0,\"data\":{\"uk\":\"123\"}}","123")]
    [InlineData("{\"errno\":-1,\"uk\":123}",null)]
    [InlineData("{\"errno\":0,\"uk\":0}",null)]
    [InlineData("{\"errno\":0}",null)]
    public void Account(string json,string? expected)
    {
        using var doc=JsonDocument.Parse(json);
        Assert.Equal(expected,VolumeAccess.TeraAccount(doc.RootElement));
    }
}
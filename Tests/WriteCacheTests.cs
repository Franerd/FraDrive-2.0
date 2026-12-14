using FraDrive.Core;
using Xunit;

public class WriteCacheTests
{
    [Fact] public void AccountFolderAndProviderCannotShareQueues()
    {
        Assert.NotEqual(WriteCache.DirectoryFor("terabox","123"),WriteCache.DirectoryFor("terabox","124"));
        Assert.Throws<ArgumentException>(()=>WriteCache.DirectoryFor("terabox","0"));
        var a=WriteCache.DirectoryFor("drive","account","client","folder");
        Assert.Equal(a,WriteCache.DirectoryFor("drive","account","client","folder"));
        Assert.NotEqual(a,WriteCache.DirectoryFor("drive","other","client","folder"));
        Assert.NotEqual(a,WriteCache.DirectoryFor("drive","account","client","elsewhere"));
        Assert.NotEqual(a,WriteCache.DirectoryFor("onedrive","account","client","folder"));
        Assert.DoesNotContain("account",Path.GetFileName(a));
    }

    [Fact] public void UnambiguousParts()
    {
        Assert.NotEqual(WriteCache.DirectoryFor("webdav","ab","c"),WriteCache.DirectoryFor("webdav","a","bc"));
        Assert.NotEqual(WriteCache.DirectoryFor("s3","a","b","one","region"),WriteCache.DirectoryFor("s3","a","b","two","region"));
    }

    [Theory]
    [InlineData("terabox","no-stable-id")]
    [InlineData("drive","")]
    [InlineData("../","id")]
    [InlineData("onedrive"," ")]
    public void RejectMissingOrUnverifiedIdentity(string type,string id) =>
        Assert.Throws<ArgumentException>(()=>WriteCache.DirectoryFor(type,id));
}
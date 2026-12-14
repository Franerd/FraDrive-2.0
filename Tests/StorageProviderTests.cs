using FraDrive.Core;
using Xunit;

public class StorageProviderTests
{
    [Theory]
    [InlineData("onedrive","lab:")]
    [InlineData("terabox","lab:")]
    [InlineData("webdav","lab:")]
    [InlineData("s3","lab:lab-bucket")]
    public void IsolatedReadOnly(string type,string remote)
    {
        var provider = StorageProvider.Additional.Single(x=>x.Type==type);
        var cmd = provider.Mount(provider.Letter,"lab-bucket");
        Assert.Equal(remote,cmd[1]);
        Assert.Equal(provider.Letter+":",cmd[2]);
        Assert.Contains("--read-only",cmd);
        Assert.Contains("--network-mode",cmd);
        Assert.Equal("NUL",cmd[Array.IndexOf(cmd,"--config")+1]);
        Assert.DoesNotContain("--no-check-certificate",cmd);
    }

    [Theory]
    [InlineData("http://example.org")]
    [InlineData("https://user:secret@example.org/")]
    [InlineData("https://example.org/?signed=data")]
    [InlineData("file:///C:/")]
    public void RejectUnsafeUrl(string url) => Assert.Throws<ArgumentException>(()=>StorageProvider.Https(url));

    [Theory]
    [InlineData("../bucket")]
    [InlineData("bucket/path")]
    [InlineData("")]
    [InlineData("bucket:remote")]
    public void RejectInvalidBucket(string name) =>
        Assert.Throws<ArgumentException>(()=>StorageProvider.Additional.Single(x=>x.Type=="s3").Mount('S',name));

    [Theory]
    [InlineData(3,"directory not found")]
    [InlineData(1,"NoSuchBucket")]
    public void MissingBucketNeedsReview(int code,string error)
    {
        var result=StorageProvider.ProbeFailure("s3",code,error);
        Assert.IsType<MissingBucketException>(result);
        Assert.False(StartupPolicy.Retry(result));
    }

    [Theory]
    [InlineData("403 AccessDenied")]
    [InlineData("SignatureDoesNotMatch")]
    [InlineData("InvalidAccessKeyId")]
    public void DenialTakesPriorityOverMissingBucket(string error) =>
        Assert.IsType<UnauthorizedAccessException>(StorageProvider.ProbeFailure("s3",3,error));

    [Fact]
    public void TemporaryOutageStillRetries() =>
        Assert.True(StartupPolicy.Retry(StorageProvider.ProbeFailure("s3",1,"timeout")));

    [Fact]
    public void PreservesPath() => Assert.Equal("https://server.example/dav/files/", StorageProvider.Https("https://server.example/dav/files/"));
}
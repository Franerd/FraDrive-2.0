using FraDrive.Core;
using Xunit;

public class MegaTests
{
    [Theory]
    [InlineData(null, true)]
    [InlineData("", true)]
    [InlineData(" User@example.org ", true)]
    [InlineData("other@example.org", false)]
    public void AccountBindingMatchesCache(string? saved, bool allowed)
    {
        const string email="user@example.org";
        Assert.Equal(allowed, MegaSettings.MatchesProfile(saved,email));
        if (!string.IsNullOrWhiteSpace(saved))
            Assert.Equal(allowed, MegaSettings.CacheFor(saved)==MegaSettings.CacheFor(email));
    }

    [Fact]
    public void ExplicitWriteUsesCacheAndNetwork()
    {
        var cache = MegaSettings.CacheFor("test@example.org");
        var args = MegaSettings.Arguments('N', cache);
        Assert.DoesNotContain("--read-only", args);
        Assert.Contains("--network-mode", args);
        Assert.Equal(cache, args[Array.IndexOf(args, "--cache-dir") + 1]);
        Assert.Equal("writes", args[Array.IndexOf(args, "--vfs-cache-mode") + 1]);
        Assert.Equal("1s", args[Array.IndexOf(args, "--vfs-write-back") + 1]);
        Assert.DoesNotContain("--mega-hard-delete", args);
    }

    [Fact]
    public void CacheDoesNotIncludeAddressAndIsStable()
    {
        var path = MegaSettings.CacheFor("hello@example.org");
        Assert.DoesNotContain("hello", path);
        Assert.Equal(path, MegaSettings.CacheFor(" HELLO@example.org "));
        Assert.NotEqual(path, MegaSettings.CacheFor("another@example.org"));
    }
    [Theory]
    [InlineData("")]
    [InlineData("012345")]
    public void SupportsOptionalTwoFactor(string otp)
    {
        MegaSettings.Validate("account@example.org", "synthetic", otp, 'M', ["C:\\"]);
        var args = MegaSettings.Arguments('M');
        Assert.Contains("--read-only", args);
        Assert.Contains("--network-mode", args);
        Assert.Contains("M:", args);
        Assert.Equal("NUL", args[Array.IndexOf(args, "--config") + 1]);
        Assert.Equal("off", args[Array.IndexOf(args, "--vfs-cache-mode") + 1]);
    }

    [Theory]
    [InlineData("invalid", "test", "")]
    [InlineData("user@example.org", "", "")]
    [InlineData("user@example.org", "x\nx", "")]
    [InlineData("user@example.org", "test", "12x456")]
    public void InvalidLogin(string email, string password, string otp) =>
        Assert.Throws<ArgumentException>(() => MegaSettings.Validate(email,password,otp,'M',[]));

    [Fact] public void Occupied() => Assert.Throws<IOException>(() =>
        MegaSettings.Validate("user@example.org","test","",'M',["m:\\"]));

    [Theory]
    [InlineData("User blocked", MegaLoginFailure.Blocked)]
    [InlineData("Object (typically, node or user) not found", MegaLoginFailure.NotFound)]
    [InlineData("Multi-factor authentication required", MegaLoginFailure.TwoFactor)]
    [InlineData("Rate limit reached", MegaLoginFailure.Throttled)]
    [InlineData("context deadline exceeded", MegaLoginFailure.Network)]
    [InlineData("unexpected response", MegaLoginFailure.Rejected)]
    public void CategorizeWithoutEcho(string reason, MegaLoginFailure expected)
    {
        var category = MegaLogin.Classify("Failed to create file system: couldn't login: " + reason + " sample-private");
        Assert.Equal(expected, category);
        Assert.DoesNotContain("sample-private", MegaLogin.Describe(category));
    }

    [Fact]
    public void DoNotMisclassifyAnUnrelatedFileError() =>
        Assert.Equal(MegaLoginFailure.Unknown, MegaLogin.Classify("ERROR: user blocked.txt not found"));
}

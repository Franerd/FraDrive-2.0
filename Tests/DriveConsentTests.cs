using FraDrive.Core;
using Xunit;

public class DriveConsentTests
{
    [Theory]
    [InlineData(".file")]
    [InlineData(".readonly")]
    [InlineData(".metadata.readonly")]
    public void RejectLimited(string suffix) => Assert.False(DriveConsent.Full(DriveConsent.Scope+suffix));

    [Fact]
    public void FullScopeMustBeAnExactToken()
    {
        Assert.True(DriveConsent.Full("openid "+DriveConsent.Scope+" email"));
        Assert.False(DriveConsent.Full("x"+DriveConsent.Scope));
    }

    [Theory]
    [InlineData(null, "first", true)]
    [InlineData("one", "one", true)]
    [InlineData("one", "two", false)]
    [InlineData("one", "ONE", false)]
    [InlineData(null, null, false)]
    [InlineData("one", " ", false)]
    [InlineData("", "two", false)]
    public void ValidateAccountBeforeSaving(string? expected, string? actual, bool accept)
    {
        if (accept) Assert.Equal(actual, DriveConsent.RequireIdentity(expected,actual));
        else Assert.Throws<UnauthorizedAccessException>(() => DriveConsent.RequireIdentity(expected,actual));
    }

    [Fact]
    public void VerifyCallback()
    {
        string state=new('a',64);
        Assert.True(DriveConsent.Matches(state,state,"code"));
        Assert.False(DriveConsent.Matches(state,state+"x","code"));
        Assert.False(DriveConsent.Matches(state,state,null));
    }

    [Fact]
    public void PkceVector() => Assert.Equal("E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM",
        DriveConsent.Challenge("dBjftJeZ4CVP-mB92K27uhbUJU1p1r_wW1gFWFOEjXk"));

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void CallbackPage(bool accepted)
    {
        var utf8 = System.Text.Encoding.UTF8;
        var sections = utf8.GetString(ConsentPage.Response(accepted)).Split("\r\n\r\n", 2);
        Assert.StartsWith(accepted ? "HTTP/1.1 200" : "HTTP/1.1 400", sections[0]);
        Assert.Contains("Cache-Control: no-store", sections[0]);
        Assert.Contains($"Content-Length: {utf8.GetByteCount(sections[1])}", sections[0]);
        Assert.Contains("Ctrl + W", sections[1]);
        Assert.DoesNotContain("<button", sections[1]);
        Assert.Contains("Referrer-Policy: no-referrer", sections[0]);
        Assert.Equal(accepted, sections[1].Contains("location.replace(site)"));
        Assert.Equal(accepted, sections[1].Contains("https://fradrive.fracommander.uk/autorizado/"));
        Assert.DoesNotContain("location.search", sections[1]);
        Assert.Equal(accepted, sections[1].Contains("setTimeout("));
        Assert.Equal(accepted, sections[1].Contains("Autorização recebida"));
    }

    [Fact]
    public void OneDriveTemplateOnlyUsesOutcome()
    {
        var html = ConsentPage.OneDriveTemplate();
        Assert.Equal(3,html.Split("{{").Length-1);
        Assert.StartsWith("{{if .OK}}",html);
        Assert.EndsWith("{{end}}",html);
        Assert.DoesNotContain("Google Drive",html);
        var pages=html.Split("{{else}}");
        Assert.Contains("OneDrive",pages[0]);
        Assert.Contains("location.replace(site)",pages[0]);
        Assert.DoesNotContain("location.replace",pages[1]);
        Assert.All(pages,p=>{
            Assert.Contains("no-referrer",p);
            Assert.Contains("Ctrl + W",p);
        });
    }

    [Fact]
    public void OnlyMountedWritableGoogleCanCarryRenewal()
    {
        var u=new UnitProfile("primary","drive","Google",'G',true,GoogleIdentity:"user");
        var saved=u.RememberMount(true,"test");
        Assert.True(saved.ResumeOnOpen);
        Assert.Equal("test",saved.ResumeGoogle);
        Assert.Null(u.RememberMount(false,"test").ResumeGoogle);
        Assert.Null((u with {Write=false}).RememberMount(true,"test").ResumeGoogle);
        Assert.Null((u with {Type="s3"}).RememberMount(true,"test").ResumeGoogle);
        Assert.Null((u with {GoogleIdentity=null}).RememberMount(true,"test").ResumeGoogle);
        Assert.Equal(u,saved.ClearMount());
    }

    [Fact]
    public void GoogleMountIntentSurvivesWindowsShutdownAndFailedRestore()
    {
        var u=new UnitProfile("primary","drive","Google",'F',true,GoogleIdentity:"user");
        var active=u.AfterAttach("renewal");
        Assert.True(active.ResumeOnOpen);
        Assert.Equal("renewal",active.ResumeGoogle);
        Assert.Equal(active,active.BeforeRestore());
        Assert.Equal(active,active.AtExit(false,null));
        Assert.Equal(active,active.AfterDetach(true));
        Assert.Equal(u,active.AfterDetach(false));
        Assert.Equal(active,active.AfterEdit(active));
        Assert.False((active with {Write=false}).AfterEdit(active).ResumeOnOpen);
        Assert.Null((active with {Write=false}).AfterEdit(active).ResumeGoogle);
        Assert.False((active with {Letter='G'}).AfterEdit(active).ResumeOnOpen);
        Assert.False(u.AfterAttach(null).AfterDetach(false).ResumeOnOpen);
        var readOnly=(u with {Write=false}).AfterAttach(null);
        Assert.True(readOnly.ResumeOnOpen);
        Assert.Null(readOnly.ResumeGoogle);
    }
}

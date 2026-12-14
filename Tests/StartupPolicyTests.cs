using FraDrive.Core;
using Xunit;

public class StartupPolicyTests
{
    [Fact] public void NeverTakeBusyLetter() => Assert.True(StartupPolicy.Occupied('R',[@"C:\",@"r:\"]));
    [Fact] public void ReleasedLetter() => Assert.False(StartupPolicy.Occupied('R',[@"C:\"]));
    [Fact] public void LegacyWebDavAllowsChangedLetterOnly()
    {
        var p = new UnitProfile("webdav","webdav","Lab",'R',false,"https://lab/a","qa");
        bool Allowed(UnitProfile u) => u.MatchesReconnect(null,p.Address,p.User,"",false,false,"","");
        Assert.True(Allowed(p with {Letter='S'}));
        Assert.False(Allowed(p with {Address="https://lab/A"}));
        Assert.False(Allowed(p with {User="other"}));
        Assert.False(Allowed(p with {Certificate="other.pem"}));
        Assert.False(Allowed(p with {Write=true}));
        Assert.False(Allowed(p with {ReadCache=true}));
    }
    [Fact] public void RefuseStaleCredentialEvenWhenEndpointMatches()
    {
        var id=Guid.NewGuid();
        var p=new UnitProfile("webdav","webdav","Lab",'R',false,"https://lab/","qa") {ReconnectRevision=id};
        var saved=System.Text.Json.JsonSerializer.Serialize(p.ClearMount());
        var u=System.Text.Json.JsonSerializer.Deserialize<UnitProfile>(saved)!;
        bool Allowed(Guid? revision)=>u.MatchesReconnect(revision,p.Address,p.User,"",false,false,"","");
        Assert.True(Allowed(id));
        Assert.False(Allowed(null));
        Assert.False(Allowed(Guid.NewGuid()));
    }
    [Fact] public void RequireSameS3Destination()
    {
        var p=new UnitProfile("s3","s3","Lab",'S',true,"https://lab/","qa","bucket","region");
        Assert.True(p.MatchesReconnect(null,p.Address,p.User,"",true,false,"bucket","region"));
        Assert.False(p.MatchesReconnect(null,p.Address,p.User,"",true,false,"other","region"));
        Assert.False(p.MatchesReconnect(null,p.Address,p.User,"",true,false,"bucket","other"));
    }
    [Fact] public void Offline() => Assert.True(StartupPolicy.Retry(new System.Net.Http.HttpRequestException()));
    [Fact] public void TimedOut() => Assert.True(StartupPolicy.Retry(new TimeoutException()));
    [Fact] public void AuthorizationRejected() => Assert.False(StartupPolicy.Retry(new UnauthorizedAccessException()));
    [Fact] public void CertificateMissing() => Assert.False(StartupPolicy.Retry(new FileNotFoundException()));
    [Fact] public void InvalidProfile() => Assert.False(StartupPolicy.Retry(new InvalidDataException()));
}

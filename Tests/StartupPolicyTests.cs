using FraDrive.Core;
using Xunit;

public class StartupPolicyTests
{
    [Fact] public void NeverTakeBusyLetter() => Assert.True(StartupPolicy.Occupied('R',[@"C:\",@"r:\"]));
    [Fact] public void ReleasedLetter() => Assert.False(StartupPolicy.Occupied('R',[@"C:\"]));
    [Fact] public void Offline() => Assert.True(StartupPolicy.Retry(new System.Net.Http.HttpRequestException()));
    [Fact] public void TimedOut() => Assert.True(StartupPolicy.Retry(new TimeoutException()));
    [Fact] public void AuthorizationRejected() => Assert.False(StartupPolicy.Retry(new UnauthorizedAccessException()));
    [Fact] public void CertificateMissing() => Assert.False(StartupPolicy.Retry(new FileNotFoundException()));
    [Fact] public void InvalidProfile() => Assert.False(StartupPolicy.Retry(new InvalidDataException()));
}

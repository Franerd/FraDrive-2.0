using FraDrive.Core;
using Xunit;

public class ProfileTests
{
    static byte[] Sample(string name) => System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(new
    {
        installed = new { client_id = name + ".apps.googleusercontent.com", client_secret = "synthetic" }
    });

    [Fact] public void DifferentClients() => Assert.True(GoogleProfile.Distinct(Sample("a"), Sample("b")));
    [Fact] public void SameClientRejected() => Assert.False(GoogleProfile.Distinct(Sample("a"), Sample("A")));
    [Fact] public void WrongType() => Assert.Throws<InvalidDataException>(() => GoogleProfile.DesktopId("{}"u8.ToArray()));
    [Fact] public void WrongSuffix() => Assert.Throws<InvalidDataException>(() => GoogleProfile.DesktopId(Sample("a.invalid")));
}

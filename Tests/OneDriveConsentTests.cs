using FraDrive.Core;
using System.Text.Json;
using Xunit;

public class OneDriveConsentTests
{
    [Theory]
    [InlineData(false,"Files.Read offline_access")]
    [InlineData(true,"Files.ReadWrite offline_access")]
    public void RequestsOnlySelectedMode(bool write,string scopes) =>
        Assert.Equal(scopes,OneDriveConsent.Scopes(write));

    [Theory]
    [InlineData(null,"personal")]
    [InlineData(" ","business")]
    [InlineData("id\0","personal")]
    [InlineData("id","documentLibrary")]
    [InlineData("id",null)]
    public void InvalidIdentityFailsClosed(string? id,string? type) =>
        Assert.Throws<InvalidDataException>(() => OneDriveConsent.Verify(null,id,type));

    [Theory]
    [InlineData("personal")]
    [InlineData("business")]
    public void LegacyProfileBindsAndRejectsAnotherDrive(string type)
    {
        var legacy = JsonSerializer.Deserialize<UnitProfile>(
            """{"Id":"test","Name":"Conta","Type":"onedrive","Letter":"O"}""")!;
        Assert.Null(legacy.OneDriveFingerprint);
        var pin = OneDriveConsent.Verify(legacy.OneDriveFingerprint,"drive-A",type);
        var saved = legacy with { OneDriveFingerprint=pin };
        var json = JsonSerializer.Serialize(saved.ClearMount());
        Assert.DoesNotContain("drive-A",json);
        var restored = JsonSerializer.Deserialize<UnitProfile>(json)! with { Letter='Q',Write=true };
        Assert.Equal(pin,restored.OneDriveFingerprint);
        Assert.Equal(pin,OneDriveConsent.Verify(restored.OneDriveFingerprint,"drive-A",type));
        Assert.Throws<OneDriveMismatchException>(() => OneDriveConsent.Verify(restored.OneDriveFingerprint,"drive-a",type));
        Assert.Throws<OneDriveMismatchException>(() => OneDriveConsent.Verify(restored.OneDriveFingerprint,"drive-B",type));
    }
}

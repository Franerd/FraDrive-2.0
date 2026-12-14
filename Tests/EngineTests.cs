using FraDrive.Core;
using Xunit;

namespace FraDrive.Tests;

public class EngineTests
{
    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(false, false)]
    public void MissingWinFsp(bool driver, bool dll) =>
        Assert.Throws<InvalidOperationException>(() => EngineChecks.Check('Q', driver, dll, []));

    [Fact]
    public void Occupied() => Assert.Throws<IOException>(() =>
        EngineChecks.Check('Q', true, true, ["q:\\"]));

    [Fact]
    public void Invalid() => Assert.Throws<ArgumentException>(() =>
        EngineChecks.Check('1', true, true, []));

    [Fact]
    public void Available() => EngineChecks.Check('Q', true, true, ["C:\\"]);

    [Fact]
    public void WrongBinary() => Assert.Throws<InvalidDataException>(() =>
        EngineChecks.VerifyBinary(typeof(EngineTests).Assembly.Location));
}

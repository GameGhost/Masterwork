using Masterwork.ModulePacker;

namespace Masterwork.Tests;

public class SigningPasswordTests
{
    [Fact]
    public void EnvPrefix_ReadsTheVariable()
    {
        const string name = "MASTERWORK_TEST_SIGNING_PASSWORD";
        Environment.SetEnvironmentVariable(name, "s3cret & \"quoted\"");
        try
        {
            Assert.Equal("s3cret & \"quoted\"", SigningPassword.Resolve($"env:{name}"));
        }
        finally
        {
            Environment.SetEnvironmentVariable(name, null);
        }
    }

    [Theory]
    [InlineData("plain")]
    [InlineData("")]
    public void AnythingElse_IsThePassword(string password) =>
        Assert.Equal(password, SigningPassword.Resolve(password));

    [Theory]
    [InlineData("env:MASTERWORK_TEST_NO_SUCH_VARIABLE")]
    [InlineData("env:")]
    public void AnUnsetVariable_IsRefused(string argument) =>
        Assert.Throws<ArgumentException>(() => SigningPassword.Resolve(argument));
}

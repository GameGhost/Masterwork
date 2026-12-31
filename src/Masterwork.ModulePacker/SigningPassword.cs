namespace Masterwork.ModulePacker;

/// <summary>Reads the .pfx password given to <c>sign</c> and <c>signfile</c>.</summary>
public static class SigningPassword
{
    private const string EnvironmentPrefix = "env:";

    /// <summary>
    /// <c>env:NAME</c> gives the value of the environment variable NAME, which keeps the password off the
    /// command line, where any process can read it. Anything else is the password itself.
    /// </summary>
    /// <exception cref="ArgumentException">The environment variable isn't set, or is empty.</exception>
    public static string Resolve(string argument)
    {
        if (!argument.StartsWith(EnvironmentPrefix, StringComparison.Ordinal))
        {
            return argument;
        }

        var name = argument[EnvironmentPrefix.Length..];
        var value = name.Length > 0 ? Environment.GetEnvironmentVariable(name) : null;
        return string.IsNullOrEmpty(value)
            ? throw new ArgumentException($"The environment variable '{name}' holds no password.")
            : value;
    }
}

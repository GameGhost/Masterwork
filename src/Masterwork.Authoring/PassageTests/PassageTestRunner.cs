using Masterwork.Authoring.Traces;

namespace Masterwork.Authoring.PassageTests;

/// <summary>One thing a passage test found wrong.</summary>
/// <param name="File">The test's file, relative to the module.</param>
/// <param name="Line">The 1-based line of the step.</param>
/// <param name="Test">The test's name.</param>
/// <param name="Locale">The locale it was played in.</param>
/// <param name="Step">Which step, by number and action.</param>
/// <param name="Found">What was found instead.</param>
public sealed record PassageTestFailure(string File, int Line, string Test, string Locale, string Step, string Found)
{
    /// <summary>The failure as one line, with any list of shown texts on lines after it.</summary>
    public override string ToString() => $"{File}:{Line}: [{Locale}] \"{Test}\", {Step}: {Found}";
}

/// <summary>What running a module's passage tests found.</summary>
/// <param name="Tests">How many tests the module has.</param>
/// <param name="Locales">The locales each was played in.</param>
/// <param name="Failures">What failed, by locale and in the order the tests are written.</param>
public sealed record PassageTestReport(int Tests, IReadOnlyList<string> Locales, IReadOnlyList<PassageTestFailure> Failures);

/// <summary>Runs a module's <b>passage tests</b>, the <c>*.mwtest.yaml</c> files kept with its source, in every locale it ships.</summary>
public static class PassageTestRunner
{
    /// <param name="module">The module.</param>
    /// <param name="assetPacks">The asset packs it depends on.</param>
    /// <exception cref="InvalidDataException">A test file isn't valid, or the module depends on an asset pack that isn't among <paramref name="assetPacks"/>.</exception>
    public static PassageTestReport Run(ModuleSource module, IReadOnlyList<ModuleSource> assetPacks)
    {
        var tests = PassageTestFile.ReadAll(module);
        var playable = PlayableModule.FromSource(module, assetPacks);
        var failures = new List<PassageTestFailure>();
        foreach (var locale in tests.Count > 0 ? playable.Locales : [])
        {
            var loaded = playable.Load(locale);
            failures.AddRange(tests.SelectMany(test => PassageTestRun.Play(test, loaded, locale)));
        }

        return new PassageTestReport(tests.Count, playable.Locales, failures);
    }
}

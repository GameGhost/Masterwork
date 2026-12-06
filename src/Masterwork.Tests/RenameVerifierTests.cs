using Masterwork.Authoring;
using Masterwork.Authoring.Renames;
using static Masterwork.Tests.RenamerTests;

namespace Masterwork.Tests;

public class RenameVerifierTests
{
    private const string AtowId = "renegade.a_time_of_war";

    private static readonly RenameMap TakeSides = Map("""
        keys:
          TakeSides_004: TakeSides_Directive_01
        variables:
          tracker: trackerSpace
          _rnd_TakeSides_0: _rnd_TakeSides_StartPlayer
        """);

    private static ModuleSource Before() => Module(AtowId,
        ("_variables.yaml", "variables:\n  tracker: 'int'\n  takeSidesStart: 'string'\n"),
        ("passages/00005-TakeSides.mws.yaml", """
            passage_id: 'TakeSides'
            nodes:
            - type: 'assign'
              var: 'tracker'
              expr: 'rand_between(4, 6, "TakeSides_0")'
            - type: 'let'
              var: '_rnd_TakeSides_0'
              expr: 'takeSidesStart'
            # ../en-US.restext:1 | "Place the marker on {tracker}..."
            - type: 'text'
              value: 'restext://TakeSides_004'
              lets:
              - '_rnd_TakeSides_0'
            """),
        ("en-US.restext", "TakeSides_004=Place the marker on {tracker}; {_rnd_TakeSides_0} starts.\n"),
        ("fr.restext", "TakeSides_004=Placez le marqueur sur {tracker} ; {_rnd_TakeSides_0} commence.\n"));

    [Fact]
    public void Verify_PassesACompleteRename()
    {
        var before = new[] { Before() };
        var plan = Renamer.Plan(TakeSides, before);

        var verification = RenameVerifier.Verify(TakeSides, before, plan.Result);

        Assert.Empty(verification.Failures);
        Assert.True(verification.ValuesCompared > 10);
    }

    [Theory]
    [InlineData("fr.restext", "sur {trackerSpace}", "sur {tracker}")]
    [InlineData("passages/00005-TakeSides.mws.yaml", "var: 'trackerSpace'", "var: 'tracker'")]
    [InlineData("passages/00005-TakeSides.mws.yaml", "- '_rnd_TakeSides_StartPlayer'", "- '_rnd_TakeSides_0'")]
    public void Verify_CatchesAMissedRename(string path, string renamed, string missed)
    {
        var before = new[] { Before() };
        var after = Plant(Renamer.Plan(TakeSides, before).Result, path, renamed, missed);

        var verification = RenameVerifier.Verify(TakeSides, before, after);

        Assert.Contains(verification.Failures, f => f.Check == RenameVerifier.SameTree && f.Message.Contains(path, StringComparison.Ordinal));
        Assert.Contains(verification.Failures, f => f.Check == RenameVerifier.OldName);
    }

    [Fact]
    public void Verify_CatchesAnEditThatChangesMoreThanAName()
    {
        var before = new[] { Before() };
        var after = Plant(Renamer.Plan(TakeSides, before).Result, "passages/00005-TakeSides.mws.yaml", "rand_between(4, 6,", "rand_between(4, 7,");

        var verification = RenameVerifier.Verify(TakeSides, before, after);

        var failure = Assert.Single(verification.Failures);
        Assert.Equal(RenameVerifier.SameTree, failure.Check);
    }

    [Fact]
    public void Verify_CatchesAnOldKeyLeftBehind()
    {
        var before = new[] { Before().WithFiles([new SourceFile("README.md", "See TakeSides_004.\n")]) };
        var after = Plant(Renamer.Plan(TakeSides, before).Result, "README.md", "TakeSides_Directive_01", "TakeSides_004");

        var verification = RenameVerifier.Verify(TakeSides, before, after);

        Assert.Contains(verification.Failures, f => f.Check == RenameVerifier.OldName && f.Message.Contains("TakeSides_004", StringComparison.Ordinal));
    }

    [Fact]
    public void Verify_CatchesAReferenceThatNoLongerResolves_AndALocaleMissingAKey()
    {
        var before = new[] { Before() };
        var after = Plant(Renamer.Plan(TakeSides, before).Result, "fr.restext", "TakeSides_Directive_01=", "TakeSides_Directive_1=");

        var verification = RenameVerifier.Verify(TakeSides, before, after);

        Assert.Contains(verification.Failures, f => f.Check == RenameVerifier.RestextReference && f.Message.Contains("TakeSides_Directive_01", StringComparison.Ordinal));
        Assert.Contains(verification.Failures, f => f.Check == RenameVerifier.LocaleKeys);
    }

    [Fact]
    public void Verify_DoesNotBlameTheRenameForAProblemTheModuleAlreadyHad()
    {
        var before = new[] { Before().WithFiles([new SourceFile("passages/b.mws.yaml", "passage_id: 'B'\ntitle: 'restext://Missing_001'\n")]) };
        var plan = Renamer.Plan(TakeSides, before);

        Assert.Empty(RenameVerifier.Verify(TakeSides, before, plan.Result).Failures);
    }

    private static IReadOnlyList<ModuleSource> Plant(IReadOnlyList<ModuleSource> modules, string path, string find, string replace)
    {
        var module = modules.Single();
        var file = module.Files[path];
        Assert.Contains(find, file.Text);
        return [module.WithFiles([file with { Text = file.Text.Replace(find, replace, StringComparison.Ordinal) }])];
    }
}

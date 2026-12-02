using Masterwork.Translation;

namespace Masterwork.Tests;

public sealed class TranslationFixTests
{
    private static readonly TranslationLocale French = TranslationLocale.For("fr");

    private static FixResult Fix(string en, string fr, TermBase? terms = null, TranslationLocale? locale = null) =>
        TranslationChecks.Fix(en, fr, TranslationFileKind.Restext, locale ?? French, terms);

    private static IEnumerable<string> FailureIds(string en, string fr, TermBase? terms = null, TranslationLocale? locale = null) =>
        TranslationChecks.Check(en, fr, TranslationFileKind.Restext, locale ?? French, terms).Failures.Select(f => f.Check);

    private static TermBase Terms(params (string Target, string Translation)[] terms) =>
        TermBase.Parse("terms:\n" + string.Concat(terms.Select(t => $"  - source: 'x'\n    target: '{t.Target}'\n    translation: '{t.Translation}'\n")));

    [Theory]
    [InlineData(" and more", "et plus", " et plus")]
    [InlineData("Gain ", "Gagnez", "Gagnez ")]
    [InlineData("Gain", "  Gagnez ", "Gagnez")]
    [InlineData(" Gain ", "Gagnez", " Gagnez ")]
    public void EdgeWhitespace_IsMadeToMatchTheSource(string en, string fr, string expected)
    {
        var result = Fix(en, fr);

        Assert.Equal(expected, result.Value);
        Assert.Equal([TranslationChecks.EdgeWhitespace], result.Fixes);
        Assert.DoesNotContain(TranslationChecks.EdgeWhitespace, FailureIds(en, result.Value));
    }

    [Fact]
    public void EdgeWhitespace_ThatBothHave_IsLeftAsTheTranslationWroteIt()
    {
        var result = Fix("Gain ", "Gagnez ");

        Assert.Equal("Gagnez ", result.Value);
        Assert.Empty(result.Fixes);
    }

    [Fact]
    public void WhitespaceOnlyTranslation_IsNotTrimmedToNothing()
    {
        Assert.Empty(Fix("Gain", " ").Fixes);
    }

    [Theory]
    [InlineData("Read the {icon:storybook} Storybook.", "Lisez le {icon:storybook}Livre.", "Lisez le {icon:storybook} Livre.")]
    [InlineData("Gain **4 VP** and go.", "Gagnez **4 PV**et partez.", "Gagnez **4 PV** et partez.")]
    public void LostSpaceAfterACloser_IsPutBack(string en, string fr, string expected)
    {
        var result = Fix(en, fr);

        Assert.Equal(expected, result.Value);
        Assert.Equal([TranslationChecks.SpaceAfterCloser], result.Fixes);
        Assert.DoesNotContain(TranslationChecks.SpaceAfterCloser, FailureIds(en, result.Value));
    }

    [Fact]
    public void LostSpaceAfterACloser_ThatAppearsTwice_IsLeftAlone()
    {
        const string fr = "{icon:storybook}Livre et {icon:storybook} Journal";

        var result = Fix("{icon:storybook} Book and {icon:storybook} Journal", fr);

        Assert.Equal(fr, result.Value);
        Assert.Empty(result.Fixes);
    }

    [Fact]
    public void Closer_ThatTheSourceRunsIntoAWord_GetsNoSpace()
    {
        const string en = "{count}x then {icon:storybook} Storybook";

        var result = Fix(en, "{count}x puis {icon:storybook}Livre");

        Assert.Equal("{count}x puis {icon:storybook} Livre", result.Value);
    }

    [Fact]
    public void TermInTheWrongCase_FailsAndIsRecased()
    {
        var terms = Terms(("Chroniques de la ville", "Chroniques de la Ville"), ("génération", "génération"));
        const string en = "Read the City Chronicles this Generation.";
        const string fr = "Lisez les chroniques de la ville cette Génération.";

        var result = Fix(en, fr, terms);

        Assert.Contains(TranslationChecks.TermCase, FailureIds(en, fr, terms));
        Assert.Equal("Lisez les Chroniques de la Ville cette génération.", result.Value);
        Assert.Equal([TranslationChecks.TermCase], result.Fixes);
        Assert.DoesNotContain(TranslationChecks.TermCase, FailureIds(en, result.Value, terms));
    }

    [Theory]
    [InlineData("Génération 2 commence.")]
    [InlineData("Fin. Génération 2 commence.")]
    [InlineData("Il dit : « Génération 2 ! »")]
    [InlineData("**Génération** 2")]
    [InlineData("{icon:storybook} Génération 2")]
    public void TermAtAPossibleSentenceStart_IsNotLowercased(string fr)
    {
        var terms = Terms(("génération", "génération"));

        Assert.DoesNotContain(TranslationChecks.TermCase, Fix("Generation 2", fr, terms).Fixes);
        Assert.DoesNotContain(TranslationChecks.TermCase, FailureIds("Generation 2", fr, terms));
    }

    [Fact]
    public void TermAtASentenceStart_IsStillCapitalizedPastItsFirstLetter()
    {
        var result = Fix("City Chronicles", "chroniques de la ville", Terms(("Chroniques de la ville", "Chroniques de la Ville")));

        Assert.Equal("Chroniques de la Ville", result.Value);
    }

    [Fact]
    public void OverlappingTermsThatDisagreeOnCase_AreBothLeftAlone()
    {
        var terms = Terms(("Chroniques de la ville", "Chroniques de la Ville"), ("la ville", "la ville"));
        const string fr = "Lisez les chroniques de la ville.";

        Assert.Empty(Fix("Read the City Chronicles.", fr, terms).Fixes);
        Assert.DoesNotContain(TranslationChecks.TermCase, FailureIds("Read the City Chronicles.", fr, terms));
    }

    [Fact]
    public void LowercaseTermAtASentenceStart_DoesNotBlockAnOverlappingTermsCapital()
    {
        var terms = Terms(("chroniques", "chroniques"), ("Chroniques de la ville", "Chroniques de la Ville"));

        Assert.Equal("Chroniques de la Ville", Fix("City Chronicles", "chroniques de la ville", terms).Value);
    }

    [Theory]
    [InlineData("¿Génération 2?")]
    [InlineData("¡Génération 2!")]
    [InlineData("“Génération 2”")]
    public void TermAfterAnOpeningMarkOrQuote_IsNotLowercased(string es)
    {
        var terms = Terms(("génération", "génération"));

        Assert.Empty(Fix("Generation 2", es, terms, TranslationLocale.For("es")).Fixes);
    }

    [Fact]
    public void OverlappingTermsThatAgree_AreBothRecased()
    {
        var terms = Terms(("Chroniques de la ville", "Chroniques de la Ville"), ("la ville", "la Ville"));

        Assert.Equal("Lisez les Chroniques de la Ville.", Fix("Read the City Chronicles.", "Lisez les chroniques de la ville.", terms).Value);
    }

    [Fact]
    public void VariantThePatternAllowsButTheTranslationDoesNotSpell_IsLeftAlone()
    {
        var terms = Terms(("Chroniques? de la ville", "Chroniques de la Ville"));

        Assert.Empty(Fix("Read the City Chronicle.", "Lisez la chronique de la ville.", terms).Fixes);
    }

    [Theory]
    [InlineData("LISEZ LES CHRONIQUES DE LA VILLE")]
    [InlineData("Lisez les CHRONIQUES DE LA VILLE.")]
    public void TermInAllCaps_IsLeftAlone(string fr)
    {
        var terms = Terms(("Chroniques de la ville", "Chroniques de la Ville"));

        Assert.Empty(Fix("READ THE CITY CHRONICLES", fr, terms).Fixes);
        Assert.DoesNotContain(TranslationChecks.TermCase, FailureIds("READ THE CITY CHRONICLES", fr, terms));
    }

    [Fact]
    public void TermSpelledInAllCaps_IsStillRestoredFromLowercase()
    {
        Assert.Equal("Gagnez 3 PV.", Fix("Gain 3 VP.", "Gagnez 3 pv.", Terms(("pv", "PV"))).Value);
    }

    [Fact]
    public void TermWithoutATranslation_IsNeverRecased()
    {
        var terms = TermBase.Parse("terms:\n  - source: 'City'\n    target: 'Chroniques de la Ville'\n");
        const string fr = "Lisez les chroniques de la ville.";

        Assert.Empty(Fix("Read the City Chronicles.", fr, terms).Fixes);
        Assert.DoesNotContain(TranslationChecks.TermCase, FailureIds("Read the City Chronicles.", fr, terms));
    }

    [Theory]
    [InlineData("Gidin istanbul yoluna", "Gidin İstanbul yoluna")]
    [InlineData("Gidin Istanbul yoluna", "Gidin Istanbul yoluna")]
    [InlineData("Bir ışık yak", "Bir Işık yak")]
    public void TermCase_FollowsTheLocalesCasing(string tr, string expected)
    {
        var terms = Terms(("[iİI]stanbul", "İstanbul"), ("[ıiI]şık", "Işık"));

        Assert.Equal(expected, Fix("Go", tr, terms, TranslationLocale.For("tr")).Value);
    }

    [Fact]
    public void LostSpaceAfterACloser_IsNotFixedForALocaleWithoutWordSpaces()
    {
        const string ja = "{icon:storybook}ストーリーブック";

        var result = Fix("Read the {icon:storybook} Storybook.", ja, locale: TranslationLocale.For("ja"));

        Assert.Equal(ja, result.Value);
        Assert.Empty(result.Fixes);
    }
}

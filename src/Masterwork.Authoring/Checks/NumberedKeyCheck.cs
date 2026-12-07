using YamlDotNet.RepresentationModel;

namespace Masterwork.Authoring.Checks;

/// <summary>
/// The <c>numbered-key</c> naming check: a key that ends in digits (after its passage ID, for a passage
/// key) is a run member (<c>&lt;PassageId&gt;_&lt;Role&gt;_&lt;NN&gt;</c>, however its number is padded:
/// <c>run-numbering</c> checks that) or a random-pool member
/// (<c>&lt;PassageId&gt;_&lt;Pool&gt;_&lt;N&gt;</c>, unpadded). Specified in <c>docs/module-project.md</c>.
/// </summary>
public sealed class NumberedKeyCheck : IModuleCheck
{
    /// <summary>The check's id.</summary>
    public const string CheckId = "numbered-key";

    /// <inheritdoc/>
    public string Id => CheckId;

    /// <inheritdoc/>
    public CheckSeverity DefaultSeverity => CheckSeverity.Warning;

    /// <inheritdoc/>
    public IEnumerable<CheckIssue> Run(ModuleCheckContext module, YamlMappingNode options)
    {
        foreach (var key in NamingConvention.Keys(module))
        {
            if (key.Tail is not [.., var last] || !char.IsAsciiDigit(last) || key.IsRunMember || key.IsPoolMember)
            {
                continue;
            }

            var what = key.Stem is null
                ? "It's a shared key, and a shared key is never numbered"
                : $"Its passage ID {key.Stem} isn't followed by <Role>_<NN> or <Pool>_<N> (a pool member's number has no padding)";
            yield return new CheckIssue(key.File, key.Line,
                $"{key.Key} ends in a number. Only a run is numbered, as <PassageId>_<Role>_<NN>, or a random pool's member, " +
                $"as <PassageId>_<Pool>_<N>. {what}." + NamingConvention.SeeSection("runs"),
                key.Stem);
        }
    }
}

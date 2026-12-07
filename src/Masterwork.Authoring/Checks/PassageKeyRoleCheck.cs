using YamlDotNet.RepresentationModel;

namespace Masterwork.Authoring.Checks;

/// <summary>
/// The <c>passage-key-role</c> naming check: a passage key (one whose stem is a passage ID, the longest
/// that matches) follows the passage ID with a role word from the fixed list, unless it's a random-pool
/// member (<c>&lt;PassageId&gt;_&lt;Pool&gt;_&lt;N&gt;</c>). Specified in <c>docs/module-project.md</c>.
/// </summary>
public sealed class PassageKeyRoleCheck : IModuleCheck
{
    /// <summary>The check's id.</summary>
    public const string CheckId = "passage-key-role";

    /// <inheritdoc/>
    public string Id => CheckId;

    /// <inheritdoc/>
    public CheckSeverity DefaultSeverity => CheckSeverity.Warning;

    /// <inheritdoc/>
    public IEnumerable<CheckIssue> Run(ModuleCheckContext module, YamlMappingNode options)
    {
        foreach (var key in NamingConvention.Keys(module).Where(k => k.Stem is not null))
        {
            if (key.Parts is [var role, ..] && NamingConvention.IsRole(role) || key.IsPoolMember)
            {
                continue;
            }

            var found = key.Parts.Length == 0 ? "nothing follows it" : $"'{key.Parts[0]}' isn't a role word";
            yield return new CheckIssue(key.File, key.Line,
                $"{key.Key} starts with the passage ID {key.Stem}, but {found}. A passage key is " +
                $"<PassageId>_<Role>[_<Detail>], its role one of {NamingConvention.RoleList}." +
                NamingConvention.SeeSection("passage-keys"),
                key.Stem);
        }
    }
}

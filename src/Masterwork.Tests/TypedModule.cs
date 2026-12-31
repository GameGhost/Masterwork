using Masterwork.Authoring;
using Masterwork.Authoring.Checks;

namespace Masterwork.Tests;

/// <summary>A small module with declared types, for testing one check on one passage.</summary>
internal static class TypedModule
{
    /// <summary>Its declarations, which a test can replace.</summary>
    public const string Variables = """
        types:
          season:
            values: ['spring', 'summer', 'autumn', 'winter']
          warmSeason:
            values: ['spring', 'summer']
          verdict:
            values: ['innocent', 'guilty']
          villager:
            fields:
              name: 'string'
              born: 'season'
              sheep: 'int'
        variables:
          round: 'int'
          townName: 'string'
          festivalHeld: 'bool'
          currentSeason: 'season'
          visitSeason: 'warmSeason'
          trial: 'verdict'
          duel: { type: 'string', values: ['won', 'lost', 'drawn'] }
          elder: 'villager'
          villagers: { type: 'array', itemType: 'villager' }
          seasons: { type: 'array', itemType: 'season' }
          names: { type: 'array', itemType: 'string' }
          harvest: { type: 'map', keyType: 'season', itemType: 'int' }
          settings: 'record'

        """;

    /// <summary>The messages one check gives for a passage, with the fields each names.</summary>
    public static IReadOnlyList<CheckFinding> Run(IModuleCheck check, string nodes, string? variables = null, params (string Path, string Text)[] files) =>
        ModuleChecker.Run(Module(nodes, variables, files), [], [check]).Findings;

    public static ModuleSource Module(string nodes, string? variables = null, params (string Path, string Text)[] files)
    {
        var all = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["manifest.yaml"] = "id: 'test.typed'\ntitle: 'Typed'\nversion: '1.0.0'\nformat: 'mws/0.6'\n",
            ["_variables.yaml"] = variables ?? Variables,
            ["en-US.restext"] = "Start_Title=Start\n",
            ["passages/Start.mws.yaml"] = Passage("Start", nodes),
        };
        foreach (var (path, text) in files)
        {
            all[path] = text;
        }

        return new ModuleSource("test.typed", all.Select(f => new SourceFile(f.Key, f.Value)));
    }

    /// <summary>A passage's text. Its nodes start at line 5.</summary>
    public static string Passage(string id, string nodes, string format = "0.6") =>
        $"format: 'mws/{format}'\npassage_id: '{id}'\nlayout: 'narration'\nnodes:\n{nodes}\n";

    /// <summary>An assign node.</summary>
    public static string Assign(string variable, string expr) => $"- type: 'assign'\n  var: '{variable}'\n  expr: '{expr}'\n";
}

using System.Text.Json.Serialization;
using Masterwork.ModuleFormat;

namespace Masterwork.App.Shared.Services;

/// <summary>
/// One entry in <see cref="IAssetPackStore"/>'s installed-asset-pack index — mirrors
/// <see cref="InstalledModule"/>'s role for modules. Multiple versions of the same
/// <see cref="AssetPackId"/> can be installed simultaneously, each its own independent record,
/// keyed by the id+version pair, not by id alone.
/// </summary>
public sealed record InstalledAssetPack(
    string AssetPackId,
    string Version,
    string Sha256,
    AssetPackInstallSource InstallSource
)
{
    /// <summary>The manifest's title and description in every locale it gives. Never persisted; see <see cref="InstalledModule.Metadata"/>.</summary>
    [JsonIgnore]
    public PackageMetadata Metadata { get; init; } = PackageMetadata.None;

    /// <summary>The title in the UI language, else <see cref="AssetPackId"/>.</summary>
    [JsonIgnore]
    public string Title => Metadata.TitleIn(AppUiCultures.Current) ?? AssetPackId;
}

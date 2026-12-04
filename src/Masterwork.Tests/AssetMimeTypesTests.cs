using Masterwork.App.Shared.Services;

namespace Masterwork.Tests;

public class AssetMimeTypesTests
{
    [Theory]
    [InlineData("assets/images/parchment.webp")]
    [InlineData("assets/icons/Village.WEBP")]
    public void Webp_MapsToImageWebp(string path) =>
        Assert.Equal("image/webp", AssetMimeTypes.ResolveMimeType(path));
}

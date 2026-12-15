using ShopApi.Services;
using Xunit;

namespace ShopApi.Tests;

public class MediaOptionsTests
{
    [Fact]
    public void GetPublicUrl_builds_relative_url()
    {
        var options = new MediaOptions();

        var url = options.GetPublicUrl("products/154/photo.jpg");

        Assert.Equal("/media/products/154/photo.jpg", url);
    }

    [Fact]
    public void GetPublicUrl_uses_configured_base()
    {
        var options = new MediaOptions { PublicBaseUrl = "https://shop.example.com/" };

        var url = options.GetPublicUrl("warehouse/154/photo.webp");

        Assert.Equal(
            "https://shop.example.com/media/warehouse/154/photo.webp",
            url);
    }

    [Fact]
    public void ResolvePhysicalPath_combines_relative_storage_path()
    {
        var options = new MediaOptions { StoragePath = "../media" };
        var root = Path.Combine(Path.GetTempPath(), "shop-content-root");

        var path = options.ResolvePhysicalPath(root);

        Assert.Equal(
            Path.GetFullPath(Path.Combine(root, "..", "media")),
            path);
    }

    [Fact]
    public void ResolvePhysicalPath_keeps_absolute_storage_path()
    {
        var root = Path.Combine(Path.GetTempPath(), "shop-media-absolute");
        var options = new MediaOptions { StoragePath = root };

        var path = options.ResolvePhysicalPath("/ignored");

        Assert.Equal(Path.GetFullPath(root), path);
    }
}

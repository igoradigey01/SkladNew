using ShopApi.Dtos;
using ShopApi.Services;
using Xunit;

namespace ShopApi.Tests;

public class ShopPhotoTests
{
    [Fact]
    public void DetectContentType_detects_known_formats()
    {
        Assert.Equal("image/jpeg", ShopImage.DetectContentType([0xFF, 0xD8, 0xFF, 0x00]));
        Assert.Equal("image/png", ShopImage.DetectContentType([0x89, 0x50, 0x4E, 0x47]));
        Assert.Equal("image/gif", ShopImage.DetectContentType([0x47, 0x49, 0x46, 0x38]));
        Assert.Equal("image/bmp", ShopImage.DetectContentType([0x42, 0x4D, 0x00]));
        Assert.Equal(
            "image/webp",
            ShopImage.DetectContentType(
                [0x52, 0x49, 0x46, 0x46, 0, 0, 0, 0, 0x57, 0x45, 0x42, 0x50]));
        Assert.Equal("application/octet-stream", ShopImage.DetectContentType([0x00, 0x01, 0x02]));
    }

    [Fact]
    public void Build_returns_webshop_photos_ordered_by_position()
    {
        var photos = ShopPhotoLinks.Build(
            7,
            [
                new ФотоВитриныМетаDto { Id = 2, Порядок = 5 },
                new ФотоВитриныМетаDto { Id = 1, Порядок = 1 },
            ],
            hasPrimaryPhoto: true);

        Assert.Equal(new int?[] { 1, 2 }, photos.Select(photo => photo.Id));
        Assert.Equal("/api/shop/photos/1", photos[0].Url);
    }

    [Fact]
    public void Build_falls_back_to_primary_photo()
    {
        var photos = ShopPhotoLinks.Build(7, [], hasPrimaryPhoto: true);

        var photo = Assert.Single(photos);
        Assert.Null(photo.Id);
        Assert.Equal("/api/shop/products/7/photo", photo.Url);
    }

    [Fact]
    public void Build_returns_empty_without_photos()
    {
        var photos = ShopPhotoLinks.Build(7, [], hasPrimaryPhoto: false);

        Assert.Empty(photos);
    }
}

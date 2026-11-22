using ShopApi.Dtos;

namespace ShopApi.Services;

/// <summary>Построение списка фото карточки: доп. фото витрины или основное фото.</summary>
public static class ShopPhotoLinks
{
    public static IReadOnlyList<ФотоСсылкаDto> Build(
        int nomenclatureId,
        IReadOnlyList<ФотоВитриныМетаDto> webshopPhotos,
        bool hasPrimaryPhoto)
    {
        if (webshopPhotos.Count > 0)
        {
            return webshopPhotos
                .OrderBy(photo => photo.Порядок)
                .ThenBy(photo => photo.Id)
                .Select(photo => new ФотоСсылкаDto
                {
                    Id = photo.Id,
                    Порядок = photo.Порядок,
                    Url = $"/api/shop/photos/{photo.Id}",
                })
                .ToList();
        }

        if (hasPrimaryPhoto)
        {
            return
            [
                new ФотоСсылкаDto
                {
                    Id = null,
                    Порядок = 0,
                    Url = $"/api/shop/products/{nomenclatureId}/photo",
                },
            ];
        }

        return [];
    }
}

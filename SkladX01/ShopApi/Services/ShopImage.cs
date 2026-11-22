namespace ShopApi.Services;

/// <summary>Определение content-type изображения по magic bytes.</summary>
public static class ShopImage
{
    public static string DetectContentType(byte[] bytes)
    {
        if (bytes is [0xFF, 0xD8, 0xFF, ..])
        {
            return "image/jpeg";
        }

        if (bytes is [0x89, 0x50, 0x4E, 0x47, ..])
        {
            return "image/png";
        }

        if (bytes is [0x47, 0x49, 0x46, ..])
        {
            return "image/gif";
        }

        if (bytes is [0x42, 0x4D, ..])
        {
            return "image/bmp";
        }

        if (bytes is [0x52, 0x49, 0x46, 0x46, _, _, _, _, 0x57, 0x45, 0x42, 0x50, ..])
        {
            return "image/webp";
        }

        return "application/octet-stream";
    }
}

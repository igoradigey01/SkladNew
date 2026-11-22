namespace SkladApi.Services;

/// <summary>
/// Кодирование float-векторов в байты для колонки varbinary(3072) и косинусное сходство.
/// nomic-embed-text = 768 float × 4 байта = 3072 байта.
/// </summary>
public static class VectorMath
{
    public static byte[] ToBytes(float[] vector)
    {
        var bytes = new byte[vector.Length * sizeof(float)];
        Buffer.BlockCopy(vector, 0, bytes, 0, bytes.Length);

        return bytes;
    }

    public static float[] ToFloats(byte[]? vector)
    {
        if (vector is null)
        {
            return [];
        }

        var values = new float[vector.Length / sizeof(float)];
        Buffer.BlockCopy(vector, 0, values, 0, vector.Length);

        return values;
    }

    public static double Cosine(float[] left, float[] right)
    {
        if (left.Length == 0 || right.Length == 0 || left.Length != right.Length)
        {
            return 0;
        }

        double dot = 0;
        double normLeft = 0;
        double normRight = 0;

        for (var index = 0; index < left.Length; index++)
        {
            dot += left[index] * right[index];
            normLeft += left[index] * left[index];
            normRight += right[index] * right[index];
        }

        return normLeft == 0 || normRight == 0
            ? 0
            : dot / (Math.Sqrt(normLeft) * Math.Sqrt(normRight));
    }
}

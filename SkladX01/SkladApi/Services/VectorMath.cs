using Pgvector;

namespace SkladApi.Services;

/// <summary>
/// Преобразование float-векторов в pgvector.Vector и косинусное сходство
/// (для лексического fallback и тестов).
/// </summary>
public static class VectorMath
{
    public static Vector ToVector(float[] vector) => new(vector);

    public static float[] ToFloats(Vector? vector)
    {
        return vector?.ToArray() ?? [];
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

using Microsoft.Extensions.Options;

namespace SkladApi.Tests;

/// <summary>IOptionsMonitor для тестов: отдаёт фиксированное значение.</summary>
internal static class TestOptions
{
    public static IOptionsMonitor<T> Monitor<T>(T value) => new FakeMonitor<T>(value);

    private sealed class FakeMonitor<T>(T value) : IOptionsMonitor<T>
    {
        public T CurrentValue { get; } = value;

        public T Get(string? name) => CurrentValue;

        public IDisposable? OnChange(Action<T, string?> listener) => null;
    }
}

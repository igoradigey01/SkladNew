using SkladApi.Services;
using Xunit;

namespace SkladApi.Tests;

public class SlugGeneratorTests
{
    [Theory]
    [InlineData("Шкаф витринный", "shkaf-vitrinnyy")]
    [InlineData("Клей ПВА, 1 л", "kley-pva-1-l")]
    [InlineData("  ---  ", "")]
    [InlineData("Windows 11 / Pro", "windows-11-pro")]
    public void Generate_transliterates_and_normalizes(string source, string expected)
    {
        Assert.Equal(expected, SlugGenerator.Generate(source));
    }

    [Fact]
    public void Generate_truncates_to_max_length()
    {
        var slug = SlugGenerator.Generate(new string('a', 50), maxLength: 10);

        Assert.Equal(10, slug.Length);
    }
}

using ShopApi.Dtos;
using ShopApi.Repositories;
using Xunit;

namespace ShopApi.Tests;

/// <summary>
/// Сборка публичного дерева витринных категорий (без БД): пустой список,
/// «осиротевшие» узлы, порядок соседей, глубокие цепочки и суммы счётчиков.
/// </summary>
public class ShopTreeTests
{
    private static КатегорияСайтаВитриныDto Node(
        int id,
        string name,
        int? parentId = null,
        int order = 0,
        int productCount = 0) =>
        new()
        {
            Id = id,
            Название = name,
            Slug = $"category-{id}",
            РодительId = parentId,
            Порядок = order,
            КоличествоТоваров = productCount,
        };

    [Fact]
    public void Empty_list_returns_empty_tree()
    {
        var roots = ShopCatalogRepository.BuildCategoryTree([]);

        Assert.Empty(roots);
    }

    [Fact]
    public void Single_root_with_children()
    {
        var categories = new[]
        {
            Node(1, "Все"),
            Node(2, "Крепёж", 1, 0),
            Node(3, "Ткани", 1, 1),
        };

        var roots = ShopCatalogRepository.BuildCategoryTree(categories);

        var root = Assert.Single(roots);
        Assert.Equal(1, root.Id);
        Assert.Equal(new[] { 2, 3 }, root.Дети.Select(child => child.Id));
    }

    [Fact]
    public void Children_are_sorted_by_order_then_name()
    {
        var categories = new[]
        {
            Node(1, "Корень"),
            Node(2, "Второй", 1, 2),
            Node(3, "Первый", 1, 1),
            Node(4, "Третий", 1, 3),
        };

        var roots = ShopCatalogRepository.BuildCategoryTree(categories);

        Assert.Equal(
            new[] { 3, 2, 4 },
            Assert.Single(roots).Дети.Select(child => child.Id));
    }

    [Fact]
    public void Orphan_node_becomes_root()
    {
        var categories = new[]
        {
            Node(1, "Все"),
            Node(2, "Сирота", parentId: 999),
        };

        var roots = ShopCatalogRepository.BuildCategoryTree(categories);

        Assert.Equal(2, roots.Count);
        Assert.Contains(roots, root => root.Id == 2);
    }

    [Fact]
    public void Deep_nesting_builds_chain()
    {
        var categories = new[]
        {
            Node(1, "Все"),
            Node(2, "Ткани", 1),
            Node(3, "Мебельные", 2),
            Node(4, "Велюр", 3),
        };

        var roots = ShopCatalogRepository.BuildCategoryTree(categories);

        var root = Assert.Single(roots);
        var fabrics = Assert.Single(root.Дети);
        var furniture = Assert.Single(fabrics.Дети);
        var velvet = Assert.Single(furniture.Дети);

        Assert.Equal(4, velvet.Id);
    }

    [Fact]
    public void Product_counts_are_summed_over_subtree()
    {
        var categories = new[]
        {
            Node(1, "Все", productCount: 1),
            Node(2, "Ткани", 1, productCount: 2),
            Node(3, "Велюр", 2, productCount: 3),
        };

        var roots = ShopCatalogRepository.BuildCategoryTree(categories);

        var root = Assert.Single(roots);
        Assert.Equal(6, root.КоличествоТоваров);
        Assert.Equal(5, Assert.Single(root.Дети).КоличествоТоваров);
    }

    [Fact]
    public void Roots_keep_their_order()
    {
        var categories = new[]
        {
            Node(10, "A", order: 2),
            Node(20, "B", order: 1),
            Node(30, "C", 20, order: 0),
        };

        var roots = ShopCatalogRepository.BuildCategoryTree(categories);

        Assert.Equal(new[] { 20, 10 }, roots.Select(root => root.Id));
        Assert.Equal(new[] { 30 }, roots[0].Дети.Select(child => child.Id));
    }

    [Fact]
    public void Parent_appearing_after_child_is_linked()
    {
        var categories = new[]
        {
            Node(2, "Ребёнок", 1),
            Node(1, "Родитель"),
        };

        var roots = ShopCatalogRepository.BuildCategoryTree(categories);

        var root = Assert.Single(roots);
        Assert.Equal(1, root.Id);
        Assert.Equal(2, Assert.Single(root.Дети).Id);
    }
}

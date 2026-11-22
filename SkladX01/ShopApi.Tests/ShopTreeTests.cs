using ShopApi.Dtos;
using ShopApi.Repositories;
using Xunit;

namespace ShopApi.Tests;

/// <summary>
/// Граничные случаи сборки дерева групп номенклатуры (без БД):
/// пустой список, «осиротевшие» узлы, глубокая вложенность, порядок корней.
/// </summary>
public class ShopTreeTests
{
    private static ГруппаВитриныDto Node(int id, string name, int? parentId = null) =>
        new() { Id = id, Название = name, РодительId = parentId };

    [Fact]
    public void Empty_list_returns_empty_tree()
    {
        var roots = ShopCatalogRepository.BuildTree([]);

        Assert.Empty(roots);
    }

    [Fact]
    public void Single_root_with_children()
    {
        var groups = new[]
        {
            Node(1, "Все"),
            Node(2, "Крепёж", 1),
            Node(3, "Ткани", 1),
        };

        var roots = ShopCatalogRepository.BuildTree(groups);

        var root = Assert.Single(roots);
        Assert.Equal(1, root.Id);
        Assert.Equal(new[] { 2, 3 }, root.Дети.Select(child => child.Id));
    }

    [Fact]
    public void Orphan_node_becomes_root()
    {
        var groups = new[]
        {
            Node(1, "Все"),
            Node(2, "Сирота", parentId: 999), // родителя нет в списке
        };

        var roots = ShopCatalogRepository.BuildTree(groups);

        Assert.Equal(2, roots.Count);
        Assert.Contains(roots, root => root.Id == 2);
    }

    [Fact]
    public void Deep_nesting_builds_chain()
    {
        var groups = new[]
        {
            Node(1, "Все"),
            Node(2, "Ткани", 1),
            Node(3, "Мебельные", 2),
            Node(4, "Велюр", 3),
        };

        var roots = ShopCatalogRepository.BuildTree(groups);

        var root = Assert.Single(roots);
        var level2 = Assert.Single(root.Дети);
        var level3 = Assert.Single(level2.Дети);
        var level4 = Assert.Single(level3.Дети);
        Assert.Equal(4, level4.Id);
        Assert.Empty(level4.Дети);
    }

    [Fact]
    public void Multiple_roots_preserve_input_order()
    {
        var groups = new[]
        {
            Node(10, "A"),
            Node(20, "B"),
            Node(30, "C", 20),
        };

        var roots = ShopCatalogRepository.BuildTree(groups);

        Assert.Equal(new[] { 10, 20 }, roots.Select(root => root.Id));
        Assert.Equal(new[] { 30 }, roots[1].Дети.Select(child => child.Id));
    }

    [Fact]
    public void Parent_appearing_after_child_is_linked()
    {
        var groups = new[]
        {
            Node(2, "Ребёнок", 1), // родитель ниже в списке
            Node(1, "Родитель"),
        };

        var roots = ShopCatalogRepository.BuildTree(groups);

        var root = Assert.Single(roots);
        Assert.Equal(1, root.Id);
        Assert.Equal(2, Assert.Single(root.Дети).Id);
    }
}

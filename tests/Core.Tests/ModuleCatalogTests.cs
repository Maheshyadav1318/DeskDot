using System.Collections.Generic;
using DeskDot.Core.Modules;
using Xunit;

namespace DeskDot.Core.Tests;

public sealed class ModuleCatalogTests
{
    [Fact]
    public void Catalog_ContainsAllThirteenUniqueModulesWithPuaIcons()
    {
        Assert.Equal(13, ModuleCatalog.All.Count);

        HashSet<string> ids = [];
        foreach (ModuleDescriptor descriptor in ModuleCatalog.All)
        {
            Assert.True(ids.Add(descriptor.Id), $"Duplicate module id: {descriptor.Id}");
            Assert.False(string.IsNullOrWhiteSpace(descriptor.DisplayName));
            Assert.False(string.IsNullOrWhiteSpace(descriptor.Description));
            Assert.Equal(1, descriptor.IconGlyph.Length);
            char glyph = descriptor.IconGlyph[0];
            Assert.InRange(glyph, '\uE000', '\uF8FF');
        }
    }
}

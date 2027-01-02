using Blasphemous.CustomBackgrounds.MainMenu;
using System;
using System.Collections.Generic;
using Xunit;

namespace Blasphemous.CustomBackgrounds.Tests;

public sealed class LoadingScreenHierarchyTests
{
    [Fact]
    public void Container_is_the_enclosing_UI_LOADING_hierarchy_under_the_controller()
    {
        object container = new();
        List<string> localLookups = new();
        List<string> sceneLookups = new();

        object resolved = LoadingScreenHierarchy.ResolveContainer(
            path =>
            {
                localLookups.Add(path);
                return container;
            },
            path =>
            {
                sceneLookups.Add(path);
                return new object();
            });

        Assert.Same(container, resolved);
        Assert.Equal(new[] { "Content/UI_LOADING" }, localLookups);
        Assert.Empty(sceneLookups);
    }

    [Fact]
    public void Scene_fallback_addresses_the_same_loading_container_not_the_native_background_layer()
    {
        object container = new();
        List<string> lookups = new();

        object resolved = LoadingScreenHierarchy.ResolveContainer<object>(
            path =>
            {
                lookups.Add(path);
                return null!;
            },
            path =>
            {
                lookups.Add(path);
                return container;
            });

        Assert.Same(container, resolved);
        Assert.Equal(new[] { "Content/UI_LOADING", "Game UI/Content/UI_LOADING" }, lookups);
        Assert.DoesNotContain(lookups, path => path.IndexOf("loadWidget", StringComparison.Ordinal) >= 0);
    }

    [Fact]
    public void Missing_container_is_reported_as_null_instead_of_falling_back_to_a_native_layer()
    {
        object? resolved = LoadingScreenHierarchy.ResolveContainer<object>(
            _ => null!,
            _ => null!);

        Assert.Null(resolved);
    }
}

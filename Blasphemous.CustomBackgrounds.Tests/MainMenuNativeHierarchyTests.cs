using Blasphemous.CustomBackgrounds.MainMenu;
using System;
using System.Collections.Generic;
using Xunit;

namespace Blasphemous.CustomBackgrounds.Tests;

public sealed class MainMenuNativeHierarchyTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Counterpart_toggles_both_native_layers_beneath_Menu_and_ignores_same_named_children_of_the_owner(bool active)
    {
        FakeTransform owner = new("UI_MAINMENU");
        FakeTransform menu = owner.AddChild("Menu");
        FakeTransform staticLayer = menu.AddChild("StaticBackground");
        FakeTransform animatedLayer = menu.AddChild("AnimatedBackgroundRoot");
        FakeTransform decoyStatic = owner.AddChild("StaticBackground");
        FakeTransform decoyAnimated = owner.AddChild("AnimatedBackgroundRoot");
        owner.Active = false;
        menu.Active = false;
        staticLayer.Active = !active;
        animatedLayer.Active = !active;
        decoyStatic.Active = !active;
        decoyAnimated.Active = !active;
        List<FakeTransform> changed = new();

        MainMenuNativeHierarchy.SetBackgroundLayersActive(
            owner,
            (parent, childName) => parent.FindDirectChild(childName),
            (node, value) =>
            {
                node.Active = value;
                changed.Add(node);
            },
            active);

        Assert.Equal(new[] { staticLayer, animatedLayer }, changed);
        Assert.Equal(active, staticLayer.Active);
        Assert.Equal(active, animatedLayer.Active);
        Assert.Equal(!active, decoyStatic.Active);
        Assert.Equal(!active, decoyAnimated.Active);
        Assert.False(owner.Active);
        Assert.False(menu.Active);
    }

    [Fact]
    public void Missing_Menu_child_is_diagnosed_without_touching_same_named_layers_on_the_owner()
    {
        FakeTransform owner = new("UI_MAINMENU");
        FakeTransform decoyStatic = owner.AddChild("StaticBackground");
        FakeTransform decoyAnimated = owner.AddChild("AnimatedBackgroundRoot");
        List<FakeTransform> changed = new();

        InvalidOperationException failure = Assert.Throws<InvalidOperationException>(() =>
            MainMenuNativeHierarchy.SetBackgroundLayersActive(
                owner,
                (parent, childName) => parent.FindDirectChild(childName),
                (node, value) =>
                {
                    node.Active = value;
                    changed.Add(node);
                },
                true));

        Assert.Empty(changed);
        Assert.False(decoyStatic.Active);
        Assert.False(decoyAnimated.Active);
        Assert.Contains("NewMainMenu", failure.Message);
        Assert.Contains("'Menu'", failure.Message);
    }

    [Theory]
    [InlineData("StaticBackground")]
    [InlineData("AnimatedBackgroundRoot")]
    public void Missing_layer_beneath_Menu_fails_before_changing_either_layer(string missingLayer)
    {
        FakeTransform owner = new("UI_MAINMENU");
        FakeTransform menu = owner.AddChild("Menu");
        string presentLayer = missingLayer == "StaticBackground" ? "AnimatedBackgroundRoot" : "StaticBackground";
        FakeTransform present = menu.AddChild(presentLayer);
        FakeTransform wrongLevel = owner.AddChild(missingLayer);
        List<FakeTransform> changed = new();

        InvalidOperationException failure = Assert.Throws<InvalidOperationException>(() =>
            MainMenuNativeHierarchy.SetBackgroundLayersActive(
                owner,
                (parent, childName) => parent.FindDirectChild(childName),
                (node, value) =>
                {
                    node.Active = value;
                    changed.Add(node);
                },
                true));

        Assert.Empty(changed);
        Assert.False(present.Active);
        Assert.False(wrongLevel.Active);
        Assert.Contains("NewMainMenu", failure.Message);
        Assert.Contains($"'Menu/{missingLayer}'", failure.Message);
    }

    [Fact]
    public void Native_activation_failure_is_propagated_rather_than_reported_as_success()
    {
        FakeTransform owner = new("UI_MAINMENU");
        FakeTransform menu = owner.AddChild("Menu");
        FakeTransform staticLayer = menu.AddChild("StaticBackground");
        FakeTransform animatedLayer = menu.AddChild("AnimatedBackgroundRoot");
        InvalidOperationException nativeFailure = new("native activation rejected");
        List<FakeTransform> attempted = new();

        InvalidOperationException failure = Assert.Throws<InvalidOperationException>(() =>
            MainMenuNativeHierarchy.SetBackgroundLayersActive(
                owner,
                (parent, childName) => parent.FindDirectChild(childName),
                (node, value) =>
                {
                    attempted.Add(node);
                    if (ReferenceEquals(node, animatedLayer))
                    {
                        throw nativeFailure;
                    }

                    node.Active = value;
                },
                true));

        Assert.Same(nativeFailure, failure);
        Assert.Equal(new[] { staticLayer, animatedLayer }, attempted);
        Assert.True(staticLayer.Active);
        Assert.False(animatedLayer.Active);
    }

    private sealed class FakeTransform
    {
        private readonly List<FakeTransform> _children = new();

        internal FakeTransform(string name)
        {
            Name = name;
        }

        internal string Name { get; }

        internal bool Active { get; set; }

        internal FakeTransform AddChild(string name)
        {
            FakeTransform child = new(name);
            _children.Add(child);
            return child;
        }

        internal FakeTransform FindDirectChild(string name)
        {
            return _children.Find(child => string.Equals(child.Name, name, StringComparison.Ordinal));
        }
    }
}

using Blasphemous.CustomBackgrounds.MainMenu;
using System;
using System.Collections.Generic;
using System.Reflection;
using Xunit;

namespace Blasphemous.CustomBackgrounds.Tests;

public sealed class NativeMemberAccessTests
{
    [Fact]
    public void Bound_method_invokes_the_real_nonpublic_member_without_warnings()
    {
        NativeTarget target = new();
        List<string> missing = new();
        NativeMethodAccess access = BindMethod("Advance", missing);

        Assert.True(access.IsBound);
        access.Invoke(target);

        Assert.Equal(7, target.Value);
        Assert.Empty(missing);
    }

    [Fact]
    public void Missing_method_is_reported_at_bind_and_fails_with_a_controlled_diagnostic()
    {
        NativeTarget target = new();
        List<string> missing = new();
        NativeMethodAccess access = NativeMethodAccess.Bind(
            typeof(NativeTarget),
            "Absent",
            typeof(NativeTarget).GetMethod("Absent", BindingFlags.Instance | BindingFlags.NonPublic),
            missing.Add);

        Assert.False(access.IsBound);
        string report = Assert.Single(missing);
        Assert.Contains("Absent", report);
        NativeMemberAccessException failure = Assert.Throws<NativeMemberAccessException>(() => access.Invoke(target));
        Assert.Contains("Absent", failure.Message);
        Assert.Contains("not bound", failure.Message);
        Assert.Equal(9, target.Value);
    }

    [Fact]
    public void Reflection_wrapper_exposes_the_underlying_method_exception_instead_of_TargetInvocationException()
    {
        NativeTarget target = new();
        List<string> missing = new();
        NativeMethodAccess access = BindMethod("Fail", missing);

        NativeMemberAccessException failure = Assert.Throws<NativeMemberAccessException>(() => access.Invoke(target));

        Assert.Same(target.Failure, failure.InnerException);
        Assert.Contains("inner marker", failure.Message);
        Assert.Contains("InvalidOperationException", failure.Message);
        Assert.Empty(missing);
    }

    [Fact]
    public void Bound_and_missing_fields_use_the_same_safe_binding_contract()
    {
        NativeTarget target = new();
        List<string> missing = new();
        NativeFieldAccess bound = NativeFieldAccess.Bind(
            typeof(NativeTarget),
            "_value",
            typeof(NativeTarget).GetField("_value", BindingFlags.Instance | BindingFlags.NonPublic),
            missing.Add);

        Assert.True(bound.IsBound);
        Assert.True(bound.TryGetValue(target, out object? value));
        Assert.Equal(9, value);
        Assert.Empty(missing);

        Assert.False(bound.TryGetValue(new object(), out object? wrongTargetValue));
        Assert.Null(wrongTargetValue);
        string readFailure = Assert.Single(missing);
        Assert.Contains("_value", readFailure);
        Assert.Contains("could not be read", readFailure);
        missing.Clear();

        NativeFieldAccess absent = NativeFieldAccess.Bind(
            typeof(NativeTarget),
            "absentLabel",
            typeof(NativeTarget).GetField("absentLabel", BindingFlags.Instance | BindingFlags.NonPublic),
            missing.Add);
        Assert.False(absent.IsBound);
        Assert.False(absent.TryGetValue(target, out object? absentValue));
        Assert.Null(absentValue);
        Assert.Contains("absentLabel", Assert.Single(missing));
    }

    private static NativeMethodAccess BindMethod(string name, List<string> missing)
    {
        return NativeMethodAccess.Bind(
            typeof(NativeTarget),
            name,
            typeof(NativeTarget).GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic),
            missing.Add);
    }

    private sealed class NativeTarget
    {
        private int _value = 9;

        internal int Value => _value;

        internal InvalidOperationException Failure { get; } = new("inner marker");

        private void Advance()
        {
            _value -= 2;
        }

        private void Fail()
        {
            throw Failure;
        }
    }
}

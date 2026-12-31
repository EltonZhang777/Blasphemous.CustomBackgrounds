using Blasphemous.CustomBackgrounds.StartupLogo;
using Blasphemous.CustomBackgrounds.StartupLogo.Core;
using System;
using System.IO;
using Xunit;

namespace Blasphemous.CustomBackgrounds.Tests.StartupLogo;

public sealed class StartupLogoMediaPreparationTests
{
    [Fact]
    public void StaticPreparation_IsAvailableImmediatelyWhenConstructionReturns()
    {
        string path = ProbeFixturePath("letterbox.png");
        byte[] expected = File.ReadAllBytes(path);

        StartupLogoMediaPreparation preparation = new(path, null);

        Assert.True(preparation.TryTake(out StartupLogoMediaLoadResult result));
        Assert.NotNull(result);
        Assert.True(result.Succeeded);
        Assert.Null(result.FailureReason);
        Assert.Equal(expected, result.Bytes);
        Assert.Equal(320, result.Header.Width);
        Assert.Equal(240, result.Header.Height);
        Assert.Null(result.AnimationPlan);
        Assert.False(preparation.TryTake(out StartupLogoMediaLoadResult second));
        Assert.Null(second);
    }

    [Fact]
    public void AnimatedPreparation_IsAvailableImmediatelyWithCompleteExactFramePlan()
    {
        StartupLogoMediaPreparation preparation = new(
            ProbeFixturePath("animated-cycle.png"),
            new StartupLogoAnimationImport(160, 160, 0.25f));

        Assert.True(preparation.TryTake(out StartupLogoMediaLoadResult result));
        Assert.NotNull(result);
        Assert.True(result.Succeeded);
        Assert.Null(result.FailureReason);
        Assert.Equal(728, result.Bytes.Length);
        Assert.Equal(480, result.Header.Width);
        Assert.Equal(160, result.Header.Height);
        Assert.NotNull(result.AnimationPlan);
        Assert.Equal(3, result.AnimationPlan.FrameCount);
        Assert.Equal(0.25f, result.AnimationPlan.SecondsPerFrame);
    }

    [Fact]
    public void UnusableAnimationGeometry_IsAnAvailableFailureWithoutRetainedMedia()
    {
        StartupLogoMediaPreparation preparation = new(
            ProbeFixturePath("animated-incomplete.png"),
            new StartupLogoAnimationImport(160, 160, 0.25f));

        Assert.True(preparation.TryTake(out StartupLogoMediaLoadResult result));
        Assert.NotNull(result);
        Assert.False(result.Succeeded);
        Assert.Contains("not usable", result.FailureReason, StringComparison.Ordinal);
        Assert.Null(result.Bytes);
        Assert.Null(result.Header);
        Assert.Null(result.AnimationPlan);
    }

    [Theory]
    [InlineData("corrupt.png")]
    [InlineData("bad-crc.png")]
    [InlineData("missing.png")]
    public void InvalidOrMissingFile_IsAnAvailableFailureWithoutRetainedMedia(string fixtureName)
    {
        string path = fixtureName == "missing.png"
            ? Path.Combine(Path.GetDirectoryName(ProbeFixturePath("corrupt.png"))!, fixtureName)
            : ProbeFixturePath(fixtureName);

        StartupLogoMediaPreparation preparation = new(path, null);

        Assert.True(preparation.TryTake(out StartupLogoMediaLoadResult result));
        Assert.NotNull(result);
        Assert.False(result.Succeeded);
        Assert.False(string.IsNullOrWhiteSpace(result.FailureReason));
        Assert.Null(result.Bytes);
        Assert.Null(result.Header);
        Assert.Null(result.AnimationPlan);
    }

    [Fact]
    public void Cancel_DiscardsPreparedBytesAndMakesTheResultUnavailable()
    {
        StartupLogoMediaPreparation preparation = new(ProbeFixturePath("letterbox.png"), null);

        preparation.Cancel();

        Assert.False(preparation.TryTake(out StartupLogoMediaLoadResult result));
        Assert.Null(result);
        Assert.False(preparation.TryTake(out result));
        Assert.Null(result);
    }

    [Fact]
    public void SuccessfulInlinePreparation_ReportsValidationTraceOnlyAfterSuccess()
    {
        StartupLogoMediaPreparation preparation = new(ProbeFixturePath("letterbox.png"), null);

        Assert.True(preparation.TryGetInlinePreparationSuccessTrace(
            "probe-success",
            StartupLogoPreparationAction.PrepareStatic,
            out string trace));
        Assert.Equal(
            "[InlinePreparationComplete] Startup logo 'probe-success' was read and structurally validated during mod initialization (PrepareStatic); main-thread decoding is still pending.",
            trace);

        Assert.True(preparation.TryTake(out StartupLogoMediaLoadResult result));
        Assert.NotNull(result);
        Assert.True(result.Succeeded);
    }

    [Theory]
    [InlineData("corrupt.png")]
    [InlineData("bad-crc.png")]
    [InlineData("missing.png")]
    public void FailedInlinePreparation_DoesNotReportSuccessAndStillReportsFailureDiagnostic(string fixtureName)
    {
        string path = fixtureName == "missing.png"
            ? Path.Combine(Path.GetDirectoryName(ProbeFixturePath("corrupt.png"))!, fixtureName)
            : ProbeFixturePath(fixtureName);
        StartupLogoMediaPreparation preparation = new(path, null);

        Assert.False(preparation.TryGetInlinePreparationSuccessTrace(
            "probe-failure",
            StartupLogoPreparationAction.PrepareStatic,
            out string trace));
        Assert.Null(trace);

        Assert.True(preparation.TryTake(out StartupLogoMediaLoadResult result));
        Assert.NotNull(result);
        Assert.False(result.Succeeded);
        Assert.False(string.IsNullOrWhiteSpace(result.FailureReason));

        StartupLogoCoordinator coordinator = new();
        coordinator.Register(StartupLogoTestData.Static(), "author.mod");
        coordinator.LoadSelection(StartupLogoSelection.FromConfiguration("Hero"));
        coordinator.BeginPreparation();
        Assert.True(coordinator.ReportPreparationFailed(result.FailureReason));

        StartupLogoDiagnostic diagnostic = Assert.Single(coordinator.DrainDiagnostics());
        Assert.Equal(StartupLogoDiagnosticCode.PreparationFailed, diagnostic.Code);
        Assert.Contains(result.FailureReason, diagnostic.Message, StringComparison.Ordinal);
    }

    private static string ProbeFixturePath(string name)
    {
        string directory = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory,
            "..",
            "..",
            "..",
            "..",
            "Blasphemous.CustomBackgrounds.TestMod",
            "StartupLogoProbeData"));
        return Path.Combine(directory, name);
    }
}

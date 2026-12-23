using Blasphemous.CustomBackgrounds.Components.Animations;
using Blasphemous.ModdingAPI.Files;
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using Xunit;

namespace Blasphemous.CustomBackgrounds.Tests.Animations;

public class PublicAnimationImportCompatibilityTests
{
    [Fact]
    public void PublicTryImportAnimation_RetainsLegacyLoaderAndDoesNotEnterNewBackgroundPolicy()
    {
        MethodInfo method = typeof(Blasphemous.CustomBackgrounds.Main).GetMethod(
            "TryImportAnimation",
            BindingFlags.Public | BindingFlags.Static,
            null,
            new[]
            {
                typeof(FileHandler),
                typeof(string),
                typeof(AnimationImportInfo),
                typeof(AnimationInfo).MakeByRefType()
            },
            null);

        Assert.NotNull(method);
        Assert.Equal(typeof(bool), method.ReturnType);

        IList<MethodBase> calledMethods = ReadCalledMethods(method);
        Assert.Contains(
            calledMethods,
            called => called.DeclaringType == typeof(FileHandler)
                && called.Name == nameof(FileHandler.LoadDataAsFixedSpritesheet));
        Assert.Contains(
            calledMethods,
            called => called.DeclaringType == typeof(AnimationInfo) && called.Name == ".ctor");
        Assert.DoesNotContain(
            calledMethods,
            called => called.DeclaringType == typeof(Blasphemous.CustomBackgrounds.Main)
                && called.Name == "ImportAnimation");
        Assert.DoesNotContain(
            calledMethods,
            called => called.DeclaringType == typeof(AnimationImportPolicy)
                || called.DeclaringType == typeof(AnimationImportAdapter)
                || called.DeclaringType == typeof(AnimationImportInfoJsonConverter));
    }

    [Theory]
    [InlineData(typeof(AnimationContentKind))]
    [InlineData(typeof(AnimationImportRequest))]
    [InlineData(typeof(AnimationCell))]
    [InlineData(typeof(AnimationImportPlan))]
    [InlineData(typeof(AnimationImportValueKind))]
    [InlineData(typeof(AnimationImportValue))]
    [InlineData(typeof(AnimationImportSettings))]
    [InlineData(typeof(AnimationImportPolicy))]
    [InlineData(typeof(AnimationImportInfoJsonConverter))]
    [InlineData(typeof(AnimationImportAdapter))]
    public void NewImportImplementationTypes_AreNotPartOfThePublicApi(Type implementationType)
    {
        Assert.False(implementationType.IsVisible);
        Assert.False(implementationType.IsPublic);
        Assert.False(implementationType.IsNestedPublic);
    }

    [Fact]
    public void AnimationImportInfo_PreservesLegacyPublicMembersWithoutExposingRawSettings()
    {
        BindingFlags publicInstance = BindingFlags.Public | BindingFlags.Instance;

        Assert.NotNull(typeof(AnimationImportInfo).GetProperty("Width", publicInstance));
        Assert.NotNull(typeof(AnimationImportInfo).GetProperty("Height", publicInstance));
        Assert.NotNull(typeof(AnimationImportInfo).GetProperty("SecondsPerFrame", publicInstance));
        Assert.NotNull(typeof(AnimationImportInfo).GetConstructor(new[]
        {
            typeof(string), typeof(string), typeof(int), typeof(int), typeof(float)
        }));
        Assert.Null(typeof(AnimationImportInfo).GetProperty("ImportSettings", publicInstance));
        Assert.True(typeof(AnimationImportException).IsVisible);
        Assert.True(typeof(AnimationImportFailureKind).IsVisible);
    }

    private static IList<MethodBase> ReadCalledMethods(MethodInfo method)
    {
        MethodBody body = method.GetMethodBody();
        Assert.NotNull(body);
        byte[] il = body.GetILAsByteArray();
        Assert.NotNull(il);

        var opCodes = new Dictionary<ushort, OpCode>();
        foreach (FieldInfo field in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
        {
            if (field.FieldType == typeof(OpCode))
            {
                var opCode = (OpCode)field.GetValue(null);
                opCodes[unchecked((ushort)opCode.Value)] = opCode;
            }
        }

        var calledMethods = new List<MethodBase>();
        int offset = 0;
        while (offset < il.Length)
        {
            byte code = il[offset++];
            ushort key = code == 0xfe
                ? (ushort)(0xfe00 | il[offset++])
                : code;
            OpCode opCode = opCodes[key];

            switch (opCode.OperandType)
            {
                case OperandType.InlineNone:
                    break;
                case OperandType.ShortInlineBrTarget:
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar:
                    offset += 1;
                    break;
                case OperandType.InlineVar:
                    offset += 2;
                    break;
                case OperandType.InlineBrTarget:
                case OperandType.InlineI:
                case OperandType.ShortInlineR:
                    offset += 4;
                    break;
                case OperandType.InlineI8:
                case OperandType.InlineR:
                    offset += 8;
                    break;
                case OperandType.InlineSwitch:
                    int branchCount = BitConverter.ToInt32(il, offset);
                    offset += 4 + (branchCount * 4);
                    break;
                case OperandType.InlineField:
                case OperandType.InlineMethod:
                case OperandType.InlineSig:
                case OperandType.InlineString:
                case OperandType.InlineTok:
                case OperandType.InlineType:
                    int token = BitConverter.ToInt32(il, offset);
                    offset += 4;
                    if (opCode.OperandType == OperandType.InlineMethod)
                    {
                        MemberInfo member = method.Module.ResolveMember(token);
                        if (member is MethodBase calledMethod)
                            calledMethods.Add(calledMethod);
                    }
                    break;
                default:
                    throw new InvalidOperationException(
                        $"Unsupported IL operand type {opCode.OperandType} for {opCode.Name}.");
            }
        }

        return calledMethods;
    }
}

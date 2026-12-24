using System;
using System.Reflection;

namespace Blasphemous.CustomBackgrounds.MainMenu;

/// <summary>A controlled failure crossing a reflected native-member boundary.</summary>
internal sealed class NativeMemberAccessException : Exception
{
    internal NativeMemberAccessException(string message)
        : base(message)
    { }

    internal NativeMemberAccessException(string message, Exception innerException)
        : base(message, innerException)
    { }
}

/// <summary>
/// Binds a cached native method and turns reflection failures into actionable diagnostics. This is
/// deliberately BCL-only so binding, missing-member and exception-unwrapping behaviour is testable
/// without starting Unity. Those tests establish the wrapper contract only; they do not establish
/// that Unity's Mono runtime exposes a particular game assembly member, which requires a real-game
/// probe. Reflection is used because direct calls to publicized private game members can throw
/// MethodAccessException at runtime.
/// </summary>
internal sealed class NativeMethodAccess
{
    private readonly string _description;
    private readonly MethodInfo _method;

    private NativeMethodAccess(string description, MethodInfo method)
    {
        _description = description;
        _method = method;
    }

    internal bool IsBound => _method != null;

    internal static NativeMethodAccess Bind(
        Type declaringType,
        string memberName,
        MethodInfo method,
        Action<string> reportMissing)
    {
        if (declaringType == null)
        {
            throw new ArgumentNullException(nameof(declaringType));
        }

        if (string.IsNullOrEmpty(memberName))
        {
            throw new ArgumentException("A native method name is required.", nameof(memberName));
        }

        string description = $"{declaringType.FullName}.{memberName}()";
        if (method == null)
        {
            reportMissing?.Invoke($"Background series native access could not bind '{description}'; dependent presentation will fail safely.");
            return new NativeMethodAccess(description, null);
        }

        return new NativeMethodAccess(description, method);
    }

    internal void Invoke(object target)
    {
        if (target == null)
        {
            throw new ArgumentNullException(nameof(target));
        }

        if (_method == null)
        {
            throw new NativeMemberAccessException($"Native member '{_description}' is not bound; the operation did not run.");
        }

        try
        {
            _method.Invoke(target, new object[0]);
        }
        catch (TargetInvocationException exception) when (exception.InnerException != null)
        {
            Exception inner = exception.InnerException;
            throw new NativeMemberAccessException(
                $"Native member '{_description}' failed with {inner.GetType().FullName}: {inner.Message}",
                inner);
        }
    }
}

/// <summary>Reads a cached native field without exposing its reflected shape to the adapter.</summary>
internal sealed class NativeFieldAccess
{
    private readonly string _description;
    private readonly FieldInfo _field;
    private readonly Action<string> _reportReadFailure;

    private NativeFieldAccess(string description, FieldInfo field, Action<string> reportReadFailure)
    {
        _description = description;
        _field = field;
        _reportReadFailure = reportReadFailure;
    }

    internal bool IsBound => _field != null;

    internal static NativeFieldAccess Bind(
        Type declaringType,
        string memberName,
        FieldInfo field,
        Action<string> reportMissing)
    {
        if (declaringType == null)
        {
            throw new ArgumentNullException(nameof(declaringType));
        }

        if (string.IsNullOrEmpty(memberName))
        {
            throw new ArgumentException("A native field name is required.", nameof(memberName));
        }

        string description = $"{declaringType.FullName}.{memberName}";
        if (field == null)
        {
            reportMissing?.Invoke($"Background series native access could not bind '{description}'; dependent label updates will be skipped.");
            return new NativeFieldAccess(description, null, reportMissing);
        }

        return new NativeFieldAccess(description, field, reportMissing);
    }

    internal bool TryGetValue(object target, out object value)
    {
        if (_field == null || target == null)
        {
            value = null;
            return false;
        }

        try
        {
            value = _field.GetValue(target);
            return true;
        }
        catch (Exception exception)
        {
            value = null;
            try
            {
                _reportReadFailure?.Invoke(
                    $"Background series native field '{_description}' could not be read with {exception.GetType().FullName}: {exception.Message}");
            }
            catch
            {
                // A diagnostic sink must not turn a best-effort label read into a presentation failure.
            }

            return false;
        }
    }
}

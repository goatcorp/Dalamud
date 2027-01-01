using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace Dalamud.Interface.Internal.Windows.SelfTest;

/// <summary>
/// Utility functions for self tests.
/// </summary>
internal static class SelfTestUtil
{
    /// <summary>
    /// Checks that a value equals the expected value.
    /// </summary>
    /// <typeparam name="T">The type of the values.</typeparam>
    /// <param name="expected">The expected value.</param>
    /// <param name="actual">The actual value.</param>
    /// <param name="expression">The checked expression.</param>
    /// <exception cref="InvalidOperationException">Thrown when the values differ.</exception>
    internal static void CheckEqual<T>(T expected, T actual, [CallerArgumentExpression(nameof(actual))] string expression = "")
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new InvalidOperationException($"Expected {expression} to be '{expected}', but it was '{actual}'");
    }

    /// <summary>
    /// Checks that an action throws an <see cref="IndexOutOfRangeException"/>.
    /// </summary>
    /// <param name="action">The action to run.</param>
    /// <param name="expression">The checked expression.</param>
    /// <exception cref="InvalidOperationException">Thrown when the action does not throw.</exception>
    internal static void CheckOutOfRange(Action action, [CallerArgumentExpression(nameof(action))] string expression = "")
    {
        try
        {
            action();
        }
        catch (IndexOutOfRangeException)
        {
            return;
        }

        throw new InvalidOperationException($"Expected {expression} to throw");
    }
}

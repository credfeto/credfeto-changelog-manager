using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.ChangeLog.Exceptions;
using Xunit;

namespace Credfeto.ChangeLog.Tests.Properties;

internal static class PropertyChecks
{
    // Generous for a single changelog-sized input; a case taking this long means a hang, not slow hardware.
    private static readonly TimeSpan CaseTimeout = TimeSpan.FromSeconds(10);

    private static readonly string? DomainExceptionNamespace = typeof(InvalidChangeLogException).Namespace;

    // Writes the text to a new, uniquely named changelog file in the folder and returns its path
    public static async ValueTask<string> WriteChangeLogAsync(
        string folder,
        string text,
        CancellationToken cancellationToken
    )
    {
        string changeLogFileName = Path.Combine(folder, $"{Guid.NewGuid():N}.md");
        await File.WriteAllTextAsync(
            path: changeLogFileName,
            contents: text,
            encoding: Encoding.UTF8,
            cancellationToken: cancellationToken
        );

        return changeLogFileName;
    }

    public static Task<string> ReadChangeLogAsync(string changeLogFileName, CancellationToken cancellationToken)
    {
        return File.ReadAllTextAsync(
            path: changeLogFileName,
            encoding: Encoding.UTF8,
            cancellationToken: cancellationToken
        );
    }

    // Runs the action under the case timeout and asserts it either succeeds or fails with a domain exception.
    // The library reports invalid input with its own exception types; anything else (including a
    // TimeoutException from RunWithTimeoutAsync) is an unexpected failure.
    public static async Task AssertCompletesWithExpectedOutcomeAsync(
        Func<Task> action,
        CancellationToken cancellationToken
    )
    {
        Exception? exception = await Record.ExceptionAsync(() =>
            RunWithTimeoutAsync(action: action, cancellationToken: cancellationToken)
        );

        Assert.True(
            condition: exception is null || IsDomainException(exception),
            userMessage: exception?.ToString() ?? "no exception"
        );
    }

    private static Task RunWithTimeoutAsync(Func<Task> action, CancellationToken cancellationToken)
    {
        return Task.Run(function: action, cancellationToken: cancellationToken)
            .WaitAsync(timeout: CaseTimeout, cancellationToken: cancellationToken);
    }

    // Input the library rejects with one of its own exceptions yields null (nothing to check)
    public static async ValueTask<T?> TryAsync<T>(Func<ValueTask<T>> action)
        where T : class
    {
        try
        {
            return await action();
        }
        catch (Exception exception) when (IsDomainException(exception))
        {
            return null;
        }
    }

    public static bool IsDomainException(Exception exception)
    {
        return StringComparer.Ordinal.Equals(x: exception.GetType().Namespace, y: DomainExceptionNamespace);
    }
}

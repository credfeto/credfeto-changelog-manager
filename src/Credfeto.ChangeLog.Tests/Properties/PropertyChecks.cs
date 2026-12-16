using System;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.ChangeLog.Exceptions;

namespace Credfeto.ChangeLog.Tests.Properties;

internal static class PropertyChecks
{
    // Generous for a single changelog-sized input; a case taking this long means a hang, not slow hardware.
    private static readonly TimeSpan CaseTimeout = TimeSpan.FromSeconds(10);

    private static readonly string? DomainExceptionNamespace = typeof(InvalidChangeLogException).Namespace;

    public static Task RunWithTimeoutAsync(Func<Task> action, CancellationToken cancellationToken)
    {
        return Task.Run(function: action, cancellationToken: cancellationToken)
            .WaitAsync(timeout: CaseTimeout, cancellationToken: cancellationToken);
    }

    // The library reports invalid input with its own exception types; anything else (including a
    // TimeoutException from RunWithTimeoutAsync) is an unexpected failure.
    public static bool IsExpectedOutcome(Exception? exception)
    {
        return exception is null || IsDomainException(exception);
    }

    public static bool IsDomainException(Exception exception)
    {
        return StringComparer.Ordinal.Equals(x: exception.GetType().Namespace, y: DomainExceptionNamespace);
    }

    public static string Describe(Exception? exception)
    {
        return exception?.ToString() ?? "no exception";
    }
}

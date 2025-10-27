using System.Runtime.CompilerServices;

namespace CrmApp.Extensions;

/// <summary>
/// Provides extension methods for IAsyncEnumerable to support cancellation in frameworks
/// that do not have built-in support for [EnumeratorCancellation] in `await foreach`.
/// </summary>
public static class AsyncEnumerableExtensions
{
    /// <summary>
    /// Creates an async enumerable that will be canceled when the specified token is canceled.
    /// </summary>
    public static async IAsyncEnumerable<T> WithCancellation<T>(
        this IAsyncEnumerable<T> source,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        // Get the async enumerator, passing the cancellation token.
        // This is the crucial step that `await foreach` does not do by default in .NET 6.
        await using var enumerator = source.GetAsyncEnumerator(cancellationToken);

        // Manually iterate through the enumerator.
        while (await enumerator.MoveNextAsync().ConfigureAwait(false))
        {
            // Yield the current item. If the loop is exited (e.g., via cancellation),
            // the enumeration will stop.
            yield return enumerator.Current;
        }
    }
}

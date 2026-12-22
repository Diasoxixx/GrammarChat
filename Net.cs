namespace GrammarChat;

/// <summary>Thrown inside a request for failures worth one more try, such as a busy server.</summary>
public sealed class TransientException(string message) : Exception(message);

public static class Net
{
    /// <summary>
    /// Runs a request with your timeout. A timeout or a busy server gets one more try, if that is turned on.
    /// </summary>
    public static async Task<T> WithTimeoutAsync<T>(
        Configuration config, string service, CancellationToken token, Func<CancellationToken, Task<T>> request,
        int? timeoutSeconds = null, bool? retry = null)
    {
        var seconds = Math.Clamp(timeoutSeconds ?? config.TimeoutSeconds, 2, 120);
        var attempts = retry ?? config.RetryOnTimeout ? 2 : 1;

        for (var attempt = 1; ; attempt++)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromSeconds(seconds));
            try
            {
                return await request(timeout.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!token.IsCancellationRequested)
            {
                if (attempt < attempts) continue;
                throw new TimeoutException(
                    $"{service} did not answer within {seconds} seconds. Try again, raise the timeout in Connection, or pick a faster model.");
            }
            catch (TransientException) when (attempt < attempts)
            {
                await Task.Delay(1000, token).ConfigureAwait(false);
            }
            catch (TransientException e)
            {
                throw new HttpRequestException(e.Message);
            }
        }
    }
}

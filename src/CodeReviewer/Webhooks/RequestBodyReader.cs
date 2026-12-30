using Microsoft.AspNetCore.Http.Features;

namespace CodeReviewer.Webhooks;

/// <summary>Reads a whole request body within a size and time limit, with or without a declared length.</summary>
internal static class RequestBodyReader
{
    private const int InitialBufferBytes = 64 * 1024;

    public static async Task<BodyReadResult> ReadAsync(
        HttpContext context,
        long maxBytes,
        TimeSpan timeout,
        TimeProvider timeProvider)
    {
        if (context.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } sizeLimit)
        {
            sizeLimit.MaxRequestBodySize = maxBytes;
        }

        using CancellationTokenSource deadline = new(timeout, timeProvider);
        using CancellationTokenSource cancellation =
            CancellationTokenSource.CreateLinkedTokenSource(deadline.Token, context.RequestAborted);
        try
        {
            return await ReadAsync(context.Request.Body, maxBytes, cancellation.Token);
        }
        catch (BadHttpRequestException exception)
        {
            return BodyReadResult.Failed(exception.StatusCode);
        }
        catch (IOException)
        {
            return BodyReadResult.Failed(StatusCodes.Status400BadRequest);
        }
        catch (OperationCanceledException) when (!context.RequestAborted.IsCancellationRequested)
        {
            return BodyReadResult.Failed(StatusCodes.Status408RequestTimeout);
        }
    }

    private static async Task<BodyReadResult> ReadAsync(Stream body, long maxBytes, CancellationToken cancellationToken)
    {
        // One byte more than the limit tells a body of exactly the limit from a larger one.
        int maxBufferBytes = (int)Math.Min(maxBytes, Array.MaxLength - 1) + 1;
        byte[] buffer = new byte[Math.Min(InitialBufferBytes, maxBufferBytes)];
        int length = 0;
        while (true)
        {
            int read = await body.ReadAsync(buffer.AsMemory(length), cancellationToken);
            if (read == 0)
            {
                return BodyReadResult.Complete(buffer.AsMemory(0, length));
            }

            length += read;
            if (length == maxBufferBytes)
            {
                return BodyReadResult.Failed(StatusCodes.Status413PayloadTooLarge);
            }

            if (length == buffer.Length)
            {
                Array.Resize(ref buffer, (int)Math.Min(buffer.Length * 2L, maxBufferBytes));
            }
        }
    }
}

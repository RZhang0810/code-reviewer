namespace CodeReviewer.GitLab;

/// <summary>A response body exceeded the limit that protects this process's memory.</summary>
internal sealed class ResponseTooLargeException(int maximumBytes)
    : Exception($"The response is larger than {maximumBytes} bytes.");

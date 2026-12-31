using System;

namespace VideoDownloader.App.Services.YouTube;

public sealed class YouTubeAccountRequiredException : InvalidOperationException
{
    public YouTubeAccountRequiredException(string message)
        : base(message)
    {
    }

    public YouTubeAccountRequiredException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

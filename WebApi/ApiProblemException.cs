namespace WebApi;

public sealed class ApiProblemException : Exception
{
    public ApiProblemException(int statusCode, string title, string? reason = null)
        : base(title)
    {
        StatusCode = statusCode;
        Title = title;
        Reason = reason;
    }

    public int StatusCode { get; }

    public string Title { get; }

    public string? Reason { get; }
}

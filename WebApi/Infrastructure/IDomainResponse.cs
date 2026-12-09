namespace WebApi.Infrastructure;

public interface IDomainResponse
{
    int Code { get; }
    string? Reason { get; }
}

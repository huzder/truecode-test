namespace Common;

public interface IDomainResponse
{
    int Code { get; }
    string? Reason { get; }
}

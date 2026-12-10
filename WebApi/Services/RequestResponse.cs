using System.Text.Json.Serialization;
using Common;

namespace WebApi.Services;

public abstract record RequestResponse(
    [property: JsonIgnore] int Code,
    [property: JsonIgnore] string? Reason = null) : IDomainResponse;

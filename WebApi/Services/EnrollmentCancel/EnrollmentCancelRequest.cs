using Common;
using Microsoft.AspNetCore.Mvc;

namespace WebApi.Services.EnrollmentCancel;

public sealed class EnrollmentCancelRequest : DomainRequestBase
{
    [FromRoute(Name = "id")]
    public long Id { get; init; }
}

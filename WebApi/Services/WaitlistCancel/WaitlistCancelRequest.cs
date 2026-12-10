using Common;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace WebApi.Services.WaitlistCancel;

public sealed class WaitlistCancelRequest : DomainRequestBase
{
    [BindRequired]
    [FromRoute(Name = "id")]
    public long WaitlistEntryId { get; init; }
}

using Common;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace WebApi.Services.RoomLoad;

public sealed class RoomLoadRequest : DomainRequestBase
{
    [BindRequired]
    [FromQuery(Name = "from")]
    public DateOnly From { get; set; }

    [BindRequired]
    [FromQuery(Name = "to")]
    public DateOnly To { get; set; }

    [FromQuery(Name = "roomId")]
    public long? RoomId { get; set; }
}

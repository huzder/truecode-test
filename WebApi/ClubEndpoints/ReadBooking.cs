using DataAccessLayer;
using DataAccessLayer.Entities;
using MediatR;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace WebApi.ClubEndpoints;

internal sealed class ReadBooking(BookingStore store) : IRequestHandler<ReadEnrollment, IActionResult>
{
    public Task<IActionResult> Handle(ReadEnrollment request, CancellationToken ct)
        => store.Card(request.Id, request.UserId, ct);
}

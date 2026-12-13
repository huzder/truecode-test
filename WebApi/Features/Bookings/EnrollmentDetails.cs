using DataAccessLayer;
using MediatR;
using Microsoft.AspNetCore.Mvc;
using WebApi.Controllers;

namespace WebApi.Features.Bookings;

public sealed class EnrollmentDetailsController(ISender sender) : ClubController
{
    [HttpGet("/enrollments/{id}")]
    public async Task<IActionResult> Get(long id, CancellationToken ct) =>
        Ok(await sender.Send(new EnrollmentDetails(CurrentUserId, id), ct));
}

internal sealed record EnrollmentDetails(long UserId, long Id) : IRequest<BookingCard>;

internal sealed class EnrollmentDetailsHandler(ClubDbContext db) : IRequestHandler<EnrollmentDetails, BookingCard>
{
    // решение: читаем карточку одним запросом, чтобы сразу видеть списания по другим броням.
    public Task<BookingCard> Handle(EnrollmentDetails query, CancellationToken ct) =>
        BookingCard.Read(db, query.UserId, query.Id, ct);
}

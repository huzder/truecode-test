using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace WebApi.ClubEndpoints;

internal sealed class PendingClubHandler<TRequest> : IRequestHandler<TRequest, IActionResult>
    where TRequest : IClubRequest
{
    // решение: маршруты возвращают 501 до подключения обработчиков предметной области.
    public Task<IActionResult> Handle(TRequest request, CancellationToken cancellationToken) =>
        Task.FromResult<IActionResult>(ClubProblems.Create(StatusCodes.Status501NotImplemented));
}

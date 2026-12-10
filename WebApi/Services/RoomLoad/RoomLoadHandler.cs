using DataAccessLayer.Repositories;

namespace WebApi.Services.RoomLoad;

public sealed class RoomLoadHandler(IValidator<RoomLoadRequest> validator, FitnessReadRepository repository)
    : RequestHandlerBase<RoomLoadRequest, RoomLoadResponse>(validator)
{
    protected override async Task<RoomLoadResponse> ExecuteAsync(RoomLoadRequest request, CancellationToken ct)
    {
        if (!request.IsAdmin)
        {
            return new RoomLoadResponse([], StatusCodes.Status403Forbidden);
        }

        var rows = await repository.GetRoomLoadAsync(request.From, request.To, request.RoomId, ct);
        return new RoomLoadResponse(rows.Select(x => new RoomLoadItem(
            x.Date, new RoomLoadRoom(x.RoomId, x.RoomName), x.ClassesCount, x.TotalCapacity, x.BookedSeats)).ToArray());
    }

    protected override RoomLoadResponse CreateInvalidResponse(IReadOnlyList<RequestValidationError> errors) =>
        new([], StatusCodes.Status400BadRequest) { Errors = errors };
}

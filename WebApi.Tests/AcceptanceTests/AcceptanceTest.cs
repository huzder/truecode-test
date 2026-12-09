using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using DataAccessLayer;
using DataAccessLayer.Entities;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using WebApi.Auth;

namespace WebApi.Tests.AcceptanceTests;

internal abstract class AcceptanceTest
{
    private static int _day;
    private ApiApplicationFactory _application = null!;
    private WebApplicationFactory<Program> _factory = null!;
    private HttpClient _client = null!;
    private TestClock _clock = null!;

    protected const long MissingId = long.MaxValue;
    protected static readonly DateTime Epoch = new(2090, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    protected DateTime Now
    {
        get => _clock.Now;
        set => _clock.Now = value;
    }

    protected DateOnly Today => DateOnly.FromDateTime(Now);
    protected IServiceProvider Services => _factory.Services;

    [TestInitialize]
    public void Start()
    {
        _clock = new TestClock { Now = Epoch.AddDays(40 * Interlocked.Increment(ref _day)).AddHours(9) };
        _application = new ApiApplicationFactory();
        _factory = _application.WithWebHostBuilder(builder =>
            builder.ConfigureServices(services => services.AddSingleton<TimeProvider>(_clock)));
        _client = _factory.CreateClient();
    }

    [TestCleanup]
    public async Task Stop()
    {
        _client.Dispose();
        await _application.DisposeAsync();
    }

    protected async Task<T> InDb<T>(Func<ClubDbContext, Task<T>> action)
    {
        await using var scope = Services.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<ClubDbContext>());
    }

    protected Task<User> User(int visits = 4, DateOnly? validUntil = null, string role = "user") => InDb(async db =>
    {
        var user = new User { Email = $"{Guid.NewGuid():N}@club.test", PasswordHash = "unused", Role = role, CreatedAt = Now };
        db.Users.Add(user);
        await db.SaveChangesAsync();
        db.Passes.Add(new Pass { UserId = user.Id, RemainingVisits = visits, ValidUntil = validUntil ?? Today.AddDays(30) });
        await db.SaveChangesAsync();
        return user;
    });

    protected Task<Room> Room(string name) => InDb(async db =>
    {
        var room = new Room { Name = name };
        db.Rooms.Add(room);
        await db.SaveChangesAsync();
        return room;
    });

    protected Task<Class[]> Classes(Room room, IEnumerable<DateTime> starts) => InDb(async db =>
    {
        var classes = starts.Select(start => NewClass(room.Id, start, 5, false, 30)).ToArray();
        db.Classes.AddRange(classes);
        await db.SaveChangesAsync();
        return classes;
    });

    protected async Task<Class> Class(int capacity = 5, DateTime? starts = null, bool cancelled = false,
        Room? room = null, int duration = 30)
    {
        room ??= await Room("Acceptance room");
        return await InDb(async db =>
        {
            var training = NewClass(room.Id, starts ?? Now.AddHours(3), capacity, cancelled, duration);
            db.Classes.Add(training);
            await db.SaveChangesAsync();
            return training;
        });
    }

    private static Class NewClass(long room, DateTime start, int capacity, bool cancelled, int duration) => new()
    {
        RoomId = room, Title = "Acceptance class", StartsAt = start, DurationMinutes = duration,
        Capacity = capacity, IsCancelled = cancelled
    };

    protected Task<Enrollment> Enrollment(User user, Class training, int seats = 1,
        string status = "active", DateTime? created = null) => InDb(async db =>
    {
        var enrollment = new Enrollment
        {
            UserId = user.Id, ClassId = training.Id, Seats = seats, Status = status,
            CreatedAt = created ?? Now.AddDays(-1), CancelledAt = status == "cancelled" ? Now.AddHours(-1) : null
        };
        db.Enrollments.Add(enrollment);
        await db.SaveChangesAsync();
        return enrollment;
    });

    protected Task<Enrollment[]> Enrollments(Class training, string? status = null) => InDb(db => db.Enrollments
        .AsNoTracking().Where(row => row.ClassId == training.Id && (status == null || row.Status == status))
        .OrderBy(row => row.CreatedAt).ThenBy(row => row.Id).ToArrayAsync());

    protected Task<Pass> Pass(User user) => InDb(db => db.Passes.AsNoTracking().SingleAsync(pass => pass.UserId == user.Id));
    protected async Task<int> Visits(User user) => (await Pass(user)).RemainingVisits;
    protected async Task<int> FreeSeats(Class training) =>
        training.Capacity - (await Enrollments(training, "active")).Sum(booking => booking.Seats);

    protected async Task<string> State(Class training, params User[] users)
    {
        var rows = (await Enrollments(training)).Select(row =>
            new { row.Id, row.UserId, row.Seats, row.Status, row.CreatedAt, row.CancelledAt, row.RefundedVisits });
        var balances = await Task.WhenAll(users.Select(Pass));
        return JsonSerializer.Serialize(new { rows, balances });
    }

    protected string Token(User user) => Services.GetRequiredService<AccessTokenService>().Create(user).AccessToken;

    protected async Task<HttpResponseMessage> Send(HttpMethod method, string path, User? user = null,
        string? json = null, string? key = null, string? token = null)
    {
        using var request = new HttpRequestMessage(method, path);
        if (user is not null || token is not null)
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token ?? Token(user!));
        if (json is not null)
            request.Content = new StringContent(json, Encoding.UTF8, "application/json");
        if (key is not null)
            request.Headers.TryAddWithoutValidation("Idempotency-Key", key);
        return await _client.SendAsync(request);
    }

    protected Task<HttpResponseMessage> Create(User user, Class training, int seats = 1, string? key = null) =>
        Send(HttpMethod.Post, "/enrollments", user, SeatsBody(training, seats), key ?? NewKey());

    protected Task<HttpResponseMessage> Join(User user, Class training, int seats = 1, string? key = null) =>
        Send(HttpMethod.Post, "/enrollments/waitlist", user, SeatsBody(training, seats), key ?? NewKey());

    protected Task<HttpResponseMessage> Resize(User user, Enrollment booking, int seats) =>
        Send(HttpMethod.Post, $"/enrollments/{booking.Id}/seats", user, JsonSerializer.Serialize(new { seats }));

    protected Task<HttpResponseMessage> Cancel(User user, long id) =>
        Send(HttpMethod.Post, $"/enrollments/{id}/cancel", user);

    protected Task<HttpResponseMessage> Withdraw(User user, long id) =>
        Send(HttpMethod.Post, $"/enrollments/waitlist/{id}/cancel", user);

    protected Task<HttpResponseMessage> Details(User user, long id) => Send(HttpMethod.Get, $"/enrollments/{id}", user);

    protected static string SeatsBody(Class training, int seats) => JsonSerializer.Serialize(new { classId = training.Id, seats });

    protected static string NewKey() => Guid.NewGuid().ToString("N");

    protected static string SchedulePath(DateTime from, DateTime to, string other = "") =>
        $"/schedule?from={from:O}&to={to:O}{other}";

    protected static string LoadPath(DateOnly from, DateOnly to, string other = "") =>
        $"/analytics/load?from={from:yyyy-MM-dd}&to={to:yyyy-MM-dd}{other}";

    protected static async Task<JsonElement> Read(Task<HttpResponseMessage> response, int status = 200)
    {
        using var message = await response;
        var body = await message.Content.ReadAsStringAsync();
        Assert.AreEqual(status, (int)message.StatusCode, body);
        return JsonSerializer.Deserialize<JsonElement>(body);
    }

    protected static async Task Status(Task<HttpResponseMessage> response, int status)
    {
        using var message = await response;
        Assert.AreEqual(status, (int)message.StatusCode, await message.Content.ReadAsStringAsync());
    }

    protected static async Task Conflict(Task<HttpResponseMessage> response, string reason)
    {
        using var message = await response;
        Assert.AreEqual("application/problem+json", message.Content.Headers.ContentType?.MediaType);
        var problem = await Read(Task.FromResult(message), 409);
        Assert.AreEqual(409, problem.GetProperty("status").GetInt32());
        Assert.IsFalse(string.IsNullOrWhiteSpace(problem.GetProperty("title").GetString()));
        Assert.AreEqual(reason, problem.GetProperty("reason").GetString());
    }

    protected static void Fields(JsonElement json, params string[] expected) =>
        CollectionAssert.AreEquivalent(expected, json.EnumerateObject().Select(property => property.Name).ToArray());

    protected static void Utc(JsonElement json, string name, DateTime expected)
    {
        var value = json.GetProperty(name);
        StringAssert.EndsWith(value.GetString(), "Z");
        Assert.AreEqual(expected, value.GetDateTime());
    }

    protected static int Remaining(JsonElement card) => card.GetProperty("pass").GetProperty("remainingVisits").GetInt32();

    protected static string IsoDate(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private sealed class TestClock : TimeProvider
    {
        public DateTime Now { get; set; }
        public override DateTimeOffset GetUtcNow() => new(Now);
    }
}

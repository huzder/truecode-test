using WebApi.ClubEndpoints;

namespace WebApi.Tests;

[TestClass]
public class ClubTimeTests
{
    [DataTestMethod]
    [DataRow("2026-09-22T10:30:00")]
    [DataRow("2026-09-22T10:30Z")]
    [DataRow("2026-09-22T13:30:00.0000000+03:00")]
    [DataRow("2026-09-22T06:30:00-04:00")]
    public void InstantsNormalizeToUtc(string value)
    {
        Assert.IsTrue(ClubTime.TryReadInstant(value, out var actual));
        Assert.AreEqual(new DateTime(2026, 9, 22, 10, 30, 0, DateTimeKind.Utc), actual);
        Assert.AreEqual(DateTimeKind.Utc, actual.Kind);
    }

    [DataTestMethod]
    [DataRow("2026-09-22")]
    [DataRow("22.09.2026 10:30:00")]
    [DataRow("2026-02-30T10:30:00Z")]
    public void InvalidInstantsAreRejected(string value)
    {
        Assert.IsFalse(ClubTime.TryReadInstant(value, out _));
    }

    [DataTestMethod]
    [DataRow("2026-09-22", true)]
    [DataRow("2026-9-22", false)]
    [DataRow("2026-09-22T00:00:00Z", false)]
    public void DateInputUsesExactDateFormat(string value, bool valid)
    {
        Assert.AreEqual(valid, ClubTime.TryReadDate(value, out _));
    }

    [TestMethod]
    public void ClassStartsAtEqualityAndPassExpiresAfterItsUtcDate()
    {
        var startsAt = new DateTime(2026, 9, 23, 0, 0, 0, DateTimeKind.Utc);
        var now = new DateTimeOffset(startsAt);
        var validUntil = new DateOnly(2026, 9, 22);
        Assert.IsFalse(ClubTime.HasStarted(startsAt, now.AddTicks(-1)));
        Assert.IsTrue(ClubTime.HasStarted(startsAt, now.ToOffset(TimeSpan.FromHours(-3))));
        Assert.IsTrue(ClubTime.IsPassValid(validUntil, now.AddTicks(-1)));
        Assert.IsFalse(ClubTime.IsPassValid(validUntil, now.ToOffset(TimeSpan.FromHours(-3))));
    }
}

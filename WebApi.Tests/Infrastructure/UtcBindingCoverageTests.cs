using System.Globalization;
using System.Text.Json;
using Common.Infrastructure;
using Common.Infrastructure.Binding;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Primitives;

namespace WebApi.Tests;

[TestClass]
internal sealed class UtcBindingCoverageTests
{
    private const string DateParameter = "date";

    [TestMethod]
    public void OffsetlessFractionIsTruncatedToTicksAndTreatedAsUtc()
    {
        Assert.IsTrue(UtcDate.TryParseMoment("2026-02-03T04:05:06.1234567890123456", out var result));
        Assert.AreEqual(new DateTimeOffset(2026, 2, 3, 4, 5, 6, TimeSpan.Zero).AddTicks(1_234_567), result);
        Assert.AreEqual(TimeSpan.Zero, result.Offset);
    }

    [TestMethod]
    [DataRow("2026-02-03T04:05:06.Z")]
    [DataRow("2026-02-03T04:05:06.")]
    [DataRow("2026-02-03T04:05:06.12345678901234567Z")]
    public void InvalidFractionIsRejected(string value)
    {
        Assert.IsFalse(UtcDate.TryParseMoment(value, out _));
    }

    [TestMethod]
    public async Task MissingDateDoesNotSetAnMvcModelOrError()
    {
        var result = await BindDateAsync(typeof(DateTime?), QueryCollection.Empty);

        Assert.IsFalse(result.Result.IsModelSet);
        Assert.IsFalse(result.ModelState.ContainsKey(DateParameter));
    }

    [TestMethod]
    public async Task BlankNullableDateBindsToNull()
    {
        var result = await BindDateAsync(typeof(DateOnly?), DateQuery("  "));

        Assert.IsTrue(result.Result.IsModelSet);
        Assert.IsNull(result.Result.Model);
        Assert.AreEqual(0, result.ModelState.ErrorCount);
    }

    [TestMethod]
    [DataRow("")]
    [DataRow(null)]
    public async Task SuppliedEmptyDateIsInvalidForNonNullableModel(string? value)
    {
        var result = await BindDateAsync(typeof(DateOnly), DateQuery(value));

        Assert.IsFalse(result.Result.IsModelSet);
        Assert.AreEqual(1, result.ModelState[DateParameter]?.Errors.Count);
    }

    [TestMethod]
    public async Task CalendarDateBindsFromIsoValue()
    {
        var result = await BindDateAsync(typeof(DateOnly), DateQuery("2026-02-03"));

        Assert.IsTrue(result.Result.IsModelSet);
        Assert.AreEqual(0, result.ModelState.ErrorCount);
        Assert.AreEqual(new DateOnly(2026, 2, 3), result.Result.Model);
    }

    [TestMethod]
    public void JsonWritesUnspecifiedLocalAndOffsetTimeInUtc()
    {
        using var services = CreateMvcServices();
        var options = services.GetRequiredService<IOptions<JsonOptions>>().Value.JsonSerializerOptions;
        var utc = new DateTime(2026, 2, 3, 4, 5, 6, DateTimeKind.Utc);
        var unspecified = DateTime.SpecifyKind(utc, DateTimeKind.Unspecified);
        var offset = new DateTimeOffset(2026, 2, 3, 8, 5, 6, TimeSpan.FromHours(4));

        Assert.AreEqual("\"2026-02-03T04:05:06Z\"", JsonSerializer.Serialize(unspecified, options));
        Assert.AreEqual("\"2026-02-03T04:05:06Z\"", JsonSerializer.Serialize(utc.ToLocalTime(), options));
        Assert.AreEqual("\"2026-02-03T04:05:06+00:00\"", JsonSerializer.Serialize(offset, options));
    }

    private static async Task<ModelBindingContext> BindDateAsync(Type type, IQueryCollection query)
    {
        using var services = CreateMvcServices();
        var metadata = services.GetRequiredService<IModelMetadataProvider>().GetMetadataForType(type);
        var bindingInfo = new BindingInfo { BindingSource = BindingSource.Query };
        var binder = services.GetRequiredService<IModelBinderFactory>().CreateBinder(new ModelBinderFactoryContext
        {
            Metadata = metadata,
            BindingInfo = bindingInfo
        });
        var action = new ActionContext(new DefaultHttpContext { RequestServices = services }, new RouteData(),
            new ActionDescriptor());
        var values = new QueryStringValueProvider(BindingSource.Query, query, CultureInfo.GetCultureInfo("fr-FR"));
        var context = DefaultModelBindingContext.CreateBindingContext(action, values, metadata, bindingInfo, DateParameter);
        await binder.BindModelAsync(context);
        return context;
    }

    private static QueryCollection DateQuery(string? value) =>
        new(new Dictionary<string, StringValues> { [DateParameter] = new(new[] { value }) });

    private static ServiceProvider CreateMvcServices()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddControllers().AddRequestBinding();
        return services.BuildServiceProvider();
    }
}

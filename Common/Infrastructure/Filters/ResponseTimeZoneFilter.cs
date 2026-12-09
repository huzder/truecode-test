using System.Text.Json;
using Common.Infrastructure.Binding;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.Formatters;
using Microsoft.Extensions.Options;
using Microsoft.Net.Http.Headers;

namespace Common.Infrastructure.Filters;

internal sealed class ResponseTimeZoneFilter(IOptions<MvcOptions> mvcOptions, IOptions<JsonOptions> jsonOptions)
    : IResultFilter
{
    public void OnResultExecuting(ResultExecutingContext context)
    {
        if (context.Result is not (ObjectResult or JsonResult))
            return;

        context.HttpContext.Response.Headers.AppendCommaSeparatedValues(HeaderNames.Vary, RequestTimeZoneFilter.HeaderName);
        var timeZone = context.HttpContext.Features.Get<ResponseTimeZone>();
        if (timeZone is null)
            return;

        if (context.Result is ObjectResult result)
        {
            var formatters = result.Formatters.Count == 0 ? mvcOptions.Value.OutputFormatters : result.Formatters;
            var localized = formatters.Select(formatter => LocalizeFormatter(formatter, timeZone.Zone)).ToArray();
            result.Formatters = new FormatterCollection<IOutputFormatter>();
            foreach (var formatter in localized)
                result.Formatters.Add(formatter);
            return;
        }

        var jsonResult = (JsonResult)context.Result;
        var serializer = (JsonSerializerOptions?)jsonResult.SerializerSettings ?? jsonOptions.Value.JsonSerializerOptions;
        jsonResult.SerializerSettings = LocalizeOptions(serializer, timeZone.Zone);
    }

    public void OnResultExecuted(ResultExecutedContext context)
    {
    }

    private static IOutputFormatter LocalizeFormatter(IOutputFormatter formatter, TimeZoneInfo timeZone)
    {
        if (formatter is not SystemTextJsonOutputFormatter json)
            return formatter;

        var localized = new SystemTextJsonOutputFormatter(LocalizeOptions(json.SerializerOptions, timeZone));
        localized.SupportedMediaTypes.Clear();
        foreach (var mediaType in json.SupportedMediaTypes)
            localized.SupportedMediaTypes.Add(mediaType);
        localized.SupportedEncodings.Clear();
        foreach (var encoding in json.SupportedEncodings)
            localized.SupportedEncodings.Add(encoding);
        return localized;
    }

    private static JsonSerializerOptions LocalizeOptions(JsonSerializerOptions serializer, TimeZoneInfo timeZone)
    {
        // решение: форматируем значения при сериализации результата, сохраняя исходные UTC DTO.
        var options = new JsonSerializerOptions(serializer);
        options.Converters.Insert(0, new UtcDateTimeJsonConverter(timeZone));
        options.Converters.Insert(0, new UtcDateTimeOffsetJsonConverter(timeZone));
        return options;
    }
}

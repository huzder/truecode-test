using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Common;
using Common.Infrastructure.Binding;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.ModelBinding.Metadata;

namespace WebApi.Tests;

[TestClass]
internal sealed class DomainRequestBindingCoverageTests
{
    [TestMethod]
    public void JsonWithoutHttpContextDiscardsPayloadUserId()
    {
        var serializer = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        DomainRequestBinding.ConfigureJson(serializer, new TestHttpContextAccessor());

        var request = JsonSerializer.Deserialize<CallbackRequest>("""{"userId": 99}""", serializer);

        Assert.IsNotNull(request);
        Assert.AreEqual(0L, request.UserId);
        Assert.AreEqual(0L, request.UserIdObservedByCallback);
    }

    [TestMethod]
    public void JsonCallbackAndSerializedRequestSeeAuthenticatedUserId()
    {
        var identity = new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, "42")], "test");
        var accessor = new TestHttpContextAccessor
        {
            HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(identity) }
        };
        var serializer = new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            TypeInfoResolver = new DefaultJsonTypeInfoResolver()
        };
        DomainRequestBinding.ConfigureJson(serializer, accessor);

        var request = JsonSerializer.Deserialize<CallbackRequest>("""{"userId": 99}""", serializer);

        Assert.IsNotNull(request);
        Assert.AreEqual(42L, request.UserId);
        Assert.AreEqual(42L, request.UserIdObservedByCallback);
        using var payload = JsonDocument.Parse(JsonSerializer.Serialize(request, serializer));
        Assert.AreEqual(42L, payload.RootElement.GetProperty("userId").GetInt64());
    }

    [TestMethod]
    public void MetadataExcludesDomainConstructorUserIdButAllowsTypeAndMethodParameters()
    {
        var requestType = typeof(ConstructorRequest);
        var provider = new DomainRequestBindingMetadataProvider();
        var typeMetadata = new BindingMetadataProviderContext(ModelMetadataIdentity.ForType(requestType),
            ModelAttributes.GetAttributesForType(requestType));
        var constructorParameter = requestType.GetConstructors().Single().GetParameters().Single();
        var constructorMetadata = new BindingMetadataProviderContext(
            ModelMetadataIdentity.ForParameter(constructorParameter),
            ModelAttributes.GetAttributesForParameter(constructorParameter));
        constructorMetadata.BindingMetadata.IsBindingRequired = true;
        var methodParameter = requestType.GetMethod(nameof(ConstructorRequest.SelectUserId))!.GetParameters().Single();
        var methodMetadata = new BindingMetadataProviderContext(ModelMetadataIdentity.ForParameter(methodParameter),
            ModelAttributes.GetAttributesForParameter(methodParameter));

        provider.CreateBindingMetadata(typeMetadata);
        provider.CreateBindingMetadata(constructorMetadata);
        provider.CreateBindingMetadata(methodMetadata);

        Assert.IsTrue(typeMetadata.BindingMetadata.IsBindingAllowed);
        Assert.IsFalse(constructorMetadata.BindingMetadata.IsBindingAllowed);
        Assert.IsFalse(constructorMetadata.BindingMetadata.IsBindingRequired);
        Assert.IsTrue(methodMetadata.BindingMetadata.IsBindingAllowed);
    }

    private sealed class TestHttpContextAccessor : IHttpContextAccessor
    {
        public HttpContext? HttpContext { get; set; }
    }

    private sealed class CallbackRequest : IDomainRequest, IJsonOnDeserialized
    {
        public long UserId { get; set; }
        public long? UserIdObservedByCallback { get; private set; }

        void IJsonOnDeserialized.OnDeserialized()
        {
            UserIdObservedByCallback = UserId;
        }
    }

    private sealed class ConstructorRequest(long userId) : IDomainRequest
    {
        public long UserId { get; set; } = userId;

        public static long SelectUserId(long userId) => userId;
    }
}

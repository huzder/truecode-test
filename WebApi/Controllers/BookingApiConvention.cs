using Microsoft.AspNetCore.Mvc.ApplicationModels;
using Microsoft.AspNetCore.RateLimiting;

namespace WebApi.Controllers;

public sealed class BookingApiConvention : IApplicationModelConvention
{
    public void Apply(ApplicationModel application)
    {
        foreach (var controller in application.Controllers)
        {
            var controllerProtected = controller.Attributes.OfType<BookingApiAttribute>().Any();

            foreach (var action in controller.Actions)
            {
                if (!controllerProtected && !action.Attributes.OfType<BookingApiAttribute>().Any())
                {
                    continue;
                }

                foreach (var selector in action.Selectors)
                {
                    if (!selector.EndpointMetadata.OfType<EnableRateLimitingAttribute>().Any())
                    {
                        selector.EndpointMetadata.Add(new EnableRateLimitingAttribute("booking-api"));
                    }
                }
            }
        }
    }
}

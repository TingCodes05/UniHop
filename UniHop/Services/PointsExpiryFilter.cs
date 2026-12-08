using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Filters;

namespace UniHop.Services;

/// <summary>Refresh point balances before authenticated MVC actions that may need them.</summary>
public sealed class PointsExpiryFilter(PointsExpiryService expiry) : IAsyncActionFilter
{
    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var request = context.HttpContext.Request;
        var cancellationToken = context.HttpContext.RequestAborted;
        if (cancellationToken.IsCancellationRequested)
        {
            context.Result = new EmptyResult();
            return;
        }

        // Polling and private profile-photo GETs do not read or spend loyalty points.
        // Avoid starting a points reconciliation transaction for these frequent requests.
        var skipPointsSync = context.ActionDescriptor is ControllerActionDescriptor action &&
            ((action.ControllerName is "RideAlerts" or "SystemStatus") ||
             (string.Equals(request.Method, "GET", StringComparison.OrdinalIgnoreCase) &&
              ((action.ControllerName, action.ActionName) is
                ("RideRequests", "OpenVersion") or ("RideRequests", "PlaceName") or
                ("SmartRide", "Summary") or ("SmartRide", "Photo") or ("SmartRide", "PeerPhoto") or
                ("RideChat", "Messages") or ("RideChat", "Calls"))) ||
             action.ControllerName == "FareQuote");

        var user = context.HttpContext.User;
        if (!skipPointsSync && user.Identity?.IsAuthenticated == true &&
            int.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out int userId))
        {
            try
            {
                await expiry.SyncUserAsync(userId, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                // The browser abandoned this request. The service disposes its transaction;
                // do not continue to the MVC action using this request's DbContext.
                context.Result = new EmptyResult();
                return;
            }
        }

        if (cancellationToken.IsCancellationRequested)
        {
            context.Result = new EmptyResult();
            return;
        }
        await next();
    }
}

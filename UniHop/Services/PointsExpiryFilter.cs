using System.Security.Claims;
using Microsoft.AspNetCore.Mvc.Filters;

namespace UniHop.Services;

/// <summary>Refresh point balances before all authenticated MVC actions, including redemption.</summary>
public sealed class PointsExpiryFilter(PointsExpiryService expiry) : IAsyncActionFilter
{
    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var user = context.HttpContext.User;
        if (user.Identity?.IsAuthenticated == true &&
            int.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out int userId))
        {
            await expiry.SyncUserAsync(userId, context.HttpContext.RequestAborted);
        }
        await next();
    }
}

using Jellyfish.Contracts;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Jellyfish.Plugin;

/// <summary>Turns engine failures into clear answers. Unknown ones are logged and reported without detail.</summary>
[AttributeUsage(AttributeTargets.Class)]
public sealed class EngineErrorFilterAttribute : ExceptionFilterAttribute
{
    public override void OnException(ExceptionContext context)
    {
        if (context.Exception is OperationCanceledException && context.HttpContext.RequestAborted.IsCancellationRequested)
        {
            return;
        }

        var (status, message) = context.Exception is JellyfishEngineException error
            ? (error.Kind switch
            {
                JellyfishError.NotFound => StatusCodes.Status404NotFound,
                JellyfishError.InvalidRequest => StatusCodes.Status400BadRequest,
                _ => StatusCodes.Status502BadGateway
            }, error.Message)
            : context.Exception is JellyfishRequestException refusal
                ? (refusal.Status, refusal.Message)
                : (StatusCodes.Status500InternalServerError, "Jellyfish: operation failed, see the server log");

        context.HttpContext.RequestServices.GetRequiredService<ILogger<EngineErrorFilterAttribute>>()
            // Unknown exceptions may carry addresses with keys in their message: only their type and place are logged.
            .LogWarning(
                "Jellyfish request failed with status {Status}: {Type}: {Detail}",
                status,
                context.Exception.GetType().Name,
                context.Exception is JellyfishEngineException or JellyfishRequestException ? message : context.Exception.StackTrace);
        context.Result = new ObjectResult(new { Error = message }) { StatusCode = status };
        context.ExceptionHandled = true;
    }
}

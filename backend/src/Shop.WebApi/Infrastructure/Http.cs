using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Shop.Application.Common;

namespace Shop.WebApi.Infrastructure;

public static class Http
{
    /// <summary>Выполняет сценарий и превращает Result в HTTP-ответ (ProblemDetails для ошибок).</summary>
    public static async Task<IResult> Run<TReq, TRes>(this IHandler<TReq, TRes> handler, TReq request, CancellationToken ct)
    {
        var result = await handler.Handle(request, ct);
        if (result.IsSuccess) return result.Value is Unit ? Results.NoContent() : Results.Ok(result.Value);
        return ToProblem(result.Error!);
    }

    public static IResult ToProblem(Error e)
    {
        var status = e.Type switch
        {
            ErrorType.Validation => StatusCodes.Status400BadRequest,
            ErrorType.NotFound => StatusCodes.Status404NotFound,
            ErrorType.Conflict => StatusCodes.Status409Conflict,
            ErrorType.Unauthorized => StatusCodes.Status401Unauthorized,
            ErrorType.Forbidden => StatusCodes.Status403Forbidden,
            _ => StatusCodes.Status500InternalServerError
        };
        return Results.Problem(detail: e.Message, statusCode: status, title: e.Code, extensions: new Dictionary<string, object?> { ["code"] = e.Code });
    }
}

public sealed class GlobalExceptionHandler(ILogger<GlobalExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext context, Exception exception, CancellationToken ct)
    {
        ProblemDetails problem;
        if (exception is DbUpdateConcurrencyException)
        {
            problem = new ProblemDetails
            {
                Status = StatusCodes.Status409Conflict,
                Title = "concurrent_update",
                Detail = "Данные только что изменились (например, остаток товара). Повторите действие."
            };
        }
        else
        {
            logger.LogError(exception, "Необработанная ошибка: {Path}", context.Request.Path);
            problem = new ProblemDetails { Status = StatusCodes.Status500InternalServerError, Title = "server_error", Detail = "Внутренняя ошибка сервера." };
        }

        context.Response.StatusCode = problem.Status!.Value;
        await context.Response.WriteAsJsonAsync(problem, ct);
        return true;
    }
}

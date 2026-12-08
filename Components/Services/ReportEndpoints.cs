
using System.Security.Claims;

namespace StockFlow.Components.Services;

public static class ReportEndpoints
{
    public static IEndpointRouteBuilder MapReportEndpoints(
        this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/reports/export/{name}", ExportAsync)
            .RequireAuthorization(StockFlowAuthorization.AdminPolicy);

        return endpoints;
    }

    private static async Task<IResult> ExportAsync(
        string name,
        string? format,
        ClaimsPrincipal user,
        ReportService reports)
    {
        var result = await reports.ExportAsync(user, name, format);

        return result.Status switch
        {
            ReportExportStatus.Ok when result.Download is not null =>
                Results.File(
                    result.Download.Content,
                    result.Download.ContentType,
                    result.Download.FileName),

            ReportExportStatus.Forbidden =>
                Results.Forbid(),

            _ => Results.NotFound()
        };
    }
}

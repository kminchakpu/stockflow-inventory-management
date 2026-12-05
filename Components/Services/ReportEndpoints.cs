using StockFlow.Components.Services;

namespace StockFlow.Components.Services;

public static class ReportEndpoints
{
    public static IEndpointRouteBuilder MapReportEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/reports/export/{name}", ExportAsync)
            .RequireAuthorization(StockFlowAuthorization.EmployeePolicy);
        return endpoints;
    }

    private static async Task<IResult> ExportAsync(
        string name,
        string? format,
        System.Security.Claims.ClaimsPrincipal user,
        ReportService reports)
    {
        var result = await reports.ExportAsync(user, name, format);

        return result.Status switch
        {
            ReportExportStatus.Ok when result.Download is not null =>
                Results.File(result.Download.Content, result.Download.ContentType, result.Download.FileName),
            ReportExportStatus.Forbidden => Results.Forbid(),
            _ => Results.NotFound()
        };
    }
}

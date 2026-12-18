using System.Diagnostics;
using Microsoft.AspNetCore.Mvc.Filters;
using Nop.Core.Diagnostics;

namespace Nop.Web.Infrastructure.Thesis;

public sealed class DeferredReviewProfilingFilter : IAsyncResourceFilter
{
    private readonly ThesisProfilingSettings _settings;
    private readonly ISqlCountingScope _sqlCountingScope;
    private readonly IMeasurementWriter _writer;

    public DeferredReviewProfilingFilter(ThesisProfilingSettings settings, ISqlCountingScope sqlCountingScope, IMeasurementWriter writer)
    {
        _settings = settings;
        _sqlCountingScope = sqlCountingScope;
        _writer = writer;
    }

    public async Task OnResourceExecutionAsync(ResourceExecutingContext context, ResourceExecutionDelegate next)
    {
        if (!_settings.Enabled || !int.TryParse(context.HttpContext.Request.Query["productId"], out var productId))
        {
            await next();
            return;
        }

        var stopwatch = Stopwatch.StartNew();
        using var sqlScope = _sqlCountingScope.BeginScope();
        using var profilingScope = ThesisProfilingCollector.BeginScope(_settings.Scenario, _settings.DatasetTier, productId);
        var result = await next();
        stopwatch.Stop();

        if (result.Exception != null || context.HttpContext.Response.StatusCode is < 200 or >= 300)
            return;

        ThesisProfilingCollector.RecordTiming("DeferredProductReviews", stopwatch.ElapsedMilliseconds);
        var snapshot = ThesisProfilingCollector.GetSnapshot();
        var sql = _sqlCountingScope.GetSnapshot();
        await _writer.WriteMeasurementAsync(new MeasurementRecord
        {
            MeasuredOnUtc = DateTime.UtcNow,
            CommitSha = Environment.GetEnvironmentVariable("GITHUB_SHA") ?? "unknown",
            Operation = "DeferredProductReviews",
            Scenario = snapshot.Scenario,
            DatasetTier = snapshot.DatasetTier,
            ProductId = snapshot.ProductId,
            ReviewCount = snapshot.Metrics.TryGetValue("ProductReviews.Count", out var count) ? count : null,
            ProductReviewsCacheHit = snapshot.Metrics.TryGetValue("ProductReviews.CacheHit", out var cacheHit) ? cacheHit == 1 : null,
            TimingsMs = new Dictionary<string, long>(snapshot.TimingsMs),
            TotalSqlCommandCount = sql.TotalCommandCount,
            ReviewSqlCommandCount = sql.ReviewCommandCount,
            ResponseSizeBytes = context.HttpContext.Response.ContentLength,
            MachineSpecification = $"{Environment.MachineName}; {Environment.OSVersion}",
            SqlServerVersion = "Collect at runtime",
            BrowserVersion = "Collect in browser profiler",
            ApplicationConfiguration = $"Scenario={_settings.Scenario};Tier={_settings.DatasetTier}"
        });
    }
}

using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Routing;
using Moq;
using Nop.Core.Diagnostics;
using Nop.Data.Diagnostics;
using Nop.Web.Infrastructure.Thesis;
using NUnit.Framework;

namespace Nop.Tests.Nop.Web.Tests.Public;

[TestFixture]
public class DeferredReviewProfilingFilterTests
{
    [Test]
    public async Task RecordsActionAndRenderingInOneSeparateScope()
    {
        var settings = new ThesisProfilingSettings { Enabled = true, Scenario = "CombinedCacheAndLazyLoading", DatasetTier = "Tier4" };
        var writer = new Mock<IMeasurementWriter>();
        MeasurementRecord measurement = null;
        writer.Setup(x => x.WriteMeasurementAsync(It.IsAny<MeasurementRecord>()))
            .Callback<MeasurementRecord>(record => measurement = record)
            .Returns(Task.CompletedTask);
        var filter = new DeferredReviewProfilingFilter(settings, new SqlCountingScope(settings), writer.Object);
        var http = new DefaultHttpContext();
        http.Request.QueryString = new QueryString("?productId=3");
        var action = new ActionContext(http, new RouteData(), new ActionDescriptor());
        var filters = new List<IFilterMetadata>();
        var context = new ResourceExecutingContext(action, filters, new List<IValueProviderFactory>());

        await filter.OnResourceExecutionAsync(context, () =>
        {
            ThesisProfilingCollector.RecordTiming("GetAllProductReviewsAsync", 12);
            ThesisProfilingCollector.RecordTiming("PrepareProductReviewsModelAsync", 20);
            ThesisProfilingCollector.SetMetric("ProductReviews.Count", 10000);
            ThesisProfilingCollector.SetMetric("ProductReviews.CacheHit", 1);
            ThesisSqlCommandObserver.ObserveCommand("SELECT * FROM ProductReview");
            ThesisSqlCommandObserver.ObserveCommand("SELECT * FROM Widget");
            return Task.FromResult(new ResourceExecutedContext(action, filters));
        });

        measurement.Should().NotBeNull();
        measurement.Operation.Should().Be("DeferredProductReviews");
        measurement.Scenario.Should().Be("CombinedCacheAndLazyLoading");
        measurement.DatasetTier.Should().Be("Tier4");
        measurement.ProductId.Should().Be(3);
        measurement.ReviewCount.Should().Be(10000);
        measurement.ProductReviewsCacheHit.Should().BeTrue();
        measurement.TimingsMs.Should().ContainKey("DeferredProductReviews");
        measurement.TimingsMs["GetAllProductReviewsAsync"].Should().Be(12);
        measurement.TimingsMs["PrepareProductReviewsModelAsync"].Should().Be(20);
        measurement.TotalSqlCommandCount.Should().Be(2);
        measurement.ReviewSqlCommandCount.Should().Be(1);
        ThesisProfilingCollector.IsActive.Should().BeFalse();
    }

    [Test]
    public async Task RecordsCacheMissWithoutInferringItFromSqlCounts()
    {
        var settings = new ThesisProfilingSettings { Enabled = true, Scenario = "CombinedCacheAndLazyLoading", DatasetTier = "Tier4" };
        var writer = new Mock<IMeasurementWriter>();
        MeasurementRecord measurement = null;
        writer.Setup(x => x.WriteMeasurementAsync(It.IsAny<MeasurementRecord>()))
            .Callback<MeasurementRecord>(record => measurement = record)
            .Returns(Task.CompletedTask);
        var filter = new DeferredReviewProfilingFilter(settings, new SqlCountingScope(settings), writer.Object);
        var http = new DefaultHttpContext();
        http.Request.QueryString = new QueryString("?productId=3");
        var action = new ActionContext(http, new RouteData(), new ActionDescriptor());
        var filters = new List<IFilterMetadata>();
        var context = new ResourceExecutingContext(action, filters, new List<IValueProviderFactory>());

        await filter.OnResourceExecutionAsync(context, () =>
        {
            ThesisProfilingCollector.SetMetric("ProductReviews.CacheHit", 0);
            ThesisProfilingCollector.SetMetric("ProductReviews.Count", 10000);
            ThesisSqlCommandObserver.ObserveCommand("SELECT * FROM ProductReview");
            return Task.FromResult(new ResourceExecutedContext(action, filters));
        });

        measurement.ProductReviewsCacheHit.Should().BeFalse();
        measurement.ReviewCount.Should().Be(10000);
        measurement.ReviewSqlCommandCount.Should().Be(1);
    }

    [Test]
    public async Task DoesNotRecordFailedRequests()
    {
        var settings = new ThesisProfilingSettings { Enabled = true };
        var writer = new Mock<IMeasurementWriter>();
        var filter = new DeferredReviewProfilingFilter(settings, new SqlCountingScope(settings), writer.Object);
        var http = new DefaultHttpContext();
        http.Request.QueryString = new QueryString("?productId=3");
        var action = new ActionContext(http, new RouteData(), new ActionDescriptor());
        var filters = new List<IFilterMetadata>();
        var context = new ResourceExecutingContext(action, filters, new List<IValueProviderFactory>());

        await filter.OnResourceExecutionAsync(context, () =>
        {
            http.Response.StatusCode = 404;
            return Task.FromResult(new ResourceExecutedContext(action, filters));
        });

        writer.Verify(x => x.WriteMeasurementAsync(It.IsAny<MeasurementRecord>()), Times.Never);
    }
}

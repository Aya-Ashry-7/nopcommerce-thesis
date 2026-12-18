using Nop.Core.Diagnostics;
using Nop.Core.Domain.Catalog;
using Nop.Web.Factories;
using Nop.Web.Models.Catalog;

namespace Nop.Web.Infrastructure.Thesis;

public interface IProductReviewsLoadingCoordinator
{
    Task<ProductReviewsLoadingResult> LoadAsync(Product product);
}

public sealed record ProductReviewsLoadingResult(ProductReviewsModel Model, bool? CacheHit);

public sealed class ProductReviewsLoadingCoordinator : IProductReviewsLoadingCoordinator
{
    private readonly IProductModelFactory _productModelFactory;

    public ProductReviewsLoadingCoordinator(IProductModelFactory productModelFactory)
    {
        _productModelFactory = productModelFactory;
    }

    public async Task<ProductReviewsLoadingResult> LoadAsync(Product product)
    {
        ArgumentNullException.ThrowIfNull(product);

        var model = await _productModelFactory.PrepareProductReviewsModelAsync(product);
        var metrics = ThesisProfilingCollector.GetSnapshot().Metrics;
        bool? cacheHit = metrics.TryGetValue("ProductReviews.CacheHit", out var value) ? value == 1 : null;

        return new ProductReviewsLoadingResult(model, cacheHit);
    }
}

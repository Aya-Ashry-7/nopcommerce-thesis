# Product Reviews Scenario 2: Cache Only

## Scope

Scenario 2 adds server-side caching to the approved Product Review records loaded by `PrepareProductReviewsModelAsync` on the Product Details page. It does not cache presentation models, change review ordering or filtering, or defer the initial rendering of reviews. All 10,000 reviews remain in the initial response for the Tier4 product.

The cached value is the raw review record list returned by the existing `GetAllProductReviewsAsync` call. Customer names, localized review type labels, visibility decisions, avatars, and the rest of the component model are still prepared for each request. The existing per-review review-type mapping cache remains unchanged.

## Cache identity and invalidation

The cache key includes the product ID, effective store ID, sorted customer role IDs, ACL setting, and review sort setting. The query arguments not represented in the key are fixed by the component call: approved reviews only, no hidden reviews, no message/date/customer/vendor filter, and the default unpaged result size.

The product review cache entries are invalidated for the affected product when a review is inserted, updated, or deleted, or when product data, product store mappings, or product ACL records change. These use the existing nopCommerce entity event cache consumers and the existing static cache manager. Review type mapping invalidation continues to use the existing mapping cache consumer.

## Profiling configuration and verification

`ThesisProfilingSettings.Scenario` is a free-form string passed unchanged into the JSONL measurement record; this configuration uses `CacheOnly`. The additive `ProductReviewsCacheHit` JSONL field is `false` when the cache acquisition callback ran and `true` when the cached value was returned without running that callback. It is nullable so existing consumers and records without this path remain compatible. The existing `GetAllProductReviewsAsync` timing and review SQL command counts continue to reflect executed work; `CanAddReviewAsync` may still execute its separate customer-specific query on a cache hit.

For a local Tier4 check:

1. Use the existing Tier4 dataset without regenerating or cleaning it. Confirm the Development profile remains enabled, `DatasetTier` is `Tier4`, and browse Product ID 3 in one browser session.
2. Load the Product Details page twice. Confirm both responses still render all 10,000 reviews in their unchanged order. In the appended `measurements.jsonl` records, expect `ReviewCount: 10000`, `ProductReviewsCacheHit: false` on the first uncached request, and `ProductReviewsCacheHit: true` on the next equivalent request.
3. Use `ProductReviewsCacheHit` to distinguish the cached list miss and hit. The hit avoids the cached list's database retrieval, but `ReviewSqlCommandCount` and `GetAllProductReviewsAsync` timing may still include independent executed queries, including per-customer review checks; do not treat a nonzero value as evidence that the cached list was fetched.
4. To check invalidation, use a disposable local copy and insert, edit, or delete a review for product 3, or change its store mapping or ACL. The next request in the same context should report a miss and load current data. Do not perform this mutation against the preserved experiment dataset.

The application does not persist cache-hit flags independently of the normal measurement record, and this change does not generate synthetic timing or SQL values.

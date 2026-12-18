# Product Reviews Scenario 4: Coordinated Cache and Lazy Loading

## Research objective

Scenario 4 combines the existing Scenario 2 cache for approved Product Review
records with the Scenario 3 demand-triggered review component. It tests the
combined workflow only; it does not introduce another caching layer, change
review queries, paginate reviews, prefetch data, or alter the Tier4 dataset.

The configured scenario identifier is `CombinedCacheAndLazyLoading`. The
experiment remains Lenovo IdeaCentre, Product ID 3, Tier4, with 10,000 reviews.
Use the existing database and dataset without regenerating or cleaning it.

## Existing implementation reused

Scenario 2 caches the raw approved review records in
`ProductModelFactory.PrepareProductReviewsModelAsync`. It uses nopCommerce's
existing static cache manager and review-specific cache key. The key includes
product, effective store, customer roles, ACL setting, and review sort order.
The query remains approved-only and retains its existing visibility, ordering,
and unpaged behavior. Presentation models are not cached: customer-facing
names, review-type mappings, customer visibility, and the rest of the component
are prepared for the current request.

The existing review, product, store-mapping, and ACL event consumers invalidate
the applicable review-record cache entries. Scenario 4 does not add a cache
manager or modify cache lifetime or invalidation.

Scenario 3 supplies the placeholders, deferred `LoadProductReviews` endpoint,
IntersectionObserver and viewport fallback, explicit button, retry and
duplicate-request behavior, accessible status, and partial insertion. Its final
correction is retained: review-summary and customer-eligibility query behavior
is unchanged from the baseline. In particular, do not interpret this scenario
as changing those queries.

## Coordination boundary and request lifecycle

`IProductReviewsLoadingCoordinator` is the explicit, testable integration
boundary for a deferred Product Reviews load:

1. The Product Details action prepares the product and review overview but does
   not call `PrepareProductReviewsModelAsync` or render the full review list.
   The simple and grouped product templates render the lazy placeholder.
2. The browser requests `GET /Product/LoadProductReviews?productId=...` when
   the review area approaches the viewport, when its review link is followed,
   or when the accessible load button is activated. The script suppresses
   concurrent duplicate requests and supports retry after a failed request.
3. `ProductController.LoadProductReviews` reloads the product and enforces
   availability, ACL, store mapping, and admin-preview checks before loading
   any reviews.
4. The action invokes `IProductReviewsLoadingCoordinator.LoadAsync`. The
   coordinator invokes the existing
   `IProductModelFactory.PrepareProductReviewsModelAsync`; this is the same
   cache-aware retrieval path used by Scenario 2. The coordinator returns the
   prepared model and the cache result reported by the existing cache callback.
5. On a miss, the factory's existing cache callback calls
   `GetAllProductReviewsAsync` and stores those raw records in the existing
   cache. On a hit, that targeted list retrieval callback is not run. The
   factory prepares request-specific presentation models in either case.
6. The controller returns `_ProductReviews` for an AJAX request (or the
   standalone review page without JavaScript). The browser validates the
   response marker, inserts the returned markup in the placeholder, activates
   returned scripts, and restores the component's non-loading state.
7. The deferred resource filter records the request, actual cache-hit metric,
   timings, and SQL counts. The initial Product Details action emits its
   separate `ProductDetails` record.

The coordinator deliberately does not render HTML, own a cache, build review
models, or duplicate cache invalidation. It connects the deferred request to
the established factory path and exposes the factory's actual cache result for
testing. The controller/view remain responsible for HTTP and rendering; the
factory and nopCommerce cache manager retain their existing responsibilities.

## Cache behavior and correctness

The first equivalent deferred request after a cache clear is a miss: the
existing cache callback retrieves and stores approved review records. An
equivalent subsequent request is a hit: the callback and its targeted list
query are skipped. The result remains scoped by the existing cache key and
review business rules. A review update/delete/insert, or applicable product,
ACL, or store-mapping change invalidates the relevant entries through the
existing event consumers.

`ProductReviewsCacheHit` is taken from `ProductReviews.CacheHit`, which the
existing cache callback sets to `false` on a miss and `true` when the cache
returns the value without invoking the callback. A nonzero review SQL count or
an executed customer eligibility query does not by itself mean the cached
review list was retrieved. `GetAllProductReviewsAsync` timing and SQL counts
reflect executed work; no skipped method is recorded as having run.

The initial Product Details request continues to use the baseline review
overview and eligibility behavior. The established experiment configuration
uses `ShowProductReviewsPerStore=false` and
`OneReviewPerProductFromCustomer=false`; with that configuration, preparing the
overview does not load the full review list. If per-store review summaries or
one-review eligibility are enabled, those baseline paths may execute review
queries during the initial request. Verify and record both settings for every
trial; changing their query semantics is outside Scenario 4.

## Profiling and measurement boundaries

Development profiling keeps SQL counting, dataset tools, output paths, and
`DatasetTier=Tier4`; only `Scenario` changes to
`CombinedCacheAndLazyLoading`.

- `Operation=ProductDetails` records initial action processing. Its existing
  timer ends before the initial Razor response is rendered.
- `Operation=DeferredProductReviews` is emitted by the deferred resource
  filter for successful responses. Its timer and SQL scope include product
  validation, coordinator/factory work, action execution, and the result
  pipeline through response generation.
- Both records keep their own `TotalSqlCommandCount`, `ReviewSqlCommandCount`,
  and timing maps. The deferred record includes the real
  `ProductReviewsCacheHit` value and actual `ReviewCount`.
- Existing nested timings such as `PrepareProductDetailsModelAsync`,
  `PrepareProductReviewsModelAsync`, `GetAllProductReviewsAsync`, and
  `GetProductReviewReviewTypeMappingsByProductReviewIdAsync` remain tied to
  executed work.

Do not add the two server timers and call the result end-to-end time: their
boundaries differ, and neither includes all browser work. Capture browser
network/Performance traces separately for initial navigation, deferred
transfer, DOM insertion, and time until reviews are usable. Report the wait
before the deferred trigger separately. Do not claim positive synergy or a
performance improvement until matched measurements have been collected.

## Automated coverage

The focused tests cover:

- Product Details model preparation without the full review model/query under
  the verified experiment settings.
- The deferred controller's access checks and partial response through the
  coordinator.
- A real coordinator/factory cache miss, a subsequent hit without the targeted
  retrieval timing, and cache invalidation after a review update.
- Existing review order/content equivalence against the approved visible
  records.
- Deferred operation, scenario, tier, review count, actual cache-hit flag,
  timings, and SQL totals in the profiling filter.
- Frontend viewport/fallback activation, duplicate suppression, response
  insertion, error handling, and retry behavior.

These are automated functional checks, not a local execution of the 10,000
review browser/performance workload.

## Local Tier4 validation checklist

1. Use a disposable copy of the experiment database. Verify product 3's
   approved review count is 10,000 and record the current store/customer
   context. Confirm `ShowProductReviewsPerStore=false` and
   `OneReviewPerProductFromCustomer=false`; do not change the preserved dataset.
2. Run Development with profiling enabled, `Scenario=CombinedCacheAndLazyLoading`,
   `DatasetTier=Tier4`, and the existing SQL counting/output configuration.
3. Clear browser network and performance logs and open product 3 without
   scrolling to the reviews. Confirm no full review-list markup and no
   `PrepareProductReviewsModelAsync` work on the initial request; retain its
   `ProductDetails` JSONL record and browser navigation trace.
4. Trigger reviews via scrolling, the review anchor, and the explicit button.
   Confirm one deferred request, expected order/content and all 10,000 records,
   review interactions, accessible loading/error status, retry, keyboard
   operation, and the no-IntersectionObserver fallback. Also check standalone
   behavior without JavaScript.
5. In a clean cache, inspect the deferred record for
   `ProductReviewsCacheHit=false` and actual review-list SQL/timing. Repeat the
   equivalent request and confirm `ProductReviewsCacheHit=true` with no
   `GetAllProductReviewsAsync` retrieval for the cached list. Separate any
   eligibility or other review SQL from this determination.
6. On the disposable database, update a review through the normal service or
   admin workflow. Confirm the next deferred request is a miss and shows the
   updated content. Do not mutate the preserved dataset.
7. Capture browser timings for initial navigation, deferred network transfer,
   rendering/insertion, and reviews usable. Keep them separate from the server
   operation timers and repeat the same protocol and settings for S1, S2, and
   S3 comparison.

## Known limitations

- The initial overview and eligibility query behavior is intentionally
  unchanged from the baseline. Initial-request isolation depends on verifying
  the stated catalog settings and the overview cache state.
- The deferred request still prepares the complete review component; no
  pagination or streaming is added. The Tier4 browser validation must be run
  separately on suitable hardware.
- `ResponseSizeBytes` may be null and `GITHUB_SHA` may be `unknown` unless
  provided by the runtime. Browser version and database version fields require
  runtime collection.
- No local claim about the full 10,000-review workload or the relative
  performance of Scenario 4 is made by the automated tests.

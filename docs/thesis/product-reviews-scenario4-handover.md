# Scenario 4 Technical and Academic Handover

## Status and scope

This appendix documents the implementation on PR #4, targeting
`Thesis-Scenario4-Combined-Cache-And-lazyLoading`. Scenario 4 combines:

- the existing Scenario 2 server-side cache of approved Product Review records;
- the Scenario 3 frontend lazy loading of the complete Product Reviews
  component.

The configured identifier is `CombinedCacheAndLazyLoading`. The intended
workload remains Lenovo IdeaCentre, Product ID 3, Tier4, with 10,000 reviews.
No dataset generation, cleanup, or mutation is part of the production
implementation.

This handover commit changes documentation only. It does not change application
code, tests, configuration, cache behavior, or experimental data.

## 1. Integration architecture

### `IProductReviewsLoadingCoordinator`

Defined and implemented in
`Presentation/Nop.Web/Infrastructure/Thesis/ProductReviewsLoadingCoordinator.cs`,
this scoped boundary accepts the already-authorized `Product`, invokes
`IProductModelFactory.PrepareProductReviewsModelAsync`, and returns both the
prepared `ProductReviewsModel` and the cache outcome reported by the active
`ThesisProfilingCollector` scope.

The coordinator does not own caching, invalidation, review filtering, model
construction, HTTP authorization, or HTML rendering. It provides one named,
mockable seam where a deferred request can be tested as a coordinated operation
rather than treating frontend loading and backend caching as unrelated facts.
It is registered in `Presentation/Nop.Web/Infrastructure/NopStartup.cs`.

### `ProductController`

`ProductController.ProductDetails` prepares the Product Details model and
returns the configured product template; it no longer asks the factory to
prepare the full Product Reviews list. `ProductController.LoadProductReviews`
loads and checks the product, including availability, ACL, store mapping, and
admin preview access, then invokes the coordinator. For an AJAX request it
returns `_ProductReviews` and the `X-Product-Reviews: 1` response marker. A
non-AJAX request gets the standalone review page, preserving a no-JavaScript
path. See `Presentation/Nop.Web/Controllers/ProductController.cs`.

### `ProductModelFactory`

`ProductModelFactory.PrepareProductDetailsModelAsync` still prepares the
review overview, not the full list. Its separate
`PrepareProductReviewsModelAsync` method remains the source of the complete
review presentation model. That method obtains the approved raw review records
through the existing `IStaticCacheManager` path, then prepares customer names,
review type mappings, visibility, replies, ratings, helpfulness, and form state
for the current request. Presentation models are not placed in the shared
review-record cache. See
`Presentation/Nop.Web/Factories/ProductModelFactory.cs`.

### nopCommerce cache manager and invalidation

The factory uses the existing `_staticCacheManager` and
`NopCatalogDefaults.ProductReviewsForDetailsCacheKey`; no second review cache
or cache dependency is added. Existing cache event consumers handle
invalidation. The Scenario 4 integration does not change their behavior.

### Frontend lazy loader

`Presentation/Nop.Web/wwwroot/js/product-reviews-lazy.js` watches the
placeholder, triggers a GET when the review component is needed, prevents
concurrent/repeated successful loads, presents loading and failure status,
allows retry, validates the response marker, inserts markup, activates returned
scripts, and reparses unobtrusive validation. It uses `IntersectionObserver`
with a viewport/scroll/resize fallback, and observes review anchor navigation.
The partial `_LazyProductReviews.cshtml` supplies the placeholder, accessible
status and explicit button. The simple and grouped templates render it instead
of pre-rendered review-list HTML.

### Why have a coordinator?

A controller call directly to `PrepareProductReviewsModelAsync` could also
reach the existing cache correctly. The coordinator does not make the cache
faster, change the query, reduce model-preparation work, or otherwise add a
performance optimization. Its contribution is architectural and test-related:

1. It names the deferred-load-to-cache-aware-factory boundary as one
   responsibility.
2. It returns the result model together with the actual cache-hit state from
   the active profiling scope.
3. Tests can invoke that boundary and verify miss, hit, and invalidation
   behavior without invoking the controller's HTML rendering pipeline.
4. The controller remains responsible for authorization and response
   selection; the factory remains responsible for review rules and model
   preparation; the cache manager remains responsible for storage and
   expiration.

The cache metric is also read by the deferred profiler from the same
request-local collector. The coordinator does not infer a hit from elapsed
time or SQL count. Any runtime cost of the abstraction is ordinary coordination
overhead; its existence alone is not evidence of a performance benefit.

## 2. Complete request lifecycle

1. **Initial page action.** `ProductController.ProductDetails` validates the
   product and prepares the Product Details model through
   `ProductModelFactory.PrepareProductDetailsModelAsync`. The factory prepares
   the review overview but does not call
   `PrepareProductReviewsModelAsync`. The templates
   `ProductTemplate.Simple.cshtml` and `ProductTemplate.Grouped.cshtml` render
   the lazy placeholder rather than the complete review list. This means the
   initial path does not prepare or render the full presentation list; baseline
   overview and eligibility operations remain subject to the catalog settings
   described below.
2. **Demand trigger.** The frontend script
   `product-reviews-lazy.js` loads when the placeholder approaches the viewport,
   an applicable `#productreviews` or `#addreview` anchor is navigated to, or
   the explicit accessible button is activated. With no
   `IntersectionObserver`, it checks viewport position on scroll and resize.
   The script avoids concurrent requests and permits retry after failure.
3. **Deferred endpoint.** The browser sends
   `GET /Product/LoadProductReviews?productId=3`. The request is marked as
   AJAX by the existing client request helper. `ProductController.LoadProductReviews`
   reloads the product and applies product, availability, ACL, store mapping,
   and admin-preview checks before preparing the reviews. Its no-store response
   policy prevents the browser/proxy from treating the HTML response as the
   server-side review-data cache.
4. **Coordination boundary.** The controller calls
   `IProductReviewsLoadingCoordinator.LoadAsync(product)`. The coordinator
   calls the existing `ProductModelFactory.PrepareProductReviewsModelAsync`
   and reads `ProductReviews.CacheHit` from the request-local profiling
   collector.
5. **Cache miss.** The factory’s existing cache callback runs. It invokes
   `IProductReviewService.GetAllProductReviewsAsync` with the approved-review,
   product, and effective-store arguments, materializes the records, and stores
   those raw records using the existing cache key. The factory prepares the
   complete, customer-context-specific presentation model.
6. **Cache hit.** The equivalent factory lookup returns the stored raw records
   without invoking that callback, so the targeted full-list retrieval is not
   repeated. The factory still prepares the presentation model for this
   request; cache hit does not mean model preparation or all review-related
   work has been skipped.
7. **HTML and insertion.** For AJAX, the controller returns `_ProductReviews`
   using the prepared model and sets `X-Product-Reviews: 1`. The browser
   accepts only a response with that marker, inserts the HTML into the
   placeholder, activates embedded scripts, initializes validation, and
   restores the busy state. A direct non-AJAX visit gets
   `ProductReviewsStandalone.cshtml`.
8. **Separate measurements.** The initial Product Details action writes an
   `Operation=ProductDetails` record. The deferred resource filter
   `DeferredReviewProfilingFilter` writes a separate
   `Operation=DeferredProductReviews` record for successful responses.

The reviewed Scenario 3 correction is retained: the initial review-summary
and customer-eligibility query paths were not rewritten as part of this
integration. With `ShowProductReviewsPerStore=false` and
`OneReviewPerProductFromCustomer=false`, the review overview does not retrieve
the complete review list in the tested configuration. If either setting is
changed, existing baseline overview/eligibility behavior can cause other
review-related queries during the initial request. Verify the settings for
each experiment; do not treat all initial review SQL as proof that the full
presentation model ran.

## 3. Cache correctness, lifetime, and evidence

### Cache identity and stored value

In `ProductModelFactory.PrepareProductReviewsModelAsync`, the existing cache
key receives:

- product ID;
- effective store ID (`currentStore.Id` when
  `ShowProductReviewsPerStore` is enabled, otherwise `0`);
- sorted customer role IDs;
- `CatalogSettings.IgnoreAcl`;
- `CatalogSettings.ProductReviewsSortByCreatedDateAscending`.

The callback loads approved records for that product and effective store using
the existing `GetAllProductReviewsAsync` query path. The default query
arguments, approval rules, ordering, and unpaged complete-list behavior are
preserved. The cached object is the raw review record list, not the mutable,
customer-specific presentation model. The existing per-review review-type
mapping cache remains separate and unchanged.

### Expiration

The key is created with `PrepareKeyForDefaultCache`, not a review-specific
expiration. `CacheKeyService.PrepareKeyForDefaultCache` assigns
`CacheConfig.DefaultCacheTime`; the repository default in
`Presentation/Nop.Web/App_Data/appsettings.json` is 60 minutes. The configured
application/admin cache setting can override that value at runtime. Therefore,
60 minutes is the repository default, not an experimentally guaranteed
expiration for every deployment. Scenario 4 makes no TTL change.

### Invalidation

Existing consumers remove the appropriate review-record key prefix:

- `ProductReviewCacheEventConsumer` on ProductReview entity events (insert,
  update, delete), scoped to the affected product; it also invalidates the
  existing mapping cache for that review.
- `ProductCacheEventConsumer` when product data changes.
- `StoreMappingCacheEventConsumer` when a Product store mapping changes.
- `AclRecordCacheEventConsumer` when a Product ACL record changes.

Changes to review-type mappings continue through their existing mapping cache
consumer. These consumers are pre-existing nopCommerce/Scenario 2 behavior;
the PR does not add broad cache clearing.

### Automated evidence and boundaries

- `ProductModelFactoryTests.DeferredReviewsUseTheCacheAndReviewChangesInvalidateIt`
  clears the relevant key prefix, invokes the actual coordinator and factory,
  observes a miss and `GetAllProductReviewsAsync` timing, invokes an equivalent
  request and observes a hit with no targeted retrieval timing, updates a
  review title through `IProductReviewService.UpdateProductReviewAsync`,
  observes invalidation and updated model content, and restores the title and
  clears the test cache in `finally`.
- `DeferredReviewProfilingFilterTests.RecordsActionAndRenderingInOneSeparateScope`
  verifies that the deferred measurement carries its operation, scenario,
  tier, count, timing, and SQL totals. Its test fixture supplies controlled
  profiler events; it is a record-shape test, not a real 10,000-row cache
  benchmark.
- `DeferredReviewProfilingFilterTests.RecordsCacheMissWithoutInferringItFromSqlCounts`
  verifies the false cache flag is retained alongside review SQL. It supplies
  the collector metric and SQL-observer command explicitly to verify that the
  flag is not derived from SQL count.
- `DeferredProductReviewsTests.AjaxRequestReturnsThePreparedReviewPartial`
  verifies the deferred controller uses the coordinator and returns the
  prepared model/partial; `InaccessibleProductDoesNotPrepareReviews` verifies
  the access guard prevents coordinator invocation.
- `ProductModelFactoryTests.CanPrepareProductReviewsModel` compares prepared
  item IDs, titles, and review text with the approved visible record sequence.

The focused cache test exercises review-update invalidation. It does not
independently automate insert, delete, ACL-change, or store-mapping invalidation;
those paths are provided by the cited existing event consumers and should be
checked in a disposable local environment if they are part of the study.
Automated tests do not establish browser performance or successful operation
on the full Tier4 dataset.

## 4. Profiling and fair comparison

Development profiling is configured in
`Presentation/Nop.Web/App_Data/appsettings.Development.json` as
`Scenario=CombinedCacheAndLazyLoading` and `DatasetTier=Tier4`. Existing SQL
counting, dataset settings, output location, and measurement file names are
preserved.

- **`ProductDetails`:** the controller’s action timer and SQL scope measure
  initial server action work. Its timer stops before the action returns the
  Razor view, so it excludes full browser response rendering. Under lazy
  loading, a full review-list count/cache result should normally be absent
  (null), not a fabricated zero. Baseline overview or eligibility SQL can
  remain depending on catalog settings.
- **`DeferredProductReviews`:** the deferred resource filter starts a separate
  scope around the endpoint and records successful responses. Its elapsed
  time covers resource/action processing through the result pipeline; SQL
  counts cover that deferred request. Keep the AJAX partial response separate
  from the standalone full-layout path.
- **`ReviewCount`:** set from the actual prepared model's
  `ProductReviews.Count` metric (the number of review items in the model).
  It is not a database estimate or a workload setting. For the target run,
  verify the returned value is 10,000.
- **`ProductReviewsCacheHit`:** deferred value is copied from the factory’s
  `ProductReviews.CacheHit` metric. The factory initializes the outcome as a
  hit and marks it a miss only when its cache acquisition callback executes.
  Null means the metric was not recorded; it does not mean miss. Do not infer
  the flag from latency or SQL count.
- **Timing names:** `PrepareProductDetailsModelAsync`,
  `PrepareProductReviewsModelAsync`, `GetAllProductReviewsAsync`, and
  `GetProductReviewReviewTypeMappingsByProductReviewIdAsync` remain nested
  timings when those methods execute. A skipped full-list method should not be
  represented as executed or as a measured zero.
- **SQL counters:** `TotalSqlCommandCount` and `ReviewSqlCommandCount` are
  measured per request scope. A hit can still have review-related SQL for
  independent work such as customer eligibility or mapping lookups; inspect
  the cache flag and method timings alongside SQL.

Do not sum `ProductDetails` and `DeferredProductReviews` and label that sum as
server time for one request: the operations are distinct, and the initial
timer excludes Razor output. Likewise, server timings do not include network
transfer, JavaScript execution, DOM insertion, layout, or the user's wait
before the deferred trigger.

### Four-scenario interpretation

Treat the scenarios as a 2-by-2 experimental design:

| Scenario | Server-side review-data cache | Frontend lazy loading |
|---|---|---|
| S1 baseline | Off | Off |
| S2 cache only | On | Off |
| S3 lazy loading only | Off | On |
| S4 combined | On | On |

Use the same database snapshot, product/review dataset, store, customer,
catalog settings, application/database versions, machine, browser, viewport,
network profile, and trial protocol. Keep each scenario’s intended flags as
the only experimental differences. Record cache state explicitly and compare
cold and warm cases separately: S2 and S4 may otherwise differ simply because
one request has warmed its cache.

For the factorial interpretation, first compare like-for-like outcomes:
S2 versus S1 for caching under eager loading; S3 versus S1 for lazy loading
without the review-data cache; S4 versus S2 for lazy loading with cache; and
S4 versus S3 for caching with lazy loading. Distinguish initial navigation
from time-to-reviews-usable and total user workflow. An interaction estimate
can be computed from comparable metrics as `(S4 - S3) - (S2 - S1)` with the
metric's direction and scenario protocol stated. Do not claim positive synergy
or a win before collecting repeated, matched measurements and reporting
uncertainty.

## 5. Reproducible local Tier4 validation

The following is a procedure, not a claim that the workload was run.

### Preparation

1. Use a disposable local copy of the experiment database. Preserve the
   source Tier4 database and do not invoke dataset generation or cleanup.
2. Confirm product ID 3 is Lenovo IdeaCentre and verify it has exactly 10,000
   approved reviews visible to the selected store/customer. Record customer,
   store, review approval state, and ordering.
3. Record `ShowProductReviewsPerStore` and
   `OneReviewPerProductFromCustomer`. For the intended initial-request
   configuration, verify they are both `false`. Keep these settings fixed
   across S1-S4.
4. Run Development with
   `Scenario=CombinedCacheAndLazyLoading`,
   `DatasetTier=Tier4`, SQL counting enabled, and the existing output path
   `App_Data/ThesisProfiling/measurements.jsonl`. Confirm the actual runtime
   cache configuration and `DefaultCacheTime`. Do not log secrets or alter the
   dataset.
5. Start the application using the repository's configured local database and
   Development profile (for example,
   `dotnet run --project Presentation/Nop.Web/Nop.Web.csproj` from the
   repository root when the matching .NET runtime is installed). Browse to
   product 3's canonical product URL. Confirm from `ProductModelFactory`
   configuration/JSON-LD that the correct product is being measured.

### Initial navigation and Lighthouse

6. Open browser DevTools Network and Performance panels, clear prior entries,
   disable browser cache for the diagnostic run, and navigate to product 3
   without scrolling to the reviews. Ensure the reviews are outside the
   viewport so automatic demand loading is not triggered. Check the initial
   document response for absence of the full `.product-review-item` list and
   check Network for absence of `LoadProductReviews`.
7. Verify the matching JSONL row has `Operation=ProductDetails`,
   `Scenario=CombinedCacheAndLazyLoading`, `DatasetTier=Tier4`, and
   `ProductId=3`. Review count/cache-hit should be absent/null if the full
   review model did not execute. Record the browser navigation timings
   separately.
8. Run a Lighthouse **navigation** audit on the same initial URL and same
   mobile/desktop configuration for each scenario. Record Lighthouse version,
   device emulation, throttling, cache/storage settings, and relevant metrics
   such as LCP, CLS, and TBT. Confirm whether the review trigger fired during
   the audit; if it did, do not label it an initial-only measurement. Lighthouse
   navigation scores are not a measurement of the complete deferred workflow.

### Deferred request, miss, hit, and invalidation

9. To obtain a controlled cold review-cache trial, use the disposable
   environment and the configured cache provider. In this repository's
   `appsettings.json`, distributed caching is disabled and the cache default is
   process memory, so restarting the app clears that process cache. If the
   trial configuration enables a distributed provider, use that provider's
   documented targeted invalidation or a fresh isolated cache namespace;
   restarting the web process alone may not clear it. Record the clearing
   method.
10. Clear Network logs. Trigger loading by scrolling until the placeholder is
    within the configured observer margin, or use the explicit button. Confirm
    exactly one `GET /Product/LoadProductReviews?productId=3`, status 200,
    `X-Product-Reviews: 1`, no-store response headers, and insertion of the
    ordered review markup. Verify review interactions and that all 10,000
    items render.
11. Inspect the new `DeferredProductReviews` JSONL record: confirm
    `ReviewCount=10000`, `ProductReviewsCacheHit=false`, actual
    `GetAllProductReviewsAsync` timing on the miss, and actual deferred SQL
    counts. Record Network request duration, transferred bytes, and browser
    timing. Do not equate server action time with request transfer/render time.
12. Repeat the equivalent deferred request in the same store/customer/cache
    context without clearing or changing the review data. Confirm
    `ProductReviewsCacheHit=true` and no `GetAllProductReviewsAsync` timing for
    the cached full-list retrieval. Other independently executed review SQL
    may remain; identify it rather than treating all review SQL as a miss.
13. In the disposable database only, update a review through the service or
    admin workflow. Request reviews again and verify the existing review event
    invalidates the cached record list, the next request reports a miss, and
    updated content appears. Restore the disposable copy if needed. Do not
    mutate or regenerate the preserved research dataset.
14. Check accessibility and fallback behavior: keyboard focus and button
    activation, loading/error announcements, retry after a failed request,
    duplicate suppression, anchor navigation, the no-`IntersectionObserver`
    fallback, and the no-JavaScript standalone page. The committed unit tests
    cover these behaviors in a JavaScript VM; this step checks an actual
    browser/theme/plugin configuration.

### Complete user workflow and cross-scenario runs

15. In Chrome DevTools Performance, start a recording before navigation. Load
    the page, trigger the reviews in a controlled way, and stop only after
    review content is inserted and usable. Mark/report separately: navigation
    start, initial content milestones, deferred trigger time, request start/end,
    DOM insertion/script initialization, and reviews-usable time. Repeat trials
    and report distributions. The full-workflow duration is an end-to-end
    browser metric; do not synthesize it by adding server counters.
16. Optionally use Lighthouse user flows/timespan mode where supported by the
    installed Lighthouse version to navigate, scroll/activate the review
    component, and end the interaction recording. Report the exact Lighthouse
    version and flow; keep this distinct from the initial-only navigation
    audit. If the installed tool cannot record the flow, use the Performance
    trace and Network log as the complete-workflow evidence instead.
17. Repeat the identical protocol for S1, S2, and S3 using their designated
    branches/configurations and the same disposable data snapshot. Run cold
    and warm cache trials separately where applicable. Confirm each operation's
    scenario identifier and settings before collecting. Compare like-for-like
    metrics and disclose the changed initial/deferred measurement boundaries.

## 6. File-by-file change record

The implementation PR #4 changed the following 18 files relative to its
Scenario 4 base branch. The documentation-only handover is an additional file
in this update, bringing the PR branch change count to 19.

| File | Purpose in Scenario 4 |
|---|---|
| `Presentation/Nop.Web/App_Data/appsettings.Development.json` | Changes the scenario label to `CombinedCacheAndLazyLoading`; retains Tier4 and existing profiling/output settings. |
| `Presentation/Nop.Web/Controllers/ProductController.cs` | Adds the deferred `LoadProductReviews` action, product/access checks, partial/standalone response selection, coordinator invocation, and explicit `ProductDetails` operation labeling. |
| `Presentation/Nop.Web/Factories/ProductModelFactory.cs` | Removes the eager full-list preparation from Product Details; keeps the existing Scenario 2 cache-aware `PrepareProductReviewsModelAsync` path untouched. |
| `Presentation/Nop.Web/Infrastructure/NopStartup.cs` | Registers `IProductReviewsLoadingCoordinator` as a scoped service. |
| `Presentation/Nop.Web/Infrastructure/Thesis/DeferredReviewProfilingFilter.cs` | Adds a separate successful deferred-request profiling/SQL scope and records `DeferredProductReviews`, review count, and actual cache-hit metric. |
| `Presentation/Nop.Web/Infrastructure/Thesis/MeasurementRecord.cs` | Adds the operation field so initial and deferred records are distinguishable. |
| `Presentation/Nop.Web/Infrastructure/Thesis/ProductReviewsLoadingCoordinator.cs` | Adds the explicit, testable HTTP-to-cache-aware-factory coordination boundary and returns model/cache outcome. |
| `Presentation/Nop.Web/Views/Product/ProductReviewsStandalone.cshtml` | Supplies the full-layout fallback for direct non-AJAX/no-JavaScript deferred endpoint visits. |
| `Presentation/Nop.Web/Views/Product/ProductTemplate.Grouped.cshtml` | Renders the deferred placeholder for grouped-product review components instead of a prepared full list. |
| `Presentation/Nop.Web/Views/Product/ProductTemplate.Simple.cshtml` | Renders the deferred placeholder for simple-product review components instead of a prepared full list. |
| `Presentation/Nop.Web/Views/Product/_LazyProductReviews.cshtml` | Defines the placeholder, request URL, busy/status semantics, explicit button, and no-script link; loads the frontend script. |
| `Presentation/Nop.Web/wwwroot/js/product-reviews-lazy.js` | Implements demand trigger, duplicate prevention, error/retry behavior, response validation, markup/script insertion, anchor/focus behavior, and observer fallback. |
| `Tests/Frontend/product-reviews-lazy.test.cjs` | Tests observer/manual duplicate suppression, insertion, errors/retry, viewport fallback, and compatibility fallback behavior. |
| `Tests/Nop.Tests/Nop.Web.Tests/Public/DeferredProductReviewsTests.cs` | Tests deferred controller partial response/coordinator call and confirms inaccessible products do not invoke loading. |
| `Tests/Nop.Tests/Nop.Web.Tests/Public/DeferredReviewProfilingFilterTests.cs` | Tests deferred operation fields/timings/SQL reporting, miss flag recording, and non-recording of failed requests. |
| `Tests/Nop.Tests/Nop.Web.Tests/Public/Factories/ProductModelFactoryTests.cs` | Tests initial model omission, review content/order equivalence, and actual coordinator/factory cache miss, hit, and update invalidation. |
| `docs/thesis/product-reviews-scenario3-lazy-loading.md` | Carries Scenario 3 behavior, correction, measurement boundaries, configuration caveats, and local checks as the integration reference. |
| `docs/thesis/product-reviews-scenario4-combined-cache-and-lazy-loading.md` | Describes the combined implementation, coordination boundary, profiling, automated coverage, and the original local Tier4 checklist. |

The final Scenario 3 correction was integrated selectively rather than by
merging its branch wholesale. Its removal of earlier review-summary and
customer-review eligibility query changes is preserved. The frontend
NodeList fallback correction is retained. The Scenario 2 cache implementation
was already in the Scenario 4 base; its key, raw-record value, cache manager,
and invalidation mechanism were reused rather than recreated.

## 7. Build, automated results, and remaining evidence

Recorded validation for the implementation commit:

- `dotnet restore Tests/Nop.Tests/Nop.Tests.csproj` — succeeded.
- `DOTNET_ROLL_FORWARD=Major dotnet build Presentation/Nop.Web/Nop.Web.csproj --no-restore`
  — succeeded with 0 warnings and 0 errors.
- `DOTNET_ROLL_FORWARD=Major dotnet test Tests/Nop.Tests/Nop.Tests.csproj --no-restore --filter 'FullyQualifiedName~DeferredReviewProfilingFilterTests|FullyQualifiedName~DeferredProductReviewsTests|FullyQualifiedName~ProductModelFactoryTests'`
  — 15 passed, 0 failed, 0 skipped.
- `node --test Tests/Frontend/product-reviews-lazy.test.cjs` — 4 passed,
  0 failed.

The validation host had .NET 11.0.1 installed but no .NET 9 runtime. The
project targets .NET 9, so the successful build/test commands used major
version roll-forward to execute the .NET 9 tools. The first build attempt,
without restore assets, failed with `NETSDK1004`; restore then succeeded. A
subsequent build without roll-forward compiled the app but could not execute
the .NET 9 plugin cleanup tool because the .NET 9 runtime was absent. The
roll-forward build and focused tests passed. The test runner printed an
informational warning about `VSTEST_ARTIFACTS_DIRECTORY` and its fallback
temporary directory.

Not verified by those tests/builds:

- A live browser against Product ID 3 and the 10,000-review Tier4 dataset.
- Actual cold/warm production-like measurements, database query durations,
  cache expiry at runtime, Lighthouse scores, or end-to-end workflow time.
- Theme/plugin/CAPTCHA combinations, accessibility with assistive technology,
  and real browser fallback behavior.
- Insert/delete, ACL, or store-mapping invalidation end to end; the focused
  invalidation test covers review update, while the other invalidation paths
  are existing event-consumer behavior.
- Positive or negative interaction/synergy between caching and lazy loading.

The configured default cache lifetime, catalog flags, cache provider, customer
visibility, and available machine resources must be verified and reported for
the actual local experiment. No performance conclusion should be presented
until the Tier4 protocol above has been run and results collected.

## 8. Thesis-defense questions and concise answers

### Why four scenarios?

They form a two-factor design with caching off/on and lazy loading off/on.
S1 estimates the baseline, S2 the cache-only effect, S3 the lazy-loading-only
effect, and S4 their combined outcome. The four cells allow both main effects
and an interaction estimate to be considered, provided data, settings, and
measurement boundaries are controlled. One combined scenario alone could not
separate the two techniques' contributions.

### Why introduce a coordination layer?

It gives the deferred workflow one explicit, independently invocable boundary
that routes to the established cache-aware factory and exposes the actual
request-scope cache outcome alongside the prepared model. This improves
separation and makes the integration testable without putting cache logic or
HTML rendering in the controller. A direct controller-to-factory call could
still use the cache; the coordinator is an architectural/testing seam, not a
performance optimization.

### How is integration different from simple coexistence?

The only deferred endpoint calls `IProductReviewsLoadingCoordinator`, and the
coordinator calls `PrepareProductReviewsModelAsync`, whose existing code reads
and populates the Scenario 2 review-record cache. Thus the user-demanded
frontend request is the request that enters the cache-aware retrieval path.
`DeferredReviewsUseTheCacheAndReviewChangesInvalidateIt` exercises that
coordinator/factory sequence and observes miss, hit, and update invalidation.
The endpoint is not a separate uncached retrieval path beside an unrelated
cache-enabled initial page.

### Does lazy loading reduce work or defer it?

Primarily it defers full review-list retrieval, model preparation, transfer,
and browser insertion until the component is needed. It can reduce work for
visits that never trigger reviews, but for a user who loads the component it
does not remove that work. It also introduces another request and changes when
the work is done. Total-work or total-experience claims require measurement.

### How do we prove deferred requests use the cache?

The call graph is explicit: deferred controller → coordinator →
`PrepareProductReviewsModelAsync` → `IStaticCacheManager.GetAsync` with the
existing review key. The factory sets `ProductReviews.CacheHit` from whether
its retrieval callback ran. The coordinator/cache test observes false on the
first uncached request, true on the equivalent request, `GetAllProductReviewsAsync`
timing only on the miss, and false again after review update invalidation. The
deferred profiler copies the metric into `ProductReviewsCacheHit`. For an
actual workload, verify those JSONL fields and timings for Product ID 3; unit
tests are not evidence that Tier4 was run.

### How are the effects isolated?

Use the four scenario branches/configurations with identical dataset,
hardware, database, store/customer, catalog flags, browser settings, warmup,
and repetitions. Change only the two experimental factors. Separate cache
cold/warm conditions and compare initial navigation, deferred server work,
and complete workflow as distinct outcomes. Preserve S3's baseline query
behavior and do not add indexes, pagination, a second cache, or prefetching.

### What are the principal limitations?

The deferred component still prepares and returns the complete unpaged list,
so 10,000-item model preparation, response transfer, DOM insertion, and layout
remain material costs. The initial review overview can execute baseline
queries under other catalog settings, so initial full-list isolation depends
on recording the intended settings. The automated test database uses small
fixtures and tests one update invalidation path; actual Tier4, browser,
Lighthouse, and comparative performance validation remains pending. The
separate server operation timers do not measure the full browser experience.

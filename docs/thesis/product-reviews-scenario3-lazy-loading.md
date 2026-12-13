# Scenario 3: product review lazy loading

## Scope and implementation

Start from baseline commit `34a5d83`, using the existing Tier4 database: Lenovo
IdeaCentre, product ID 3, 10,000 reviews. Do not generate or clean up data for
this experiment. Development profiling is configured as `LazyLoading` / `Tier4`;
the output directory and SQL counting settings are unchanged.

Product details still prepares the product and review overview, but does not call
`PrepareProductReviewsModelAsync`. The simple and grouped templates render a
small placeholder. An IntersectionObserver with a 200px margin requests
`GET /Product/LoadProductReviews?productId=3` near the viewport; hash links and
the keyboard-accessible button also trigger it. Browsers without
IntersectionObserver use viewport checks on scroll/resize. A failed request can
be retried with the button; concurrent requests are suppressed. Without
JavaScript, a link opens the reviews as a standalone page.

The endpoint repeats the product details availability, ACL, store and admin
preview checks, and responds with no-store headers. It calls the unchanged
review-list factory and `_ProductReviews` partial: the existing unbounded query,
approval/store filters, ordering, customer-specific fields, replies, ratings,
helpfulness, form, antiforgery and CAPTCHA remain in use. Scripts returned with
the partial are activated after insertion and client-side validation is
initialized. No review list or presentation model is cached.

The baseline review-summary and customer-eligibility queries are unchanged.
The user verified the current database has `ShowProductReviewsPerStore=false`
and `OneReviewPerProductFromCustomer=false` at global store scope (StoreId 0),
with one store (StoreId 1) and no store-specific overrides. Historical S1
values were not independently archived, so those current values do not prove
the settings used in S1. Verify and record them for every experiment.

With per-store reviews enabled, a baseline overview cache miss can retrieve the
full approved list during the initial request. With the one-review setting
enabled, the eligibility check can retrieve the customer's matching reviews.
Thus, the initial-request isolation claimed here depends on the verified
configuration remaining unchanged. No review-list query, index, pagination,
dataset or server-side review cache has been added or changed.

The initial JSON-LD retains the aggregate rating but no longer includes
individual reviews, because those reviews are not yet loaded. The height of the
placeholder is reserved, but inserting 10,000 reviews necessarily changes the
height of the page. Test actual themes, plugins, and CAPTCHA configurations:
plugin scripts may make assumptions about initial page rendering.

## Measurements and interpretation

Each successful initial controller action writes `Operation=ProductDetails`.
Its existing timer and SQL scope end **before** the initial Razor view renders;
the skipped review-list metrics and `ReviewCount` are absent/null rather than
zero under the verified configuration. Other catalog settings can cause an
initial `GetAllProductReviewsAsync` call; distinguish it from the full-list
`PrepareProductReviewsModelAsync` and inspect the active catalog settings.

Each successful deferred request writes `Operation=DeferredProductReviews`,
scenario, tier, product ID, actual returned review count, existing review
retrieval/model/mapping timings, and SQL command counts. The
`DeferredProductReviews` timer and counts cover the resource filter through
completion of the action and Razor result, including rendering and widgets.
Failed or redirected requests are not recorded as successful measurements.
The no-JavaScript standalone response includes the full site layout; do not
mix its measurements with the AJAX partial-response trials.
`ResponseSizeBytes` can be null and `GITHUB_SHA` can be `unknown`, as in the
baseline. Configure the commit SHA externally when collecting data.

The two operation timers have different boundaries: **do not** treat their sum
as directly comparable to baseline `ProductDetails` (which also excludes Razor
rendering). Compare like-for-like nested review timings and SQL counts, report
the two requests separately, and use browser network/Performance traces for
initial navigation, deferred transfer, DOM insertion and end-to-end time from
navigation to reviews usable. Record both server processing and browser/network
timings; include the delay before triggering reviews separately. Match database,
customer, store, settings, plugins, machine, cache warmup and trial protocol
across S1 and S3. Lazy loading may move work or add request overhead, not reduce
total work. The initial JSON-LD change must be disclosed when interpreting
results.

## Local validation

1. Use a copy of the existing configured Tier4 database, verify product 3's
   approved review count, store/customer visibility and both catalog settings
   without modifying data, and run in Development. Do not invoke dataset tools.
2. Clear the browser network log and open product 3 without approaching its
   reviews. Check that the summary is correct, the initial HTML has no
   `.product-review-item` elements and no deferred request has been sent.
3. Scroll to the review section or use the review link/button. Confirm exactly
   one deferred request, its no-store response, the approved count and the
   ordering/content against S1 for the same store and customer. Check replies,
   ratings, helpfulness voting, validation, submission and configured CAPTCHA.
4. Block the deferred request, trigger it, unblock it and retry with the button;
   verify no duplicate request while one is in flight. Check keyboard navigation
   and the no-IntersectionObserver and no-JavaScript fallbacks.
5. Inspect `App_Data/ThesisProfiling/measurements.jsonl` for separate
   `ProductDetails` and `DeferredProductReviews` records with `LazyLoading`,
   `Tier4`, product ID 3, expected review count and real SQL/timing values.
   Capture browser traces for the complete workflow as described above.

Run the focused checks:

```sh
node --test Tests/Frontend/product-reviews-lazy.test.cjs
dotnet test Tests/Nop.Tests/Nop.Tests.csproj --filter 'FullyQualifiedName~DeferredReviewProfilingFilterTests|FullyQualifiedName~DeferredProductReviewsTests|FullyQualifiedName~ProductDetailsDoesNotPrepareReviewList|FullyQualifiedName~CanPrepareProductReviewsModel'
```

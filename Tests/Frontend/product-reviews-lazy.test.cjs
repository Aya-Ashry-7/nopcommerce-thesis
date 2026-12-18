const { test } = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const vm = require('node:vm');
const path = require('node:path');

const source = fs.readFileSync(path.join(__dirname, '../../Presentation/Nop.Web/wwwroot/js/product-reviews-lazy.js'), 'utf8');

function setup(useObserver = true) {
    const handlers = {};
    const requests = [];
    const status = { textContent: '', dataset: { loading: 'Wait', error: 'Error' } };
    const button = { disabled: false, addEventListener: (name, fn) => { handlers.button = fn; } };
    const container = {
        dataset: { url: '/Product/LoadProductReviews?productId=3' },
        setAttribute: (name, value) => { container[name] = value; },
        querySelector: selector => selector === '[role="status"]' ? status : button,
        querySelectorAll: () => [],
        focus() {},
        getBoundingClientRect: () => container.rect,
        rect: { top: 2000, bottom: 2120 }
    };
    const win = {
        innerHeight: 800,
        addEventListener: (name, fn) => { handlers[name] = fn; },
        removeEventListener: name => { delete handlers[name]; }
    };
    let observer;
    function IntersectionObserver(callback) {
        observer = { callback, observe() {}, disconnect() { observer.disconnected = true; } };
        return observer;
    }
    if (useObserver) win.IntersectionObserver = IntersectionObserver;
    const $ = {
        ajax(options) {
            const request = { options };
            requests.push(request);
            return {
                done(fn) { request.done = fn; return this; },
                fail(fn) { request.fail = fn; return this; },
                always(fn) { request.always = fn; return this; }
            };
        }
    };
    const document = {
        getElementById: () => container,
        querySelector: () => null,
        createElement: () => ({ setAttribute() {} })
    };
    vm.runInNewContext(source, { window: win, document, location: { hash: '' }, IntersectionObserver, $ });
    return { handlers, requests, container, status, button, get observer() { return observer; } };
}

test('viewport and concurrent manual triggers issue only one request', () => {
    const s = setup();
    assert.equal(s.requests.length, 0);
    s.observer.callback([{ isIntersecting: true }]);
    s.handlers.button();
    assert.equal(s.requests.length, 1);
    s.requests[0].done('<section>Reviews</section>', 'success', { getResponseHeader: () => '1' });
    s.requests[0].always();
    s.handlers.button();
    assert.equal(s.requests.length, 1);
    assert.equal(s.container.innerHTML, '<section>Reviews</section>');
    assert.equal(s.container['aria-busy'], 'false');
});

test('a failed or unexpected response can be retried', () => {
    const s = setup();
    s.handlers.button();
    s.requests[0].fail();
    s.requests[0].always();
    assert.equal(s.status.textContent, 'Error');
    assert.equal(s.button.disabled, false);
    s.handlers.button();
    s.requests[1].done('redirected page', 'success', { getResponseHeader: () => null });
    s.requests[1].always();
    s.handlers.button();
    assert.equal(s.requests.length, 3);
});

test('fallback waits until the component approaches the viewport', () => {
    const s = setup(false);
    assert.equal(s.requests.length, 0);
    s.container.rect = { top: 950, bottom: 1070 };
    s.handlers.scroll();
    assert.equal(s.requests.length, 1);
    assert.equal(s.handlers.scroll, undefined);
});

test('fallback activates review scripts when NodeList has no forEach', () => {
    const s = setup(false);
    let replacement;
    const oldScript = {
        attributes: [],
        textContent: 'review script',
        parentNode: { replaceChild(script) { replacement = script; } }
    };
    s.container.querySelectorAll = () => ({ 0: oldScript, length: 1 });
    s.container.rect = { top: 950, bottom: 1070 };
    s.handlers.scroll();
    s.requests[0].done('<script>review script</script>', 'success', { getResponseHeader: () => '1' });
    s.requests[0].always();
    assert.equal(replacement.textContent, 'review script');
    assert.equal(s.container['aria-busy'], 'false');
});

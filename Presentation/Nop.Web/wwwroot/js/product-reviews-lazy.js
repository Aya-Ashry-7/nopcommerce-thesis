(function () {
    'use strict';

    var container = document.getElementById('lazy-product-reviews');
    if (!container) return;

    var button = container.querySelector('.lazy-reviews-load');
    var status = container.querySelector('[role="status"]');
    var loading = false;
    var loaded = false;
    var focusOnLoad = false;
    var observer;

    function loadReviews() {
        if (loading || loaded) return;
        loading = true;
        container.setAttribute('aria-busy', 'true');
        button.disabled = true;
        status.textContent = status.dataset.loading;

        $.ajax({
            url: container.dataset.url,
            cache: false,
            type: 'GET'
        }).done(function (html, textStatus, xhr) {
            if (xhr.getResponseHeader('X-Product-Reviews') !== '1') {
                status.textContent = status.dataset.error;
                button.disabled = false;
                return;
            }

            loaded = true;
            if (observer) observer.disconnect();
            container.innerHTML = html;
            Array.prototype.forEach.call(container.querySelectorAll('script'), function (oldScript) {
                var script = document.createElement('script');
                Array.prototype.forEach.call(oldScript.attributes, function (attribute) {
                    script.setAttribute(attribute.name, attribute.value);
                });
                script.textContent = oldScript.textContent;
                oldScript.parentNode.replaceChild(script, oldScript);
            });
            if ($.validator && $.validator.unobtrusive)
                $.validator.unobtrusive.parse(container);
            if (focusOnLoad) {
                container.setAttribute('tabindex', '-1');
                container.focus({ preventScroll: true });
            }
            if (location.hash === '#productreviews' || location.hash === '#addreview') {
                var target = document.querySelector('a[name="' + location.hash.substring(1) + '"]');
                if (target) target.scrollIntoView();
            }
        }).fail(function () {
            status.textContent = status.dataset.error;
            button.disabled = false;
        }).always(function () {
            loading = false;
            container.setAttribute('aria-busy', 'false');
        });
    }

    button.addEventListener('click', function () {
        focusOnLoad = true;
        loadReviews();
    });
    window.addEventListener('hashchange', function () {
        if (location.hash === '#productreviews' || location.hash === '#addreview') loadReviews();
    });

    if (location.hash === '#productreviews' || location.hash === '#addreview') {
        loadReviews();
    } else if ('IntersectionObserver' in window) {
        observer = new IntersectionObserver(function (entries) {
            if (entries.some(function (entry) { return entry.isIntersecting; })) {
                observer.disconnect();
                loadReviews();
            }
        }, { rootMargin: '200px' });
        observer.observe(container);
    } else {
        var checkPosition = function () {
            var rect = container.getBoundingClientRect();
            if (rect.top <= window.innerHeight + 200 && rect.bottom >= -200) {
                window.removeEventListener('scroll', checkPosition);
                window.removeEventListener('resize', checkPosition);
                loadReviews();
            }
        };
        window.addEventListener('scroll', checkPosition);
        window.addEventListener('resize', checkPosition);
        checkPosition();
    }
}());

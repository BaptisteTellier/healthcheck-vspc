/*
 * VSPC loads this script in the portal's own page. The portal builds its menu from the layout files of the package,
 * which the plugin cannot change at run time. So this hides, in the "Health Check Lite" group and nowhere else, the entries
 * that the Getting started page turns off.
 * Without a choice only the dashboard shows. The choice is in localStorage: every page of the plugin writes it when it opens.
 */
(function () {
    'use strict';
    var KEY = 'healthcheck.portal-menu';
    var PAGE = '/plugins/25f7108c-6ebc-4927-933d-777b63e490dc/healthCheckDashboard';
    var REFRESH_MS = 12 * 60 * 60 * 1000;
    var refreshed = false;

    function read() {
        try { return JSON.parse(localStorage.getItem(KEY)) || null; } catch (e) { return null; }
    }

    function show(element, visible) {
        var display = visible ? '' : 'none';
        if (element.style.display !== display) { element.style.display = display; }
    }

    // Another browser, or an old choice: a page of the plugin reads the settings, out of sight. Only for a user who
    // has the entries at all, so that nobody else loads the plugin.
    function refresh(value) {
        if (refreshed || (value && Date.now() - value.at < REFRESH_MS)) { return; }
        refreshed = true;
        var frame = document.createElement('iframe');
        frame.src = PAGE;
        frame.setAttribute('aria-hidden', 'true');
        frame.style.display = 'none';
        document.body.appendChild(frame);
        setTimeout(function () { frame.remove(); }, 30000);
    }

    function apply() {
        var value = read();
        var entries = {
            'Servers and schedule': !!value && value.servers === true,
            'Dashboard': !value || value.dashboard !== false,
            'Tenant report': !!value && value.reports === true,
        };
        document.querySelectorAll('.vm-NavigationMenu [data-selector-id="navigation-group"]').forEach(function (group) {
            var title = group.querySelector('h3');
            if (!title || title.textContent.trim() !== 'Health Check Lite') { return; }
            group.querySelectorAll('button').forEach(function (button) {
                var text = button.textContent.trim();
                if (Object.prototype.hasOwnProperty.call(entries, text)) { show(button.closest('li') || button, entries[text]); }
            });
            show(group, Object.keys(entries).some(function (name) { return entries[name]; }));
            refresh(value);
        });
    }

    var pending = false;
    new MutationObserver(function () {
        if (pending) { return; }
        pending = true;
        requestAnimationFrame(function () { pending = false; apply(); });
    }).observe(document.body, { childList: true, subtree: true });
    window.addEventListener('storage', function (event) { if (event.key === KEY) { apply(); } });
    apply();
})();

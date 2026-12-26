// STAR COMMAND CENTER 3.0 - Hardened pjax SPA Router
(function () {
    const content = document.getElementById('spa-content');
    const scriptsHost = document.getElementById('spa-page-scripts');
    const announcer = document.getElementById('spa-announcer');
    if (!content || !scriptsHost) return;

    let activeController = null;
    let currentStyleNodes = [];
    const scrollPositions = new Map();

    function runPageScripts(sourceHost) {
        const scripts = Array.from(sourceHost.querySelectorAll('script'));
        scriptsHost.innerHTML = '';
        scripts.forEach(old => {
            const fresh = document.createElement('script');
            for (const attr of old.attributes) fresh.setAttribute(attr.name, attr.value);
            fresh.textContent = old.textContent;
            scriptsHost.appendChild(fresh);
        });
    }

    function findStyleMarker(headEl) {
        const walker = document.createTreeWalker(headEl, NodeFilter.SHOW_COMMENT);
        let node;
        while ((node = walker.nextNode())) {
            if (node.textContent.trim() === 'spa-styles-start') return node;
        }
        return null;
    }

    function applyPageStyles(newDoc) {
        currentStyleNodes.forEach(n => n.remove());
        currentStyleNodes = [];
        const marker = findStyleMarker(newDoc.head);
        if (!marker) return;
        for (let node = marker.nextSibling; node; node = node.nextSibling) {
            if (node.nodeType === Node.ELEMENT_NODE && (node.tagName === 'LINK' || node.tagName === 'STYLE')) {
                const fresh = document.importNode(node, true);
                document.head.appendChild(fresh);
                currentStyleNodes.push(fresh);
            }
        }
    }

    function teardownCurrentPage() {
        if (window.StarRealtime && typeof window.StarRealtime.clearPageSubscriptions === 'function') {
            window.StarRealtime.clearPageSubscriptions();
        }
        if (typeof window.__spaTeardown === 'function') {
            try { window.__spaTeardown(); } catch (err) { console.error('SPA teardown error:', err); }
        }
        window.__spaTeardown = null;
        document.body.classList.remove('mobile-drawer-open');
    }

    async function loadPage(url, push) {
        scrollPositions.set(window.location.href, window.scrollY);
        if (activeController) activeController.abort();
        activeController = new AbortController();

        try {
            const res = await fetch(url, { credentials: 'same-origin', signal: activeController.signal });
            if (!res.ok) {
                window.location.href = url;
                return;
            }
            const html = await res.text();
            const doc = new DOMParser().parseFromString(html, 'text/html');
            const newContent = doc.getElementById('spa-content');
            if (!newContent) {
                window.location.href = url;
                return;
            }

            teardownCurrentPage();
            applyPageStyles(doc);
            content.innerHTML = newContent.innerHTML;
            content.classList.remove('star-page-enter');
            void content.offsetWidth;
            content.classList.add('star-page-enter');

            document.title = doc.title;
            if (push) history.pushState({ spa: true }, '', url);

            const targetScroll = push ? 0 : (scrollPositions.get(url) || 0);
            window.scrollTo(0, targetScroll);

            const newScriptsHost = doc.getElementById('spa-page-scripts');
            if (newScriptsHost) runPageScripts(newScriptsHost);

            if (announcer) announcer.textContent = `Navigated to ${doc.title}`;
            const heading = content.querySelector('h1');
            if (heading) {
                heading.setAttribute('tabindex', '-1');
                heading.focus({ preventScroll: true });
            }

            document.dispatchEvent(new CustomEvent('spa:navigated', { detail: { url } }));
        } catch (err) {
            if (err && err.name === 'AbortError') return;
            console.error('SPA navigation failed, falling back:', err);
            window.location.href = url;
        }
    }

    document.addEventListener('click', (e) => {
        if (e.defaultPrevented || e.button !== 0) return;
        if (e.metaKey || e.ctrlKey || e.shiftKey || e.altKey) return;

        const a = e.target.closest('a[href]');
        if (!a) return;
        if (a.target && a.target !== '_self') return;
        if (a.hasAttribute('download')) return;
        if (a.dataset.spaIgnore !== undefined) return;

        let url;
        try { url = new URL(a.href, window.location.href); } catch { return; }
        if (url.origin !== window.location.origin) return;
        if (url.pathname === window.location.pathname && url.search === window.location.search && url.hash) return;

        e.preventDefault();
        loadPage(url.href, true);
    });

    window.addEventListener('popstate', () => loadPage(window.location.href, false));
    window.addEventListener('beforeunload', teardownCurrentPage);
})();

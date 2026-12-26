// STAR COMMAND CENTER 3.0 - Shared API, Theme, Auth, and Notification Client
window.StarClient = (() => {
    const TOKEN_KEY = 'star-auth-token';
    const API_KEY = 'star-api-base-override';
    const THEME_KEY = 'unified-theme';
    const ALLOWED_THEMES = ['theme-dark', 'theme-light', 'theme-cyberpunk', 'theme-neon', 'theme-minimal'];
    const notifications = [];

    function getApiBase() {
        const override = localStorage.getItem(API_KEY);
        if (override && override.trim()) return override.trim().replace(/\/$/, '');
        const meta = document.querySelector('meta[name="star-api-base"]');
        return (meta?.content || 'http://localhost:5078').replace(/\/$/, '');
    }

    function setApiBase(url) {
        if (!url || !url.trim()) localStorage.removeItem(API_KEY);
        else localStorage.setItem(API_KEY, url.trim().replace(/\/$/, ''));
    }

    function getToken() { return localStorage.getItem(TOKEN_KEY) || ''; }
    function setToken(token) {
        if (!token) localStorage.removeItem(TOKEN_KEY);
        else localStorage.setItem(TOKEN_KEY, token);
    }

    function esc(value) {
        return String(value ?? '')
            .replace(/&/g, '&amp;')
            .replace(/</g, '&lt;')
            .replace(/>/g, '&gt;')
            .replace(/"/g, '&quot;')
            .replace(/'/g, '&#39;');
    }

    function buildHeaders(extra = {}) {
        const headers = { ...extra };
        const token = getToken();
        if (token) headers['Authorization'] = `Bearer ${token}`;
        return headers;
    }

    async function request(path, options = {}) {
        const url = path.startsWith('http') ? path : `${getApiBase()}${path}`;
        const controller = new AbortController();
        const externalSignal = options.signal;
        if (externalSignal) {
            if (externalSignal.aborted) controller.abort();
            else externalSignal.addEventListener('abort', () => controller.abort(), { once: true });
        }
        const timer = setTimeout(() => controller.abort(), options.timeoutMs || 25000);
        try {
            const resp = await fetch(url, {
                ...options,
                headers: buildHeaders(options.headers || {}),
                signal: controller.signal
            });
            const ct = resp.headers.get('content-type') || '';
            const data = ct.includes('application/json') ? await resp.json() : await resp.text();
            if (!resp.ok) {
                const msg = (data && typeof data === 'object' && (data.error || data.detail)) || `HTTP ${resp.status}`;
                const err = new Error(msg);
                err.status = resp.status;
                err.data = data;
                throw err;
            }
            return data;
        } finally {
            clearTimeout(timer);
        }
    }

    const get = (path, opts) => request(path, { ...opts, method: 'GET' });
    const post = (path, body, opts) => request(path, {
        ...opts,
        method: 'POST',
        headers: { 'Content-Type': 'application/json', ...(opts?.headers || {}) },
        body: JSON.stringify(body)
    });
    const put = (path, body, opts) => request(path, {
        ...opts,
        method: 'PUT',
        headers: { 'Content-Type': 'application/json', ...(opts?.headers || {}) },
        body: JSON.stringify(body)
    });
    const patch = (path, body, opts) => request(path, {
        ...opts,
        method: 'PATCH',
        headers: { 'Content-Type': 'application/json', ...(opts?.headers || {}) },
        body: JSON.stringify(body)
    });
    const del = (path, opts) => request(path, { ...opts, method: 'DELETE' });
    const upload = (path, formData, opts) => request(path, { ...opts, method: 'POST', body: formData });

    function loadingHtml(label = 'Loading…') {
        return `<div class="star-state"><div class="spinner-border spinner-border-sm text-info me-2" role="status"></div><span>${esc(label)}</span></div>`;
    }

    function skeletonHtml(lines = 3) {
        return Array.from({ length: lines }, () => '<div class="star-skeleton mb-2"></div>').join('');
    }

    function emptyHtml(label = 'No records yet.') {
        return `<div class="star-state star-empty">${esc(label)}</div>`;
    }

    function errorHtml(err) {
        return `<div class="alert alert-danger py-2 px-3 small mb-0">${esc(err?.message || err || 'Request failed.')}</div>`;
    }

    function pushNotification(title, detail, level = 'info') {
        notifications.unshift({ title, detail, level, at: new Date().toLocaleTimeString() });
        if (notifications.length > 25) notifications.pop();
        const badge = document.getElementById('starNotifCount');
        const list = document.getElementById('starNotifList');
        if (badge) {
            badge.textContent = String(notifications.length);
            badge.hidden = notifications.length === 0;
        }
        if (list) {
            list.innerHTML = notifications.map(n => `
                <div class="p-2 border-bottom small" style="border-color:var(--border)!important;">
                    <div class="d-flex justify-content-between"><strong>${esc(n.title)}</strong><span class="text-muted">${esc(n.at)}</span></div>
                    <div class="text-muted">${esc(n.detail)}</div>
                </div>`).join('') || '<div class="p-3 small text-muted">No notifications.</div>';
        }
    }

    async function refreshShellStatus() {
        const pill = document.getElementById('starApiStatusPill');
        if (!pill) return;
        try {
            const h = await get('/api/system/health', { timeoutMs: 2500 });
            pill.className = 'star-status-pill star-status-ok';
            pill.textContent = `API ${h?.status || 'Healthy'}`;
        } catch {
            pill.className = 'star-status-pill star-status-down';
            pill.textContent = 'API Offline';
        }
    }

    function highlightActiveNav() {
        const p = window.location.pathname.toLowerCase();
        document.querySelectorAll('[data-nav-match]').forEach(a => {
            const match = (a.dataset.navMatch || '').toLowerCase();
            const isActive = match && (p === match || p.startsWith(match + '/'));
            a.classList.toggle('active', isActive);
            if (isActive) a.setAttribute('aria-current', 'page');
            else a.removeAttribute('aria-current');
        });
        const crumb = document.getElementById('starBreadcrumbCurrent');
        if (crumb) crumb.textContent = document.title.replace(' - STAR COMMAND CENTER 3.0', '') || 'Workspace';
    }

    function resolveInitialTheme() {
        const saved = localStorage.getItem(THEME_KEY);
        if (saved && ALLOWED_THEMES.includes(saved)) return saved;
        return window.matchMedia && window.matchMedia('(prefers-color-scheme: light)').matches
            ? 'theme-light'
            : 'theme-dark';
    }

    function applyTheme(theme) {
        const chosen = ALLOWED_THEMES.includes(theme) ? theme : 'theme-dark';
        document.body.classList.remove(...ALLOWED_THEMES);
        document.body.classList.add(chosen);
        localStorage.setItem(THEME_KEY, chosen);
        const sel = document.getElementById('uiThemeSelect');
        if (sel && sel.value !== chosen) sel.value = chosen;
        document.dispatchEvent(new CustomEvent('star:theme-changed', { detail: { theme: chosen } }));
    }

    return {
        getApiBase, setApiBase, getToken, setToken, esc,
        get, post, put, patch, del, upload,
        loadingHtml, skeletonHtml, emptyHtml, errorHtml,
        pushNotification, refreshShellStatus, highlightActiveNav,
        resolveInitialTheme, applyTheme,
        THEME_KEY, ALLOWED_THEMES
    };
})();

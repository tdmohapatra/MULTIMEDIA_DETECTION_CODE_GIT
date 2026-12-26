// STAR MULTIMEDIA v2.0 shared frontend helper library
window.StarClient = (() => {
    const TOKEN_KEY = 'star-auth-token';
    const API_KEY = 'star-api-base-override';
    const THEME_KEY = 'unified-theme';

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

    function emptyHtml(label = 'No records yet.') {
        return `<div class="star-state star-empty">${esc(label)}</div>`;
    }

    function errorHtml(err) {
        return `<div class="alert alert-danger py-2 px-3 small mb-0">${esc(err?.message || err || 'Request failed.')}</div>`;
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
        document.querySelectorAll('#mainNav .nav-link[data-nav-match]').forEach(a => {
            const match = (a.dataset.navMatch || '').toLowerCase();
            const isActive = match && (p === match || p.startsWith(match + '/'));
            a.classList.toggle('active', isActive);
            if (isActive) a.setAttribute('aria-current', 'page');
            else a.removeAttribute('aria-current');
        });
    }

    function applyTheme(theme) {
        const allowed = ['theme-dark', 'theme-light', 'theme-cyberpunk', 'theme-neon', 'theme-minimal'];
        const chosen = allowed.includes(theme) ? theme : 'theme-dark';
        document.body.classList.remove(...allowed);
        document.body.classList.add(chosen);
        localStorage.setItem(THEME_KEY, chosen);
        const sel = document.getElementById('uiThemeSelect');
        if (sel && sel.value !== chosen) sel.value = chosen;
    }

    return {
        getApiBase, setApiBase, getToken, setToken, esc,
        get, post, put, patch, del, upload,
        loadingHtml, emptyHtml, errorHtml,
        refreshShellStatus, highlightActiveNav, applyTheme,
        THEME_KEY
    };
})();

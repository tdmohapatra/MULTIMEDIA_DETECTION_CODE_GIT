const apiInput = document.getElementById('apiUrl');
const toggleBtn = document.getElementById('toggleBtn');
const apiDot = document.getElementById('apiDot');
const apiText = document.getElementById('apiText');
const liveGest = document.getElementById('liveGest');
const liveAct = document.getElementById('liveAct');
const mapList = document.getElementById('mapList');

async function loadProfiles() {
  const base = (apiInput.value.trim() || 'http://localhost:5078').replace(/\/$/, '');
  try {
    const r = await fetch(`${base}/api/v2/gestures/profiles`);
    if (!r.ok) return;
    const d = await r.json();
    const items = d.items || [];
    mapList.innerHTML = items.length
      ? items.map(p => `<div style="display:flex;justify-content:space-between;align-items:center;padding:3px 0;border-top:1px solid #263b5e;">
          <span><strong>${p.gestureLabel}</strong> → <code>${p.command}</code></span>
          <button type="button" data-del="${p.id}" style="width:auto;margin:0;padding:1px 6px;background:#ef4444;color:#fff;font-size:10px;">×</button>
        </div>`).join('')
      : '<div style="color:#94a3b8;">No gestures mapped.</div>';
    mapList.querySelectorAll('[data-del]').forEach(btn => {
      btn.addEventListener('click', async () => {
        await fetch(`${base}/api/v2/gestures/profiles/${btn.dataset.del}`, { method: 'DELETE' });
        loadProfiles();
      });
    });
  } catch { }
}

async function pollMonitor() {
  const base = (apiInput.value.trim() || 'http://localhost:5078').replace(/\/$/, '');
  try {
    const r = await fetch(`${base}/api/system/health`);
    if (r.ok) {
      apiDot.classList.add('ok');
      apiText.textContent = 'Connected';
      const l = await fetch(`${base}/api/v2/gestures/latest`);
      if (l.ok) {
        const d = await l.json();
        liveGest.textContent = d.gesture || '—';
        liveAct.textContent = d.command || '—';
      }
      return;
    }
  } catch { }
  apiDot.classList.remove('ok');
  apiText.textContent = 'Offline';
}

async function refresh() {
  const { enabled = false, apiUrl = 'http://localhost:5078' } = await chrome.storage.local.get(['enabled', 'apiUrl']);
  apiInput.value = apiUrl;
  toggleBtn.textContent = enabled ? 'Disable Gesture Browsing' : 'Enable Gesture Browsing';
  toggleBtn.style.background = enabled ? '#ef4444' : '#38bdf8';
  toggleBtn.style.color = enabled ? '#ffffff' : '#061220';
  pollMonitor();
  loadProfiles();
}

toggleBtn.addEventListener('click', async () => {
  const { enabled = false } = await chrome.storage.local.get(['enabled']);
  const next = !enabled;
  await chrome.storage.local.set({ enabled: next, apiUrl: apiInput.value.trim() || 'http://localhost:5078' });
  chrome.runtime.sendMessage({ type: 'STAR_GESTURE_TOGGLE', enabled: next });
  refresh();
});

document.getElementById('saveMapBtn').addEventListener('click', async () => {
  const base = (apiInput.value.trim() || 'http://localhost:5078').replace(/\/$/, '');
  const gestureLabel = document.getElementById('gLabel').value;
  const command = document.getElementById('gCmd').value;
  const msg = document.getElementById('mapMsg');
  try {
    const resp = await fetch(`${base}/api/v2/gestures/profiles`, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ name: `Ext-${gestureLabel}`, gestureLabel, command, requiredFrames: 3, cooldownMs: 2000 })
    });
    msg.textContent = resp.ok ? `Mapped ${gestureLabel} → ${command}` : `Error ${resp.status}`;
    if (resp.ok) loadProfiles();
  } catch { msg.textContent = 'API unreachable'; }
});

document.getElementById('openAppBtn').addEventListener('click', () => {
  chrome.tabs.create({ url: 'http://localhost:5080/Dashboard' });
});

// Backend OpenCvSharp VideoCapture(0) preview inside extension popup
const camBtn = document.getElementById('camBtn');
const camImg = document.getElementById('extCamImg');
let camTimer = null;

function startPreviewLoop(base) {
  if (camTimer) { clearTimeout(camTimer); camTimer = null; }
  camImg.style.display = 'block';
  camBtn.textContent = 'Close Camera';
  let active = true;
  const loadNext = () => {
    if (!active || camTimer === null) return;
    camImg.src = `${base}/api/v2/gestures/preview?t=${Date.now()}`;
  };
  camImg.onload = () => { if (active) camTimer = setTimeout(loadNext, 40); };
  camImg.onerror = () => { if (active) camTimer = setTimeout(loadNext, 150); };
  camTimer = setTimeout(loadNext, 10);
  camImg._stop = () => { active = false; };
}

function stopPreviewLoop() {
  if (camImg._stop) { camImg._stop(); camImg._stop = null; }
  if (camTimer) { clearTimeout(camTimer); camTimer = null; }
  camImg.onload = null;
  camImg.onerror = null;
  camImg.style.display = 'none';
  camImg.removeAttribute('src');
  camBtn.textContent = 'Open Camera';
}

(async () => {
  const base = (apiInput.value.trim() || 'http://localhost:5078').replace(/\/$/, '');
  try {
    const r = await fetch(`${base}/api/v2/gestures/camera/status`);
    if (r.ok && (await r.json()).running) startPreviewLoop(base);
  } catch { }
})();

camBtn.addEventListener('click', async () => {
  const base = (apiInput.value.trim() || 'http://localhost:5078').replace(/\/$/, '');
  const modeEl = document.getElementById('modelMode');
  const frameEl = document.getElementById('frameCtrl');
  const trailEl = document.getElementById('trailCtrl');
  const qualEl = document.getElementById('qualCtrl');
  const saved = await chrome.storage.local.get(['starModelMode', 'starFrameCtrl', 'starTrailCtrl', 'starQualCtrl']);
  if (modeEl && saved.starModelMode) modeEl.value = saved.starModelMode;
  if (frameEl && saved.starFrameCtrl) frameEl.value = saved.starFrameCtrl;
  if (trailEl && saved.starTrailCtrl) trailEl.value = saved.starTrailCtrl;
  if (qualEl && saved.starQualCtrl) qualEl.value = saved.starQualCtrl;
  const syncCamSettings = async () => {
    const m = modeEl ? modeEl.value : 'gesture';
    const f = frameEl ? frameEl.value : '180';
    const t = trailEl ? trailEl.value : '800';
    const q = qualEl ? qualEl.value : '60';
    await chrome.storage.local.set({ starModelMode: m, starFrameCtrl: f, starTrailCtrl: t, starQualCtrl: q });
    await fetch(`${base}/api/v2/gestures/camera/mode?mode=${encodeURIComponent(m)}&detectIntervalMs=${f}&cooldownMs=${t}&jpegQuality=${q}`, { method: 'POST' }).catch(() => {});
  };
  [modeEl, frameEl, trailEl, qualEl].forEach(el => { if (el) el.onchange = syncCamSettings; });
  const mode = modeEl ? modeEl.value : 'gesture';
  if (camTimer) {
    await fetch(`${base}/api/v2/gestures/camera/stop`, { method: 'POST' }).catch(() => {});
    stopPreviewLoop();
  } else {
    await fetch(`${base}/api/v2/gestures/camera/start?mode=${encodeURIComponent(mode)}`, { method: 'POST' }).catch(() => {});
    startPreviewLoop(base);
  }
});

refresh();
setInterval(pollMonitor, 1000);

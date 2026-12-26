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

// Mini live camera inside extension popup
const camBtn = document.getElementById('camBtn');
const camVideo = document.getElementById('extCamVideo');
let camStream = null;
let camTimer = null;
const camSession = `ext-${Math.random().toString(36).slice(2, 10)}`;

function stopExtCam() {
  if (camTimer) { clearInterval(camTimer); camTimer = null; }
  if (camStream) { camStream.getTracks().forEach(t => t.stop()); camStream = null; }
  camVideo.srcObject = null;
  camVideo.style.display = 'none';
  camBtn.textContent = 'Open Camera';
}

camBtn.addEventListener('click', async () => {
  if (camStream) { stopExtCam(); return; }
  try {
    camStream = await navigator.mediaDevices.getUserMedia({ video: true, audio: false });
    camVideo.srcObject = camStream;
    camVideo.style.display = 'block';
    camBtn.textContent = 'Close Camera';
    const c = document.createElement('canvas');
    c.width = 320; c.height = 180;
    const ctx = c.getContext('2d');
    camTimer = setInterval(async () => {
      if (!camStream || !camVideo.videoWidth) return;
      ctx.drawImage(camVideo, 0, 0, c.width, c.height);
      const base = (apiInput.value.trim() || 'http://localhost:5078').replace(/\/$/, '');
      try {
        await fetch(`${base}/api/Detection/process-frame`, {
          method: 'POST',
          headers: { 'Content-Type': 'application/json' },
          body: JSON.stringify({
            sessionId: camSession,
            frameNumber: Date.now(),
            processingMode: 'standard',
            enableHandDetection: true,
            imageData: c.toDataURL('image/jpeg', 0.7),
            returnAnnotatedImage: false
          })
        });
      } catch { }
    }, 350);
  } catch {
    // Permission not granted yet for this extension origin: open camera.html once so Chrome shows the prompt.
    chrome.tabs.create({ url: chrome.runtime.getURL('camera.html') });
  }
});

window.addEventListener('unload', stopExtCam);

refresh();
setInterval(pollMonitor, 1000);

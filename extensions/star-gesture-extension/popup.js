const apiInput = document.getElementById('apiUrl');
const toggleBtn = document.getElementById('toggleBtn');
const apiDot = document.getElementById('apiDot');
const apiText = document.getElementById('apiText');
const liveGest = document.getElementById('liveGest');
const liveAct = document.getElementById('liveAct');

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
  } catch { msg.textContent = 'API unreachable'; }
});

document.getElementById('openAppBtn').addEventListener('click', () => {
  chrome.tabs.create({ url: 'http://localhost:5080/Dashboard' });
});

refresh();
setInterval(pollMonitor, 1000);

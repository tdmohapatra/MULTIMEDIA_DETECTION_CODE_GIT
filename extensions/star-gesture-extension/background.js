let pollTimer = null;
let lastCommandAt = '';

async function executeBrowserCommand(command, gesture) {
  const [tab] = await chrome.tabs.query({ active: true, currentWindow: true });
  if (!tab?.id) return;

  const action = command || ({
    OpenPalm: 'browser:scroll_down',
    ThumbsUp: 'browser:scroll_up',
    Victory: 'browser:new_tab',
    Fist: 'browser:close_tab',
    Pointing: 'browser:zoom_in'
  }[gesture] || '');

  switch (action) {
    case 'browser:scroll_down':
      await chrome.scripting.executeScript({ target: { tabId: tab.id }, func: () => window.scrollBy({ top: 380, behavior: 'smooth' }) });
      break;
    case 'browser:scroll_up':
      await chrome.scripting.executeScript({ target: { tabId: tab.id }, func: () => window.scrollBy({ top: -380, behavior: 'smooth' }) });
      break;
    case 'browser:new_tab':
      await chrome.tabs.create({});
      break;
    case 'browser:close_tab':
      await chrome.tabs.remove(tab.id);
      break;
    case 'browser:next_tab': {
      const tabs = await chrome.tabs.query({ currentWindow: true });
      const idx = tabs.findIndex(t => t.id === tab.id);
      if (tabs.length > 1) await chrome.tabs.update(tabs[(idx + 1) % tabs.length].id, { active: true });
      break;
    }
    case 'browser:prev_tab': {
      const tabs = await chrome.tabs.query({ currentWindow: true });
      const idx = tabs.findIndex(t => t.id === tab.id);
      if (tabs.length > 1) await chrome.tabs.update(tabs[(idx - 1 + tabs.length) % tabs.length].id, { active: true });
      break;
    }
    case 'browser:back':
      await chrome.tabs.goBack(tab.id);
      break;
    case 'browser:forward':
      await chrome.tabs.goForward(tab.id);
      break;
    case 'browser:refresh':
      await chrome.tabs.reload(tab.id);
      break;
    case 'browser:zoom_in': {
      const z = await chrome.tabs.getZoom(tab.id);
      await chrome.tabs.setZoom(tab.id, Math.min(2.0, z + 0.15));
      break;
    }
    case 'browser:zoom_out': {
      const z = await chrome.tabs.getZoom(tab.id);
      await chrome.tabs.setZoom(tab.id, Math.max(0.5, z - 0.15));
      break;
    }
    case 'browser:zoom_reset':
      await chrome.tabs.setZoom(tab.id, 1.0);
      break;
  }
}

async function pollOnce() {
  const { enabled = false, apiUrl = 'http://localhost:5078' } = await chrome.storage.local.get(['enabled', 'apiUrl']);
  if (!enabled) return;
  const base = apiUrl.replace(/\/$/, '');

  try {
    await fetch(`${base}/api/v2/gestures/extension-heartbeat`, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({
        extensionId: chrome.runtime.id,
        browser: navigator.userAgent.includes('Edg/') ? 'Edge' : 'Chrome'
      })
    });
    const resp = await fetch(`${base}/api/v2/gestures/latest`);
    if (!resp.ok) return;
    const data = await resp.json();
    if (data?.gesture && data.activatedAtUtc && data.activatedAtUtc !== lastCommandAt) {
      lastCommandAt = data.activatedAtUtc;
      await executeBrowserCommand(data.command, data.gesture);
    }
  } catch { }
}

chrome.runtime.onMessage.addListener((msg) => {
  if (msg?.type === 'STAR_GESTURE_TOGGLE') {
    if (pollTimer) { clearInterval(pollTimer); pollTimer = null; }
    if (msg.enabled) {
      pollOnce();
      pollTimer = setInterval(pollOnce, 600);
    }
  }
});

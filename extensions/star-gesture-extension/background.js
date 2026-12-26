let pollTimer = null;
let lastCommandAt = '';

async function executeGestureAction(gesture) {
  const [tab] = await chrome.tabs.query({ active: true, currentWindow: true });
  if (!tab?.id) return;

  switch (gesture) {
    case 'OpenPalm':
      await chrome.scripting.executeScript({ target: { tabId: tab.id }, func: () => window.scrollBy({ top: 380, behavior: 'smooth' }) });
      break;
    case 'ThumbsUp':
      await chrome.scripting.executeScript({ target: { tabId: tab.id }, func: () => window.scrollBy({ top: -380, behavior: 'smooth' }) });
      break;
    case 'Victory':
      await chrome.tabs.create({});
      break;
    case 'Fist':
      await chrome.tabs.remove(tab.id);
      break;
    case 'Pointing':
      const z = await chrome.tabs.getZoom(tab.id);
      await chrome.tabs.setZoom(tab.id, Math.min(2.0, z + 0.15));
      break;
  }
}

async function pollOnce() {
  const { enabled = false, apiUrl = 'http://localhost:5078' } = await chrome.storage.local.get(['enabled', 'apiUrl']);
  if (!enabled) return;

  try {
    const resp = await fetch(`${apiUrl.replace(/\/$/, '')}/api/v2/gestures/latest`);
    if (!resp.ok) return;
    const data = await resp.json();
    if (data?.gesture && data.activatedAtUtc && data.activatedAtUtc !== lastCommandAt) {
      lastCommandAt = data.activatedAtUtc;
      await executeGestureAction(data.gesture);
    }
  } catch { }
}

chrome.runtime.onMessage.addListener((msg) => {
  if (msg?.type === 'STAR_GESTURE_TOGGLE') {
    if (pollTimer) { clearInterval(pollTimer); pollTimer = null; }
    if (msg.enabled) pollTimer = setInterval(pollOnce, 600);
  }
});

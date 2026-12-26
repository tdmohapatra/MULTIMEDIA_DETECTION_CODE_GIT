const apiInput = document.getElementById('apiUrl');
const uiInput = document.getElementById('uiUrl');
const toggleBtn = document.getElementById('toggleBtn');
const apiDot = document.getElementById('apiDot');
const apiText = document.getElementById('apiText');

async function checkApi(base) {
  try {
    const r = await fetch(`${base.replace(/\/$/, '')}/api/system/health`);
    if (r.ok) {
      apiDot.classList.add('ok');
      apiText.textContent = 'Connected';
      return;
    }
  } catch { }
  apiDot.classList.remove('ok');
  apiText.textContent = 'Offline';
}

async function refresh() {
  const { enabled = false, apiUrl = 'http://localhost:5078', uiUrl = 'http://localhost:5080' } =
    await chrome.storage.local.get(['enabled', 'apiUrl', 'uiUrl']);
  apiInput.value = apiUrl;
  uiInput.value = uiUrl;
  toggleBtn.textContent = enabled ? 'Disable Gesture Browsing' : 'Enable Gesture Browsing';
  toggleBtn.style.background = enabled ? '#ef4444' : '#38bdf8';
  toggleBtn.style.color = enabled ? '#ffffff' : '#061220';
  checkApi(apiUrl);
}

toggleBtn.addEventListener('click', async () => {
  const { enabled = false } = await chrome.storage.local.get(['enabled']);
  const next = !enabled;
  await chrome.storage.local.set({
    enabled: next,
    apiUrl: apiInput.value.trim() || 'http://localhost:5078',
    uiUrl: uiInput.value.trim() || 'http://localhost:5080'
  });
  chrome.runtime.sendMessage({ type: 'STAR_GESTURE_TOGGLE', enabled: next });
  refresh();
});

document.getElementById('openCamBtn').addEventListener('click', () => {
  const ui = (uiInput.value.trim() || 'http://localhost:5080').replace(/\/$/, '');
  chrome.windows.create({ url: `${ui}/ModelCanvas`, type: 'popup', width: 460, height: 560 });
});

document.getElementById('openAppBtn').addEventListener('click', () => {
  const ui = (uiInput.value.trim() || 'http://localhost:5080').replace(/\/$/, '');
  chrome.tabs.create({ url: `${ui}/Dashboard` });
});

refresh();

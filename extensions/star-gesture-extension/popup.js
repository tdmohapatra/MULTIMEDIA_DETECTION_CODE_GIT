const apiInput = document.getElementById('apiUrl');
const toggleBtn = document.getElementById('toggleBtn');

async function refresh() {
  const { enabled = false, apiUrl = 'http://localhost:5078' } = await chrome.storage.local.get(['enabled', 'apiUrl']);
  apiInput.value = apiUrl;
  toggleBtn.textContent = enabled ? 'Disable Gesture Browsing' : 'Enable Gesture Browsing';
  toggleBtn.style.background = enabled ? '#ef4444' : '#38bdf8';
  toggleBtn.style.color = enabled ? '#ffffff' : '#061220';
}

toggleBtn.addEventListener('click', async () => {
  const { enabled = false } = await chrome.storage.local.get(['enabled']);
  const next = !enabled;
  await chrome.storage.local.set({ enabled: next, apiUrl: apiInput.value.trim() || 'http://localhost:5078' });
  chrome.runtime.sendMessage({ type: 'STAR_GESTURE_TOGGLE', enabled: next });
  refresh();
});

refresh();

const video = document.getElementById('camVideo');
const gName = document.getElementById('gName');
const gAct = document.getElementById('gAct');
const stopBtn = document.getElementById('stopBtn');
const sessionId = `extcam-${Math.random().toString(36).slice(2, 10)}`;
let stream = null;
let timer = null;

async function start() {
  const { apiUrl = 'http://localhost:5078' } = await chrome.storage.local.get(['apiUrl']);
  const base = apiUrl.replace(/\/$/, '');
  try {
    stream = await navigator.mediaDevices.getUserMedia({ video: true, audio: false });
    video.srcObject = stream;
    const c = document.createElement('canvas');
    c.width = 320; c.height = 180;
    const ctx = c.getContext('2d');

    timer = setInterval(async () => {
      if (!stream || !video.videoWidth) return;
      ctx.drawImage(video, 0, 0, c.width, c.height);
      try {
        await fetch(`${base}/api/Detection/process-frame`, {
          method: 'POST',
          headers: { 'Content-Type': 'application/json' },
          body: JSON.stringify({
            sessionId,
            frameNumber: Date.now(),
            processingMode: 'standard',
            enableHandDetection: true,
            imageData: c.toDataURL('image/jpeg', 0.7),
            returnAnnotatedImage: false
          })
        });
        const r = await fetch(`${base}/api/v2/gestures/latest`);
        if (r.ok) {
          const d = await r.json();
          gName.textContent = d.gesture || '—';
          gAct.textContent = d.command || '—';
        }
      } catch { }
    }, 350);
  } catch (err) {
    gName.textContent = err.message || 'Permission denied';
  }
}

stopBtn.addEventListener('click', () => {
  if (timer) clearInterval(timer);
  if (stream) stream.getTracks().forEach(t => t.stop());
  window.close();
});

start();

const progressBox = document.querySelector('#progress');
if (progressBox?.dataset.busy === "true") {
  async function poll() {
    try {
      const response = await fetch(progressBox.dataset.url, {cache: 'no-store'});
      if (response.ok) {
        const s = await response.json();
        if (!s.busy) { location.reload(); return; }
        document.querySelector('#stage').textContent = s.stage;
        document.querySelector('#detail').textContent = s.detail;
        document.querySelector('#counts').textContent = s.total ? s.completed + ' / ' + s.total : '';
      }
    } finally { setTimeout(poll, 1800); }
  }
  poll();
}

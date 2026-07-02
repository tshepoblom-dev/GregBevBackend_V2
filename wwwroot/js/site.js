(() => {
  'use strict';

  // ── Toast auto-dismiss ────────────────────────────────────────────────
  const toast = document.getElementById('toast');
  if (toast) {
    setTimeout(() => {
      toast.style.transition = 'opacity .4s';
      toast.style.opacity    = '0';
      setTimeout(() => toast.remove(), 400);
    }, 4000);
  }

  // ── Table search filter ───────────────────────────────────────────────
  const search = document.getElementById('tableSearch');
  if (search) {
    search.addEventListener('input', function () {
      const q = this.value.toLowerCase();
      document.querySelectorAll('.data-table tbody tr').forEach(row => {
        row.style.display = row.textContent.toLowerCase().includes(q) ? '' : 'none';
      });
    });
  }

  // ── Confirm before dangerous forms ───────────────────────────────────
  document.querySelectorAll('[data-confirm]').forEach(el =>
    el.addEventListener('click', function (e) {
      if (!confirm(this.dataset.confirm)) e.preventDefault();
    })
  );

  // ── Escape key closes modals ──────────────────────────────────────────
  document.addEventListener('keydown', e => {
    if (e.key === 'Escape')
      document.querySelectorAll('.modal-overlay[style*="flex"]').forEach(m =>
        m.style.display = 'none');
  });

  // ── Click outside modal to close ────────────────────────────────────
  document.querySelectorAll('.modal-overlay').forEach(overlay =>
    overlay.addEventListener('click', e => {
      if (e.target === overlay) overlay.style.display = 'none';
    })
  );

  // ── AJAX helper (used by inline edit) ────────────────────────────────
  window.gbFetch = async function (url, method = 'GET', body = null) {
    const headers = { 'Content-Type': 'application/json' };

    // Read JWT stored in cookie for API calls
    const jwt = document.cookie.split(';')
      .map(c => c.trim()).find(c => c.startsWith('gb_jwt='));
    if (jwt) headers['Authorization'] = 'Bearer ' + jwt.split('=')[1];

    // CSRF for state-changing requests
    if (method !== 'GET') {
      const csrf = document.querySelector('input[name=__RequestVerificationToken]')?.value;
      if (csrf) headers['RequestVerificationToken'] = csrf;
    }

    const resp = await fetch(url, {
      method, headers,
      body: body ? JSON.stringify(body) : undefined
    });

    if (!resp.ok) {
      const err = await resp.json().catch(() => ({ error: resp.statusText }));
      throw new Error(err.error || 'Request failed');
    }
    return resp.status === 204 ? null : resp.json();
  };

})();

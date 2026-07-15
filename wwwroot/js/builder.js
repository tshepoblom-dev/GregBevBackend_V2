(() => {
  'use strict';
  const cfg = window.BUILDER_CONFIG;
  if (!cfg) return;

  let sections = cfg.sections ? JSON.parse(JSON.stringify(cfg.sections)) : [];
  let editingSectionId = null;
  let editingFieldId = null;
  let editingFieldSectionId = null;
  let dirty = false;
  let lastDeleted = null;

  const tree        = document.getElementById('sectionsTree');
  const phoneBody   = document.getElementById('phoneBody');
  const fieldModal  = document.getElementById('fieldModal');
  const sectionModal= document.getElementById('sectionModal');

  const fieldTypeMeta = {
    YesNoNA:        { unit: false, unit2: false, opts: false, label: 'Yes/No/N/A' },
    Text:           { unit: false, unit2: false, opts: false, label: 'Text' },
    DefectText:     { unit: false, unit2: false, opts: false, label: 'Defect text' },
    Number:         { unit: true,  unit2: false, opts: false, label: 'Number' },
    Measurement:    { unit: true,  unit2: false, opts: false, label: 'Measurement' },
    MeasurementPair:{ unit: true,  unit2: true,  opts: false, label: 'Measurement pair' },
    Date:           { unit: false, unit2: false, opts: false, label: 'Date' },
    Signature:      { unit: false, unit2: false, opts: false, label: 'Signature' },
    Photo:          { unit: false, unit2: false, opts: false, label: 'Photo' },
    GPS:            { unit: false, unit2: false, opts: false, label: 'GPS' },
    Dropdown:       { unit: false, unit2: false, opts: true,  label: 'Dropdown' },
    Header:         { unit: false, unit2: false, opts: false, label: 'Header' },
  };

  const uuid = () => crypto.randomUUID ? crypto.randomUUID()
    : 'xxxxxxxx-xxxx-4xxx-yxxx-xxxxxxxxxxxx'.replace(/[xy]/g, c =>
        { const r=Math.random()*16|0; return (c==='x'?r:r&0x3|0x8).toString(16); });

  const esc = s => String(s??'').replace(/&/g,'&amp;').replace(/</g,'&lt;').replace(/>/g,'&gt;').replace(/"/g,'&quot;');

  function findSection(id) { return sections.find(s => s.id === id); }

  // ── Render ────────────────────────────────────────────────────────────
  function renderTree() {
    tree.innerHTML = '';
    sections.forEach((sec, si) => {
      const node = document.createElement('div');
      node.className = 'section-node';
      node.dataset.sectionId = sec.id;
      node.innerHTML = `
        <div class="section-node-header">
          ${cfg.isEditable ? `<button type="button" class="drag-handle" data-drag="section" aria-label="Reorder section">⠿</button>` : ''}
          <span style="flex:1">${esc(sec.title)}</span>
          <span style="font-size:11px;color:var(--text-hint)">${sec.fields.length} field${sec.fields.length!==1?'s':''}</span>
          ${cfg.isEditable?`<button type="button" class="icon-btn" data-act="edit-sec" data-id="${sec.id}" aria-label="Edit section">✎</button><button type="button" class="icon-btn" data-act="del-sec" data-id="${sec.id}" aria-label="Delete section">✕</button>`:''}
        </div>
        <div class="fields-list" data-section-id="${sec.id}">
          ${sec.fields.map(f => `
            <div class="field-node">
              ${cfg.isEditable ? `<button type="button" class="drag-handle" data-drag="field" aria-label="Reorder field">⠿</button>` : ''}
              <span class="field-type-pill">${esc(fieldTypeMeta[f.fieldType]?.label??f.fieldType)}</span>
              <span class="field-label">${esc(f.label)}</span>
              ${f.isRequired?'<span style="color:var(--danger);font-weight:700;flex-shrink:0">*</span>':''}
              ${cfg.isEditable?`<div class="field-actions"><button type="button" class="icon-btn" data-act="edit-fld" data-fid="${f.id}" data-sid="${sec.id}" aria-label="Edit field">✎</button><button type="button" class="icon-btn" data-act="del-fld" data-fid="${f.id}" data-sid="${sec.id}" aria-label="Delete field">✕</button></div>`:''}
            </div>`).join('')}
          ${cfg.isEditable?`<button type="button" class="add-field-btn" data-act="add-fld" data-sid="${sec.id}">+ Add field</button>`:''}
        </div>`;
      tree.appendChild(node);
    });
    tree.querySelectorAll('.field-node').forEach(n =>
      n.addEventListener('mouseenter', () => n.querySelector('.field-actions')?.style && (n.querySelector('.field-actions').style.opacity='1'))
    );
    tree.querySelectorAll('.field-node').forEach(n =>
      n.addEventListener('mouseleave', () => n.querySelector('.field-actions')?.style && (n.querySelector('.field-actions').style.opacity='0'))
    );
    tree.querySelectorAll('[data-act]').forEach(el =>
      el.addEventListener('click', e => { e.stopPropagation(); handleAction(el); })
    );
    initSortable();
    renderPreview();
  }

  function handleAction(el) {
    const act = el.dataset.act;
    if (act === 'edit-sec')  openEditSection(el.dataset.id);
    else if (act === 'del-sec')  deleteSection(el.dataset.id);
    else if (act === 'add-fld')  openAddField(el.dataset.sid);
    else if (act === 'edit-fld') openEditField(el.dataset.fid, el.dataset.sid);
    else if (act === 'del-fld')  deleteField(el.dataset.fid, el.dataset.sid);
  }

  function renderPreview() {
    const previews = {
      YesNoNA: () => `<div style="display:flex;gap:6px"><button class="yn">Yes</button><button class="yn">No</button><button class="yn">N/A</button></div>`,
      Text: () => `<input class="preview-input" placeholder="Enter text…" readonly/>`,
      DefectText: () => `<textarea class="preview-input" rows="3" placeholder="Describe defect…" readonly></textarea>`,
      Number: f => `<input class="preview-input" type="number" readonly/> <span style="font-size:12px;color:var(--text-hint)">${f.unit??''}</span>`,
      Measurement: f => `<input class="preview-input" type="number" readonly/> <span style="font-size:12px;color:var(--text-hint)">${f.unit??''}</span>`,
      MeasurementPair: () => `<div style="display:flex;gap:6px"><input class="preview-input" placeholder="Original" readonly/><input class="preview-input" placeholder="Adjusted" readonly/></div>`,
      Date: () => `<input class="preview-input" type="date" readonly/>`,
      Signature: () => `<div class="preview-sig-box">Tap to sign</div>`,
      Photo: () => `<div class="preview-photo-box">📷 Tap to capture</div>`,
      GPS: () => `<div style="font-size:12px;color:var(--text-hint)">📍 Auto-captured</div>`,
      Dropdown: () => `<select class="preview-input" disabled><option>Select…</option></select>`,
    };
    phoneBody.innerHTML = sections.map(s => `
      <div class="preview-section">
        <div class="preview-section-title">${esc(s.title)}</div>
        ${s.fields.map(f => {
          if (f.fieldType === 'Header') return `<div class="preview-header-field">${esc(f.label)}</div>`;
          const input = (previews[f.fieldType] ?? (() => `<input class="preview-input" readonly/>`))(f);
          return `<div class="preview-field"><div class="preview-field-label">${esc(f.label)}${f.isRequired?'<span style="color:var(--danger)">*</span>':''}</div>${input}</div>`;
        }).join('')}
      </div>`).join('');
  }

  // ── Section ops ───────────────────────────────────────────────────────
  function openAddSection() {
    editingSectionId = null;
    document.getElementById('sectionModalTitle').textContent = 'Add section';
    document.getElementById('sectionTitle').value = '';
    document.getElementById('sectionInstruction').value = '';
    document.getElementById('sectionRepeatable').checked = false;
    sectionModal.style.display = 'flex';
    document.getElementById('sectionTitle').focus();
  }

  function openEditSection(id) {
    const s = findSection(id);
    if (!s) return;
    editingSectionId = id;
    document.getElementById('sectionModalTitle').textContent = 'Edit section';
    document.getElementById('sectionTitle').value = s.title;
    document.getElementById('sectionInstruction').value = s.instruction ?? '';
    document.getElementById('sectionRepeatable').checked = s.isRepeatable ?? false;
    sectionModal.style.display = 'flex';
  }

  function deleteSection(id) {
    const idx = sections.findIndex(s => s.id === id);
    if (idx < 0) return;
    const removed = sections[idx];
    if (!confirm(`Delete section "${removed.title}" and its ${removed.fields.length} field(s)?`)) return;
    sections.splice(idx, 1);
    lastDeleted = { type: 'section', data: removed, index: idx };
    dirty = true; renderTree(); scheduleAutosave();
    showUndoToast(`Section "${removed.title}" removed`);
  }

  document.getElementById('saveSectionBtn')?.addEventListener('click', () => {
    const title = document.getElementById('sectionTitle').value.trim();
    if (!title) { document.getElementById('sectionTitle').classList.add('input-error'); return; }
    document.getElementById('sectionTitle').classList.remove('input-error');
    if (editingSectionId) {
      const s = findSection(editingSectionId);
      if (s) { s.title = title; s.instruction = document.getElementById('sectionInstruction').value; s.isRepeatable = document.getElementById('sectionRepeatable').checked; }
    } else {
      sections.push({ id: uuid(), title, instruction: document.getElementById('sectionInstruction').value, isRepeatable: document.getElementById('sectionRepeatable').checked, sortOrder: sections.length, fields: [] });
    }
    sectionModal.style.display = 'none';
    dirty = true; renderTree(); scheduleAutosave();
  });

  ['closeSectionModal','cancelSectionModal'].forEach(id =>
    document.getElementById(id)?.addEventListener('click', () => sectionModal.style.display = 'none'));

  // ── Field ops ─────────────────────────────────────────────────────────
  function openAddField(sectionId) {
    editingFieldId = null; editingFieldSectionId = sectionId;
    document.getElementById('fieldModalTitle').textContent = 'Add field';
    resetFieldModal();
    fieldModal.style.display = 'flex';
    document.getElementById('fieldLabel').focus();
  }

  function openEditField(fieldId, sectionId) {
    const s = findSection(sectionId);
    const f = s?.fields.find(x => x.id === fieldId);
    if (!f) return;
    editingFieldId = fieldId; editingFieldSectionId = sectionId;
    document.getElementById('fieldModalTitle').textContent = 'Edit field';
    document.getElementById('fieldType').value = f.fieldType;
    document.getElementById('fieldLabel').value = f.label;
    document.getElementById('fieldHelpText').value = f.helpText ?? '';
    document.getElementById('fieldUnit').value = f.unit ?? '';
    document.getElementById('fieldUnit2').value = f.unit2 ?? '';
    document.getElementById('fieldRequired').checked = f.isRequired;
    document.getElementById('fieldDefect').checked = f.isDefectTrackable;
    document.getElementById('fieldOptions').value =
      f.dropdownOptionsJson ? JSON.parse(f.dropdownOptionsJson).join('\n') : '';
    updateFieldTypeUI();
    fieldModal.style.display = 'flex';
  }

  function deleteField(fieldId, sectionId) {
    const s = findSection(sectionId);
    if (!s) return;
    const idx = s.fields.findIndex(f => f.id === fieldId);
    if (idx < 0) return;
    const removed = s.fields[idx];
    if (!confirm(`Delete field "${removed.label}"?`)) return;
    s.fields.splice(idx, 1);
    lastDeleted = { type: 'field', data: removed, index: idx, sectionId };
    dirty = true; renderTree(); scheduleAutosave();
    showUndoToast(`Field "${removed.label}" removed`);
  }

  function undoLastDelete() {
    if (!lastDeleted) return;
    if (lastDeleted.type === 'section') {
      sections.splice(lastDeleted.index, 0, lastDeleted.data);
    } else if (lastDeleted.type === 'field') {
      const s = findSection(lastDeleted.sectionId);
      if (s) s.fields.splice(lastDeleted.index, 0, lastDeleted.data);
    }
    const el = document.getElementById('undoIndicator');
    if (el) { clearTimeout(el._dismissTimer); el.style.opacity = '0'; }
    lastDeleted = null;
    dirty = true; renderTree(); scheduleAutosave();
  }

  function showUndoToast(msg) {
    let el = document.getElementById('undoIndicator');
    if (!el) {
      el = document.createElement('div');
      el.id = 'undoIndicator';
      el.className = 'save-indicator';
      el.style.bottom = '64px';
      document.body.appendChild(el);
    }
    el.innerHTML = '';
    el.className = 'save-indicator save-ok';
    el.style.opacity = '1';
    const text = document.createElement('span');
    text.textContent = msg + ' — ';
    const undoBtn = document.createElement('button');
    undoBtn.type = 'button';
    undoBtn.className = 'save-indicator-undo';
    undoBtn.textContent = 'Undo';
    undoBtn.addEventListener('click', undoLastDelete);
    el.appendChild(text);
    el.appendChild(undoBtn);
    clearTimeout(el._dismissTimer);
    el._dismissTimer = setTimeout(() => { el.style.opacity = '0'; lastDeleted = null; }, 5000);
  }

  function resetFieldModal() {
    document.getElementById('fieldType').value = 'YesNoNA';
    document.getElementById('fieldLabel').value = '';
    document.getElementById('fieldHelpText').value = '';
    document.getElementById('fieldUnit').value = '';
    document.getElementById('fieldUnit2').value = '';
    document.getElementById('fieldRequired').checked = false;
    document.getElementById('fieldDefect').checked = true;
    document.getElementById('fieldOptions').value = '';
    updateFieldTypeUI();
  }

  document.getElementById('fieldType')?.addEventListener('change', updateFieldTypeUI);

  function updateFieldTypeUI() {
    const meta = fieldTypeMeta[document.getElementById('fieldType').value] ?? {};
    document.getElementById('unitRow').style.display     = meta.unit  ? '' : 'none';
    document.getElementById('unit2Row').style.display    = meta.unit2 ? '' : 'none';
    document.getElementById('dropdownRow').style.display = meta.opts  ? '' : 'none';
  }

  document.getElementById('saveFieldBtn')?.addEventListener('click', () => {
    const label = document.getElementById('fieldLabel').value.trim();
    if (!label) { document.getElementById('fieldLabel').classList.add('input-error'); return; }
    document.getElementById('fieldLabel').classList.remove('input-error');

    const s = findSection(editingFieldSectionId);
    if (!s) return;

    const opts = document.getElementById('fieldOptions').value
      .split('\n').map(x => x.trim()).filter(Boolean);

    const fieldData = {
      id: editingFieldId ?? uuid(),
      fieldType:            document.getElementById('fieldType').value,
      label,
      helpText:             document.getElementById('fieldHelpText').value || null,
      unit:                 document.getElementById('fieldUnit').value || null,
      unit2:                document.getElementById('fieldUnit2').value || null,
      isRequired:           document.getElementById('fieldRequired').checked,
      isDefectTrackable:    document.getElementById('fieldDefect').checked,
      dropdownOptionsJson:  opts.length ? JSON.stringify(opts) : null,
      sortOrder:            editingFieldId ? s.fields.find(f=>f.id===editingFieldId)?.sortOrder : s.fields.length,
    };

    if (editingFieldId) {
      const idx = s.fields.findIndex(f => f.id === editingFieldId);
      if (idx >= 0) s.fields[idx] = fieldData;
    } else {
      s.fields.push(fieldData);
    }

    fieldModal.style.display = 'none';
    dirty = true; renderTree(); scheduleAutosave();
  });

  ['closeFieldModal','cancelFieldModal'].forEach(id =>
    document.getElementById(id)?.addEventListener('click', () => fieldModal.style.display = 'none'));

  // ── Drag & Drop ───────────────────────────────────────────────────────
  let sectionSortable = null;
  const fieldSortables = new Map();

  function initSortable() {
    if (!cfg.isEditable || typeof Sortable === 'undefined') return;

    // Destroy existing instances first
    if (sectionSortable) sectionSortable.destroy();
    fieldSortables.forEach(s => s.destroy());
    fieldSortables.clear();

    // Section-level drag (reorder sections)
    sectionSortable = new Sortable(tree, {
      animation: 150,
      handle: '[data-drag="section"]',
      draggable: '.section-node',
      ghostClass: 'drag-ghost',
      onEnd(evt) {
        if (evt.oldIndex === evt.newIndex) return;
        const moved = sections.splice(evt.oldIndex, 1)[0];
        sections.splice(evt.newIndex, 0, moved);
        sections.forEach((s, i) => s.sortOrder = i);
        dirty = true;
        renderTree();
        scheduleAutosave();
      }
    });

    // Field-level drag inside each section
    tree.querySelectorAll('.fields-list').forEach(list => {
      const sectionId = list.dataset.sectionId;
      const sortable = new Sortable(list, {
        animation: 150,
        handle: '[data-drag="field"]',
        draggable: '.field-node',
        ghostClass: 'drag-ghost',
        // allow dragging fields between sections
        group: 'fields',
        onEnd(evt) {
          const fromSectionId = evt.from.dataset.sectionId;
          const toSectionId   = evt.to.dataset.sectionId;
          const fromSection   = findSection(fromSectionId);
          const toSection     = findSection(toSectionId);
          if (!fromSection || !toSection) return;

          const [movedField] = fromSection.fields.splice(evt.oldIndex, 1);
          toSection.fields.splice(evt.newIndex, 0, movedField);

          fromSection.fields.forEach((f, i) => f.sortOrder = i);
          if (fromSectionId !== toSectionId)
            toSection.fields.forEach((f, i) => f.sortOrder = i);

          dirty = true;
          renderTree();
          scheduleAutosave();
        }
      });
      fieldSortables.set(sectionId, sortable);
    });
  }


  let saveTimer = null;
  function scheduleAutosave() { clearTimeout(saveTimer); saveTimer = setTimeout(saveToServer, 1500); }

  async function saveToServer() {
    if (!dirty || !cfg.isEditable) return;
    const payload = sections.map((s, si) => ({
      id: s.id?.length === 36 ? s.id : undefined,
      title: s.title, instruction: s.instruction,
      sortOrder: si, isRepeatable: s.isRepeatable,
      fields: s.fields.map((f, fi) => ({
        id: f.id?.length === 36 ? f.id : undefined,
        fieldType: f.fieldType, label: f.label, helpText: f.helpText,
        unit: f.unit, unit2: f.unit2, isRequired: f.isRequired,
        sortOrder: fi, defaultValue: f.defaultValue,
        dropdownOptionsJson: f.dropdownOptionsJson, validationJson: f.validationJson,
        conditionalJson: f.conditionalJson, isDefectTrackable: f.isDefectTrackable
      }))
    }));
    try {
      const r = await fetch(cfg.saveSectionsUrl, {
        method: 'POST',
        headers: {
          'Content-Type': 'application/json',
          'RequestVerificationToken': document.querySelector('input[name=__RequestVerificationToken]')?.value ?? ''
        },
        body: JSON.stringify(payload)
      });
      if (r.ok) { dirty = false; showSave('Saved'); }
      else showSave('Save failed', true);
    } catch { showSave('Save failed', true); }
  }

  function showSave(msg, err = false) {
    let el = document.getElementById('saveIndicator');
    if (!el) { el = document.createElement('div'); el.id = 'saveIndicator'; el.className = 'save-indicator'; document.body.appendChild(el); }
    el.textContent = msg; el.className = `save-indicator ${err ? 'save-error' : 'save-ok'}`;
    el.style.opacity = '1';
    setTimeout(() => el.style.opacity = '0', 2000);
  }

  // ── Publish ───────────────────────────────────────────────────────────
  document.getElementById('btnPublish')?.addEventListener('click', async () => {
    await saveToServer();
    if (!confirm(`Publish "${cfg.templateName}" v${cfg.templateVersion}? It will be locked for further editing — use Clone to edit after publishing.`)) return;
    const form = Object.assign(document.createElement('form'), { method: 'post', action: cfg.publishUrl });
    const csrf = document.createElement('input');
    Object.assign(csrf, { type: 'hidden', name: '__RequestVerificationToken',
      value: document.querySelector('input[name=__RequestVerificationToken]')?.value ?? '' });
    form.appendChild(csrf);
    document.body.appendChild(form);
    form.submit();
  });

  document.getElementById('btnAddSection')?.addEventListener('click', openAddSection);
  document.addEventListener('keydown', e => {
    if (e.key === 'Escape') {
      fieldModal.style.display = 'none';
      sectionModal.style.display = 'none';
    }
  });

  renderTree();
})();

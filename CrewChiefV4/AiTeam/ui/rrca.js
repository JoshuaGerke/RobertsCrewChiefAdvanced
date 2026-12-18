// Oberfläche nach Robs Designentwurf. Alle Werte kommen aus der App (RrcaForm), nichts ist Beispieldaten.
(() => {
  const root = document.getElementById('rrca-design');
  const $ = s => root.querySelector(s), $$ = s => Array.from(root.querySelectorAll(s));
  const bridge = window.chrome && window.chrome.webview;
  let initialized = false;
  const send = (cmd, data) => {
    if (bridge && (initialized || cmd === 'ready')) bridge.postMessage(Object.assign({ cmd, uiLanguage: I.language }, data || {}));
  };
  const I = window.RRCAI18n, t = text => I.t(text);
  let lastLive = null;
  let timelineKey;
  const members = ['ben', 'mik', 'sara'];
  const idle = { ben: 'Beobachtet die Strategie', mik: 'Beobachtet das Fahrzeug', sara: 'Hat die Seiten im Blick' };
  let state = { roles: { ben: true, mik: true, sara: true } }, noticeTimer, noticeText;

  function notify(text) {
    noticeText=text;const n = $('#rrca-notice'); n.textContent = t(text); n.hidden = false;
    clearTimeout(noticeTimer); noticeTimer = setTimeout(() => { n.hidden = true; }, 12000);
  }
  function page(name) {
    $$('[data-page]').forEach(b => b.setAttribute('aria-selected', b.dataset.page === name ? 'true' : 'false'));
    $$('[role=tabpanel]').forEach(p => { p.hidden = p.id !== 'rrca-' + name; });
  }
  function syncRoles(speaking) {
    $$('[data-member]').forEach(i => { i.checked = !!state.roles[i.dataset.member]; });
    $$('[data-card]').forEach(c => {
      const m = c.dataset.card;
      c.classList.toggle('off', !state.roles[m]);
      c.classList.toggle('sending', state.roles[m] && speaking === m);
    });
    $$('[data-status]').forEach(el => {
      const m = el.dataset.status, on = state.roles[m];
      el.textContent = t(!on ? 'Ausgeschaltet' : speaking === m ? '● Funkt gerade' : m === 'sara' && state.voiceReadiness && !state.voiceReadiness.ready ? 'Noch nicht bereit, siehe Hinweis oben' : idle[m]);
      el.classList.toggle('lime', on && speaking === m);
    });
  }

  function fillSelect(sel, options, value) {
    sel.innerHTML = '';
    options.forEach(o => { const opt = document.createElement('option'); opt.value = o.id; opt.textContent = o.name; if(o.ui)opt.dataset.uiText=o.ui; sel.appendChild(opt); });
    if (value != null && !options.some(o => o.id === value)) {
      const opt = document.createElement('option'); opt.value = value; opt.textContent = value; sel.appendChild(opt);
    }
    if (value != null) sel.value = value;
  }
  function fillVoices(list, current) {
    members.forEach(m => {
      const sel = $('[data-voice-select=' + m + ']');
      const empty = { id: '', name:t('Stimme auswählen'), ui:'Stimme auswählen' };
      const opts = list && list.length ? (!current[m] ? [empty].concat(list) : list) :
        [{ id: current[m] || '', name: t(current[m] ? 'Gespeicherte Stimme' : 'Stimme auswählen'), ui: current[m] ? 'Gespeicherte Stimme' : 'Stimme auswählen' }];
      fillSelect(sel, opts, current[m]);
    });
  }

  function buildSchedule(topics) {
    const box = $('#rrca-schedule'); box.innerHTML = '';
    $('#rrca-topic-count').textContent = t(topics.length + ' Themen');
    topics.forEach(t => {
      const row = document.createElement('div'); row.className = 'schedule-row'; row.dataset.topic = t.id; row.dataset.recommendedSeconds = t.recommendedSeconds; row.title = I.t(t.hint);
      // Rob 23.11.: nur An/Aus; wie oft ein Bericht kommt, bestimmt die Crew selbst.
      row.innerHTML = '<span></span><label class="switch"><input type="checkbox" data-part="on"></label>';
      row.querySelector('span').textContent = I.t(t.label);
      row.dataset.label=t.label; row.dataset.hint=t.hint;
      row.querySelector('[data-part=on]').checked = t.on;
      const update = () => { const on = row.querySelector('[data-part=on]').checked; row.classList.toggle('inactive', !on); };
      row.querySelector('[data-part=on]').addEventListener('change', update); update();
      box.appendChild(row);
      I.attach('[data-topic='+t.id+'] > span','schedule');
      row.querySelectorAll('input').forEach(i=>i.setAttribute('aria-label', I.t(t.label)+' · '+({on:I.t('An'),seconds:I.t('Alle / s'),minus:'− / s',plus:'+ / s'}[i.dataset.part])));
    });
  }

  function updateGreetingPreview() {
    const name = $('[data-setting=driverNickname]').value.trim() || $('[data-setting=driverName]').value.trim();
    $('#rrca-greeting-preview').textContent = name ? I.pick('Beispiel: „Hallo '+name+', willkommen in …“ · Strecke und Session kommen aus der Simulation.', 'Example (German radio): “Hallo '+name+', willkommen in …” · Track and session come from the sim.', 'Ejemplo (radio en alemán): «Hallo '+name+', willkommen in …» · Circuito y sesión proceden del simulador.') : t('Trage deinen Fahrernamen ein.');
  }
  ['driverName', 'driverNickname'].forEach(key => $('[data-setting=' + key + ']').addEventListener('input', updateGreetingPreview));

  function syncAudioLevels(levels) {
    if (!levels) return;
    $$('[data-audio-level]').forEach(i => {
      const channel = i.dataset.audioLevel;
      if (document.activeElement !== i && !i.dataset.dragging) i.value = levels[channel];
      $('#rrca-' + channel + '-value').textContent = i.value + ' %';
      i.setAttribute('aria-valuetext', i.value + I.pick(' Prozent',' percent',' por ciento'));
    });
  }
  $$('[data-audio-level]').forEach(i => {
    let timer;
    const sendLevel = persist => send('setAudioLevel', { channel: i.dataset.audioLevel, percent: Number(i.value), persist });
    i.addEventListener('input', () => {
      i.dataset.dragging = 'true';
      $('#rrca-' + i.dataset.audioLevel + '-value').textContent = i.value + ' %';
      clearTimeout(timer); timer = setTimeout(() => sendLevel(false), 100);
    });
    i.addEventListener('change', () => { clearTimeout(timer); delete i.dataset.dragging; sendLevel(true); });
  });
  $('#rrca-mik-numbers').addEventListener('click', () => send('testMikNumbers', { spelled: false }));
  $('#rrca-mik-numbers-spelled').addEventListener('click', () => send('testMikNumbers', { spelled: true }));


  function applyInit(d) {
    state = d;
    syncAudioLevels(d.audioLevels);
    $('#rrca-version').dataset.uiText=d.version;$('#rrca-version').textContent=t(d.version);
    fillSelect($('#rrca-game'), d.games.map(g => ({ id: g, name: g })), null);
    $('#rrca-auto').checked = d.autoDetect;
    syncRoles(null);
    fillVoices(null, d.voices);
    fillSelect($('#rrca-mic'), [{ id: '', name: t('Windows-Standardgerät'), ui:'Windows-Standardgerät' }].concat(d.microphones.map(m => ({ id: m, name: m }))), d.microphone);
    $('#rrca-ptt').dataset.uiValue = d.ptt;
    $('#rrca-ptt').value = t(d.ptt);
    $('#rrca-radio-effect').checked = d.radioEffect;
    $('#rrca-spotter-mode').value = d.realisticMode ? 'realistic' : 'normal';
    $('#rrca-recorder').checked = d.recorder;
    $('#rrca-memory').checked = d.memoryEnabled;
    if (typeof d.sendDriverNames === 'boolean') $('#rrca-send-names').checked = d.sendDriverNames;
    $('#rrca-memory-status').textContent = t(t(d.memoryStatus || ''));
    $('#rrca-memory-folder').textContent = d.memoryFolder || '';
    $('#rrca-diag-status').textContent = t(d.recorderStatus);
    if (typeof d.probe === 'boolean') $('#rrca-probe').checked = d.probe;
    if (d.probeStatus != null) $('#rrca-probe-status').textContent = t(d.probeStatus);
    applyRecords(d);
    $('#key-openrouter').textContent = t(d.keys.openrouter || 'kein Schlüssel hinterlegt');
    $('#key-elevenlabs').textContent = t(d.keys.elevenlabs || 'kein Schlüssel hinterlegt');
    if (!d.keys.openrouter || !d.keys.elevenlabs) $('#rrca-keys').open = true;
    $$('[data-setting]').forEach(i => {
      const v = d.settings[i.dataset.setting];
      if (i.tagName === 'SELECT' && v != null && !Array.from(i.options).some(o => o.value === String(v))) {
        const opt = document.createElement('option'); opt.value = v; opt.textContent = v; i.appendChild(opt);
      }
      i.value = v == null ? '' : v;
    });
    updateGreetingPreview();
    buildSchedule(d.topics);
    initialized = true;
    $('#rrca-save').disabled = false;
  }

  // Bestzeiten-Datenbank: je Simulation getrennt, Schalter, Übersicht und Bereinigen mit Sicherheitsabfrage.
  let recordSims = [];
  function renderRecords() {
    const status = $('#rrca-records-status');
    if (!status) return;
    status.textContent = recordSims.length === 0 ? t('Noch keine Bestzeiten gespeichert.')
      : t('Gespeichert') + ': ' + recordSims.map(s => s.game + ' · ' + s.count + ' ' + t(s.count === 1 ? 'Kombination' : 'Kombinationen')).join(' | ');
    const scope = $('#rrca-records-scope'), current = scope.value;
    scope.innerHTML = '';
    const all = document.createElement('option'); all.value = ''; all.textContent = t('Alle Simulationen'); scope.appendChild(all);
    recordSims.forEach(s => { const o = document.createElement('option'); o.value = s.game; o.textContent = s.game; scope.appendChild(o); });
    scope.value = recordSims.some(s => s.game === current) ? current : '';
    $('#rrca-records-clear').disabled = recordSims.length === 0;
  }
  function applyRecords(d) {
    if (typeof d.records === 'boolean') $('#rrca-records').checked = d.records;
    if (Array.isArray(d.recordSims)) { recordSims = d.recordSims; renderRecords(); }
  }
  let confirmDialog = null;
  function confirmClearRecords() {
    const game = $('#rrca-records-scope').value;
    if (!confirmDialog) {
      confirmDialog = document.createElement('dialog'); confirmDialog.className = 'help-dialog'; confirmDialog.id = 'rrca-records-confirm';
      confirmDialog.innerHTML = '<h2></h2><p></p><div class="row" style="justify-content:flex-end;gap:10px"><button type="button" class="button" data-answer="no"></button><button type="button" class="button primary" data-answer="yes"></button></div>';
      document.body.appendChild(confirmDialog);
      confirmDialog.querySelector('[data-answer=no]').addEventListener('click', () => confirmDialog.close());
      confirmDialog.querySelector('[data-answer=yes]').addEventListener('click', () => { send('clearRecords', { game: confirmDialog.dataset.game || null }); confirmDialog.close(); });
    }
    confirmDialog.dataset.game = game;
    confirmDialog.querySelector('h2').textContent = t('Bestzeiten löschen');
    confirmDialog.querySelector('p').textContent = (game ? t('Sicher alle Bestzeiten dieser Simulation löschen?') + ' (' + game + ')' : t('Sicher alle Daten löschen? Alle Bestzeiten aller Simulationen werden entfernt.')) +
      ' ' + t('Das kann nicht rückgängig gemacht werden.');
    confirmDialog.querySelector('[data-answer=no]').textContent = t('Abbrechen');
    confirmDialog.querySelector('[data-answer=yes]').textContent = t('Ja, löschen');
    confirmDialog.showModal(); confirmDialog.querySelector('[data-answer=no]').focus(); // sicherer Standard: Abbrechen
  }
  document.addEventListener('rrca-language-changed', renderRecords);

  // 0.52: Verbrauchskachel – heute, Monat, ElevenLabs-Rest bis zum Abrechnungstag (unter 10 % mit Warnung).
  function applyUsage(u) {
    const lang = I.language === 'de' ? 'de-DE' : I.language === 'es' ? 'es-ES' : 'en-GB';
    const n = v => Number(v || 0).toLocaleString(lang), usd = v => Number(v || 0).toLocaleString(lang, { minimumFractionDigits: 2, maximumFractionDigits: 2 });
    const line = (de, en, es, p) => I.pick(de, en, es) + ': ' + n(p.elChars) + ' ' + I.pick('Zeichen', 'characters', 'caracteres') + ' (≈ ' + n(p.elCredits) + ' Credits' +
      (p.elSaved > 0 ? ', ' + n(p.elSaved) + ' ' + I.pick('gespart', 'saved', 'ahorrados') : '') + ') · OpenRouter ' + n(p.orTokens) + ' Tokens' + (p.orUsd > 0 ? ', $' + usd(p.orUsd) : '');
    $('#rrca-usage-today').textContent = line('Heute', 'Today', 'Hoy', u.today || {});
    $('#rrca-usage-month').textContent = line('Monat', 'Month', 'Mes', u.month || {});
    const left = $('#rrca-usage-left'), warn = $('#rrca-usage-warn');
    if (u.limit > 0) {
      left.textContent = I.pick('ElevenLabs übrig', 'ElevenLabs left', 'ElevenLabs restante') + ': ' + n(u.left) + ' / ' + n(u.limit) + ' ' + I.pick('Zeichen', 'characters', 'caracteres') +
        (u.reset ? ' ' + I.pick('bis', 'until', 'hasta') + ' ' + u.reset : '');
      warn.textContent = I.pick('ElevenLabs: weniger als 10 % der Zeichen übrig.', 'ElevenLabs: less than 10 % of characters left.', 'ElevenLabs: queda menos del 10 % de los caracteres.');
      warn.hidden = !u.low;
    } else { left.textContent = I.pick('ElevenLabs-Abo: noch nicht abgefragt.', 'ElevenLabs plan: not checked yet.', 'Plan de ElevenLabs: aún sin consultar.'); warn.hidden = true; }
  }

  $('#rrca-output-mode').addEventListener('change', e => send('setRadioOutputMode', { mode: Number(e.target.value) }));

  function applyLive(d) {
    if (Number.isInteger(d.radioOutputMode)) $('#rrca-output-mode').value = String(d.radioOutputMode);
    lastLive=d;
    applyRecords(d);
    if (typeof d.autoDetect === 'boolean') $('#rrca-auto').checked = d.autoDetect;
    syncAudioLevels(d.audioLevels);
    state.voiceReadiness = d.voiceReadiness;
    if (typeof d.memoryEnabled === 'boolean') $('#rrca-memory').checked = d.memoryEnabled;
    if (typeof d.sendDriverNames === 'boolean') $('#rrca-send-names').checked = d.sendDriverNames;
    if (d.memoryStatus != null) $('#rrca-memory-status').textContent = t(d.memoryStatus);
    if (d.memoryFolder != null) $('#rrca-memory-folder').textContent = d.memoryFolder;
    if (typeof d.recorder === "boolean") $('#rrca-recorder').checked = d.recorder;
    if (d.recorderStatus != null) $('#rrca-diag-status').textContent = t(d.recorderStatus);
    if (typeof d.probe === 'boolean') $('#rrca-probe').checked = d.probe;
    if (d.probeStatus != null) $('#rrca-probe-status').textContent = t(d.probeStatus);
    if (d.usage) applyUsage(d.usage);
    const liveRadio = $('#rrca-live-radio-status');
    const radioStatus = d.radioStatus;
    liveRadio.hidden = !d.telemetrySource && !radioStatus;
    const statusParts = [];
    if (d.telemetrySource) statusParts.push(t('Datenquelle') + ' · ' + d.telemetrySource);
    if (radioStatus) {
      const holds = { Corner:'Kurven-Sperre', Battle:'Zweikampf', Crisis:'Vorfall' };
      statusParts.push(t(radioStatus.routineOpen ? 'Routinefunk frei' : (holds[radioStatus.mode] || 'Routinefunk wartet')));
      if (Number.isFinite(radioStatus.inputHz)) statusParts.push(radioStatus.inputHz + ' Hz ' + t('beobachtet'));
      if (radioStatus.chaseActive) statusParts.push(t('Aufholphase läuft'));
      const pit = { clear:'Freie Lücke wahrscheinlich', traffic:'Verkehr möglich', unknown:'Schätzung offen' };
      if (pit[radioStatus.pitExit]) statusParts.push(t('Boxenausfahrt') + ' · ' + t(pit[radioStatus.pitExit]));
      if (Number.isFinite(radioStatus.fuelTarget)) {
        const target = new Intl.NumberFormat(I.language, { minimumFractionDigits: 2, maximumFractionDigits: 2 }).format(radioStatus.fuelTarget);
        statusParts.push(t('Aktives Sparziel') + ' ' + target + ' ' + t('Liter pro Runde'));
      }
    }
    liveRadio.textContent = statusParts.join(' · ');
    $('#rrca-conn').textContent = t(d.connected ? d.game : (d.sourceStatus || 'Kein Spiel verbunden'));
    const run = $('#rrca-run'), game = $('#rrca-game');
    run.textContent = t(d.running ? 'Stopp' : 'Start');
    run.classList.toggle('primary', !d.running); run.classList.toggle('danger', !!d.running);
    game.disabled = !!d.running;
    if (d.game && document.activeElement !== game) game.value = d.game;
    $('#rrca-conn-dot').classList.toggle('off', !d.connected);
    $('#rrca-rail-hint').textContent = t(d.connected ? 'Live-Daten vom Spiel' : (d.sourceStatus ? 'Quelle erreichbar · Fahrdaten fehlen' : 'Wartet auf das Spiel'));
    $('#rrca-where').textContent = d.connected ? [d.game, d.track, t(d.session)].filter(Boolean).join(' · ') : t(d.sourceStatus || 'Kein Spiel verbunden');
    const sub = $('#rrca-sub');
    sub.textContent = d.connected ? [d.driver, d.carClass, d.lastLap ? t('Letzte Runde ' + d.lastLap) : ''].filter(Boolean).join(' · ')
      : t(!d.running ? ($('#rrca-auto').checked ? 'Automatische Spielerkennung ist aktiv. Ein eindeutig laufendes Spiel wird auch im Hintergrund erkannt. Bei mehreren laufenden Sims das gewünschte Spiel in den Vordergrund holen.' : 'Spiel auswählen und Start drücken. Die automatische Spielerkennung ist ausgeschaltet.')
      : (d.sourceStatus ? d.sourceHint : 'Die Crew läuft. Spiel starten und ins Auto setzen, damit Fahrdaten ankommen.'));
    if (d.connected && d.saraSideStatus) sub.textContent += ' · ' + t(d.saraSideStatus);
    $('#m-pos').textContent = d.position > 0 ? 'P' + d.position : '–';
    $('#m-pos-sub').textContent = t(d.position > 0 && d.cars > 0 ? 'von ' + d.cars + ' in deiner Klasse' : ' ');
    $('#m-lap-label').textContent = t(d.timed ? 'Restzeit' : 'Runde');
    $('#m-lap').textContent = d.lapValue || '–';
    $('#m-lap-sub').textContent = t(d.lapSub || ' ');
    $('#m-gap').textContent = d.gapValue || '–';
    $('#m-gap-sub').textContent = t(d.gapSub || ' ');

    const warn = d.warning;
    $('#rrca-warn').hidden = !warn;
    if (warn) {
      $('#rrca-warn-text').textContent = t(warn.text);
      const b = $('#rrca-warn-button'); b.hidden = !warn.cmd; b.textContent = t(warn.button || ''); b.dataset.cmd = warn.cmd || '';
    }

    const radio = d.radio || [];
    const nextTimelineKey = JSON.stringify(radio.length ? radio : [I.language]);
    if (timelineKey !== nextTimelineKey) {
      timelineKey = nextTimelineKey;
      const tl = $('#rrca-timeline');
      const rows = document.createDocumentFragment();
      if (!radio.length) {
        const row = document.createElement('div'); row.className = 'timeline empty';
        row.textContent = t('Noch nichts gefunkt.'); rows.appendChild(row);
      }
      for (let i = radio.length - 1; i >= 0; i--) {
        const r = radio[i], row = document.createElement('div');
        row.className = 'timeline';
        row.innerHTML = '<time></time><b></b><span></span>';
        row.children[0].textContent = r.time; row.children[1].textContent = r.member.toUpperCase(); row.children[2].textContent = r.text;
        rows.appendChild(row);
      }
      tl.replaceChildren(rows);
    }
    const last = radio[radio.length - 1];
    $('#rrca-speaker').textContent = t(last ? last.member + (d.speaking ? ' · funkt gerade' : ' · zuletzt ' + last.time) : 'Funk');
    $('#rrca-quote').textContent = last ? last.text : t('Noch kein Funkspruch.');
    syncRoles(d.speaking);
  }

  function readTopics() {
    return $$('#rrca-schedule .schedule-row').map(r => ({
      id: r.dataset.topic, on: r.querySelector('[data-part=on]').checked,
      seconds: Number(r.dataset.recommendedSeconds) || 120, minus: 7, plus: 8
    }));
  }

  $$('[data-page]').forEach(b => b.addEventListener('click', () => page(b.dataset.page)));
  $$('[data-goto]').forEach(b => b.addEventListener('click', () => page(b.dataset.goto)));
  $$('[data-member]').forEach(i => i.addEventListener('change', () => {
    state.roles[i.dataset.member] = i.checked; syncRoles(null); send('setMember', { member: i.dataset.member, on: i.checked });
  }));
  $('#rrca-sara-only').addEventListener('click', () => { state.roles = { ben: false, mik: false, sara: true }; syncRoles(null); send('saraOnly'); });
  $$('[data-voice-select]').forEach(s => s.addEventListener('change', () => send('setVoice', { member: s.dataset.voiceSelect, id: s.value })));
  $$('[data-voice]').forEach(b => b.addEventListener('click', () => send('testVoice', { member: b.dataset.voice })));
  $('#rrca-phrase-play').addEventListener('click', () => {
    const index = Number($('#rrca-phrase-variant').value);
    if (!Number.isInteger(index) || index < 1 || index > 16) return;
    send('testRacePhrase', { situation: $('#rrca-phrase-situation').value, member: $('#rrca-phrase-speaker').value, variant: index - 1 });
  });
  root.addEventListener('click', e => {
    const b = e.target.closest('[data-cmd]'); if (!b || !b.dataset.cmd) return;
    e.preventDefault();
    if (b.dataset.cmd === 'openKeys') { page('team'); $('#rrca-keys').open = true; $('#rrca-keys').scrollIntoView(); return; }
    send(b.dataset.cmd);
  });
  $('#rrca-game').addEventListener('change', e => send('setGame', { name: e.target.value }));
  $('#rrca-auto').addEventListener('change', e => send('setAutoDetect', { on: e.target.checked }));
  $('#rrca-mic').addEventListener('change', e => send('setMicrophone', { name: e.target.value }));
  $('#rrca-radio-effect').addEventListener('change', e => send('setRadioEffect', { on: e.target.checked }));
  $('#rrca-spotter-mode').addEventListener('change', e => send('setSpotterMode', { realistic: e.target.value === 'realistic' }));
  $('#rrca-send-names').addEventListener('change', e => send('setSendNames', { on: e.target.checked }));
  $('#rrca-memory').addEventListener('change', e => send('setMemory', { on: e.target.checked }));
  $('#rrca-recorder').addEventListener('change', e => send('setRecorder', { on: e.target.checked }));
  $('#rrca-probe').addEventListener('change', e => send('setProbe', { on: e.target.checked }));
  $('#rrca-records').addEventListener('change', e => send('setRecords', { on: e.target.checked }));
  $('#rrca-records-clear').addEventListener('click', confirmClearRecords);
  $$('[data-key-save]').forEach(b => b.addEventListener('click', () => {
    const input = $('#key-' + b.dataset.keySave + '-input'); const key = input.value.trim();
    if (!key) { notify('Erst den Schlüssel einfügen.'); return; }
    input.value = ''; send('saveKey', { provider: b.dataset.keySave, key });
  }));
  $$('[data-key-delete]').forEach(b => b.addEventListener('click', () => send('deleteKey', { provider: b.dataset.keyDelete })));
  $('#rrca-save').addEventListener('click', () => {
    if (!$$('[data-setting]').every(i => i.reportValidity())) return;
    const settings = {}; $$('[data-setting]').forEach(i => { settings[i.dataset.setting] = i.value; });
    send('saveSettings', { settings, topics: readTopics() });
  });
  const ask = () => { const q = $('#rrca-question').value.trim(); if (!q) return; $('#rrca-question').value = ''; notify('Frage an die Crew: ' + q); send('ask', { text: q }); };
  $('#rrca-send').addEventListener('click', ask);
  $('#rrca-question').addEventListener('keydown', e => { if (e.key === 'Enter') ask(); });

  if (bridge) {
    bridge.addEventListener('message', e => {
      const d = e.data;
      if (!d || typeof d !== 'object') return;
      if (d.type === 'handshake') send('ready', { navigation: d.navigation });
      else if (d.type === 'init') applyInit(d);
      else if (d.type === 'live') applyLive(d);
      else if (d.type === 'records') applyRecords(d);
      else if (d.type === 'audioLevels') syncAudioLevels(d.audioLevels);
      else if (d.type === 'voices') fillVoices(d.list, d.current);
      else if (d.type === 'notice') notify(d.text);
      else if (d.type === 'document') I.openDocument(d.title,d.text);
      else if (d.type === 'update') { const b = $('#rrca-update'); b.dataset.version = d.version; b.textContent = I.pick('Update auf ', 'Install update ', 'Actualizar a ') + d.version; b.hidden = false; if (d.ask) setTimeout(() => b.click(), 600); document.addEventListener('rrca-language-changed', () => { b.textContent = I.pick('Update auf ', 'Install update ', 'Actualizar a ') + b.dataset.version; }); }
    });
  } else {
    notify('Diese Seite läuft nur im RRCA-Fenster von Crew Chief.');
  }
  document.addEventListener('rrca-language-changed',()=>{
    updateGreetingPreview();syncRoles(null);
    if(noticeText && !$('#rrca-notice').hidden)$('#rrca-notice').textContent=t(noticeText);
    $$('[data-ui-text]').forEach(el=>el.textContent=t(el.dataset.uiText));
    $$('[data-ui-value]').forEach(el=>el.value=t(el.dataset.uiValue));
    if (state.keys) {
      $('#key-openrouter').textContent = t(state.keys.openrouter || 'kein Schlüssel hinterlegt');
      $('#key-elevenlabs').textContent = t(state.keys.elevenlabs || 'kein Schlüssel hinterlegt');
    }
    $$('#rrca-schedule .schedule-row').forEach(row=>{row.firstElementChild.firstChild.nodeValue=t(row.dataset.label);row.title=t(row.dataset.hint);row.querySelectorAll('input').forEach(i=>i.setAttribute('aria-label',t(row.dataset.label)+' · '+({on:t('An'),seconds:t('Alle / s'),minus:'− / s',plus:'+ / s'}[i.dataset.part])));});
    $('#rrca-topic-count').textContent=t($$('#rrca-schedule .schedule-row').length+' Themen');
    if(lastLive)applyLive(lastLive);
  });
  page('cockpit');
})();

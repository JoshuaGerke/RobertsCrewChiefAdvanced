// RRCA interface localisation and contextual help. Loads languages and translations from i18n/*.json.
(() => {
  'use strict';

  function loadJsonSync(url) {
    try {
      const xhr = new XMLHttpRequest();
      xhr.open('GET', url, false);
      xhr.send(null);
      if (xhr.status === 200 || xhr.status === 0) return JSON.parse(xhr.responseText);
    } catch (_) { }
    return null;
  }

  const registry = loadJsonSync('i18n/languages.json') || {
    default: 'de',
    fallback: 'en',
    languages: [
      { code: 'de', culture: 'de-DE', displayName: 'Deutsch' },
      { code: 'en', culture: 'en-GB', displayName: 'English' },
      { code: 'es', culture: 'es-ES', displayName: 'Español' }
    ]
  };
  const langs = registry.languages || [];
  const supportedCodes = langs.map(l => l.code);
  const byCode = Object.fromEntries(langs.map(l => [l.code, l]));
  const bundleCache = {};

  function getBundle(code) {
    if (!bundleCache[code]) {
      bundleCache[code] = loadJsonSync('i18n/' + code + '.json') || { words: {}, help: {}, extra: {}, patterns: {} };
    }
    return bundleCache[code];
  }

  function matchLanguage(tag) {
    const v = String(tag || '').trim().toLowerCase();
    if (!v) return null;
    if (byCode[v]) return v;
    for (const l of langs) {
      if (Array.isArray(l.aliases) && l.aliases.includes(v)) return l.code;
    }
    const prefix = v.split(/[-_]/)[0];
    return byCode[prefix] ? prefix : null;
  }

  let language = registry.fallback || 'en';
  try {
    for (const l of (navigator.languages && navigator.languages.length ? navigator.languages : [navigator.language])) {
      const matched = matchLanguage(l);
      if (matched) { language = matched; break; }
    }
  } catch (_) { }
  try {
    const saved = localStorage.getItem('rrca.uiLanguage');
    if (supportedCodes.includes(saved)) language = saved;
  } catch (_) { }

  // Preload default (de) and fallback (en) bundles so helpKeys and fallbacks are always available.
  const defaultBundle = getBundle(registry.default || 'de');
  const fallbackBundle = getBundle(registry.fallback || 'en');

  function activeBundle() { return getBundle(language); }
  function fmt(tpl, ...args) {
    return String(tpl || '').replace(/\{(\d+)\}/g, (_, i) => (args[i] !== undefined ? args[i] : ''));
  }
  function p(key, ...args) {
    const b = activeBundle();
    const tpl = (b.patterns && b.patterns[key]) || (fallbackBundle.patterns && fallbackBundle.patterns[key]) || (defaultBundle.patterns && defaultBundle.patterns[key]) || '';
    return fmt(tpl, ...args);
  }

  const records = [], attributes = [], seen = new WeakSet();
  const pick = (de, en, es) => language === 'en' ? en : language === 'es' ? es : de;

  const patternRules = [
    [/^Vorschau(.*)$/, tail => p('preview', tail)],
    [/^(\d+) Themen$/, n => p('topics', n)],
    [/^von (\d+) in deiner Klasse$/, n => p('ofInClass', n)],
    [/^Runde (\d+)( · Uhr abgelaufen)?$/, (n, end) => p('lap', n, end ? p('lapClockExpired') : '')],
    [/^(\d+) Runden verbleibend$/, n => p('lapsRemaining', n)],
    [/^(.*): Datenquelle erreichbar$/, sim => p('dataSourceReachable', sim)],
    [/^Controller-Aktion „KI-Team anfunken“(?: oder Taste (.*))?$/, key => key ? p('controllerActionKey', key) : p('controllerAction')],
    [/^Letzte Runde (.*)$/, time => p('lastLap', time)],
    [/^hinterlegt (.*)$/, mask => p('stored', mask)],
    [/^(.*) · funkt gerade$/, name => p('onRadio', name)],
    [/^(.*) · zuletzt (.*)$/, (name, time) => p('lastSeen', name, time)],
    [/^Bestzeitdifferenz zu (.*)$/, name => p('bestLapDiff', name)],
    [/^auf (.*) vor dir( · Näherung)?$/, (name, est) => p('gapAheadNamed', name, est ? p('approx') : '')],
    [/^auf (.*?)( · Näherung)?( · vorne (.*))?$/, (name, est, front, rest) => p('gapNamed', name, est ? p('approx') : '', front ? p('aheadPrefix', rest.replace(' ungefähr ', p('approxWord'))) : '')],
    [/^Diagnose: (.*)$/, value => p('diagnostics', t(value).replace('verworfen=', t('verworfen=')))],
    [/^Messung: (.*)$/, value => p('measurement', t(value))],
    [/^läuft · (.+?) · (\d+) s · (.+) Bilder\/s · (\d+) Gegner$/, (sim, sec, fps, n) => p('runningStats', sim, sec, fps, n)],
    [/^verbunden · (RaceRoom|AMS2)$/, sim => p('connected', sim)],
    [/^Fehler · Datenstruktur passt nicht \((.*)\)$/, why => p('layoutMismatch', why)],
    [/^Fehler beim Schreiben · (.*)$/, why => p('errorWriting', why)],
    [/^Fehler · (.*)$/, why => p('errorGeneric', why)],
    [/^Telemetrie-Messung aktiv\. Bericht: (.*)$/, path => p('probeActive', path)],
    [/^Telemetrie-Messung konnte nicht starten: (.*)$/, why => p('probeFailed', why)],
    [/^Ältere Aufnahmen ins Archiv verschoben: (\d+) Dateien\. Lokale Diagnose aktiv: (.*)$/, (n, path) => p('archiveMoved', n, path)],
    [/^Lokale Diagnose aktiv: (.*)$/, path => p('diagActive', path)],
    [/^Frage an die Crew: (.*)$/, value => p('questionForCrew', value)],
    [/^Bestzeiten gelöscht: (.*)$/, game => p('personalBestsDeleted', game)],
    [/^Dokument nicht im Paket gefunden: (.*)$/, name => p('docNotFound', name)],
    [/^(\d+) Stimmen geladen\. Auswahl wird sofort gespeichert, mit „Probe“ anhören\.$/, n => p('voicesLoaded', n)],
    [/^(.*): Stimme gespeichert\. Jetzt „Sara als Spotter erzeugen“ drücken\.$/, who => p('voiceSavedSara', who)],
    [/^(.*): Stimme gespeichert\.$/, who => p('voiceSaved', who)],
    [/^Fehler bei "([^"]+)": (.*)$/, (cmd, msg) => p('commandError', cmd, msg)],
    [/^(\d+)\/(\d+) Originalclips bereit; (\d+) fehlen\. Sara-Spotterpack: (geprüft|fehlt\/veraltet)$/, (ready, total, missing, status) => p('preparedClips', ready, total, missing, status === 'geprüft' ? p('packChecked') : p('packMissing'))]
  ];

  function lookupWord(s) {
    const b = activeBundle();
    if (language === (registry.default || 'de')) return (b.extra && b.extra[s]) || null;
    if (b.words && Object.prototype.hasOwnProperty.call(b.words, s) && b.words[s]) return b.words[s];
    if (b.extra && Object.prototype.hasOwnProperty.call(b.extra, s) && b.extra[s]) return b.extra[s];
    if (fallbackBundle.words && Object.prototype.hasOwnProperty.call(fallbackBundle.words, s)) return fallbackBundle.words[s];
    if (fallbackBundle.extra && Object.prototype.hasOwnProperty.call(fallbackBundle.extra, s)) return fallbackBundle.extra[s];
    return null;
  }

  function hasWordKey(s) {
    return (fallbackBundle.words && Object.prototype.hasOwnProperty.call(fallbackBundle.words, s)) ||
      (defaultBundle.extra && Object.prototype.hasOwnProperty.call(defaultBundle.extra, s));
  }

  function t(text) {
    if (typeof text !== 'string') return text;
    const s = text.trim();
    const translated = lookupWord(s);
    if (translated) return text.replace(s, () => translated);
    for (const [rx, format] of patternRules) {
      const m = s.match(rx);
      if (m) return text.replace(s, () => format(...m.slice(1)));
    }
    return text;
  }

  function getHelpTopic(key) {
    const b = activeBundle();
    return (b.help && b.help[key]) || (fallbackBundle.help && fallbackBundle.help[key]) || (defaultBundle.help && defaultBundle.help[key]) || null;
  }

  function scan(root) {
    const walk = document.createTreeWalker(root, NodeFilter.SHOW_TEXT);
    while (walk.nextNode()) {
      const n = walk.currentNode, p = n.parentElement;
      if (seen.has(n) || !p || p.closest('script,style,#rrca-help-dialog,[data-no-i18n]')) continue;
      seen.add(n);
      if (hasWordKey(n.nodeValue.trim())) records.push({ node: n, de: n.nodeValue, last: n.nodeValue });
    }
    root.querySelectorAll('[title],[placeholder],[aria-label]').forEach(el => {
      if (el.closest('[data-no-i18n]') && el.tagName !== 'SELECT') return;
      for (const key of ['title', 'placeholder', 'aria-label']) {
        const value = el.getAttribute(key);
        if (value && hasWordKey(value.trim()) && !attributes.some(r => r.el === el && r.key === key)) {
          attributes.push({ el, key, de: value });
        }
      }
    });
    refresh();
  }

  function refresh() {
    document.documentElement.lang = language;
    for (const r of records) {
      if (r.node.isConnected && r.node.nodeValue === r.last) {
        r.node.nodeValue = t(r.de);
        r.last = r.node.nodeValue;
      }
    }
    for (const r of attributes) if (r.el.isConnected) r.el.setAttribute(r.key, t(r.de));
    document.querySelectorAll('[data-help]').forEach(b => {
      const topic = getHelpTopic(b.dataset.help);
      if (!topic) return;
      b.setAttribute('aria-label', t('Hilfe') + ': ' + topic.title);
      b.title = t('Hilfe') + ': ' + topic.title;
    });
    const select = document.getElementById('rrca-language');
    if (select) select.value = language;
    if (dialog && dialog.open) {
      if (dialog.dataset.document) dialog.querySelector('button').textContent = t('Schließen');
      else renderHelp(dialog.dataset.topic);
    }
  }

  let dialog = null, returnFocus = null, fieldNumber = 0;
  function renderHelp(key) {
    const h = getHelpTopic(key);
    if (!h) return;
    dialog.dataset.topic = key;
    dialog.querySelector('h2').textContent = h.title;
    dialog.querySelector('p').textContent = h.text;
    dialog.querySelector('button').textContent = t('Schließen');
  }
  function openHelp(key, button) {
    if (!getHelpTopic(key)) return;
    delete dialog.dataset.document;
    dialog.classList.remove('document-dialog');
    returnFocus = button;
    renderHelp(key);
    dialog.showModal();
    dialog.querySelector('button').focus();
  }
  function openDocument(title, text) {
    if (typeof title !== 'string' || typeof text !== 'string') return;
    returnFocus = document.activeElement;
    dialog.dataset.document = 'true';
    dialog.classList.add('document-dialog');
    dialog.querySelector('h2').textContent = title;
    dialog.querySelector('p').textContent = text;
    dialog.querySelector('button').textContent = t('Schließen');
    if (!dialog.open) dialog.showModal();
    dialog.querySelector('button').focus();
  }
  function button(key) {
    const b = document.createElement('button');
    b.type = 'button';
    b.className = 'help-button';
    b.dataset.help = key;
    b.textContent = '?';
    b.addEventListener('click', e => { e.preventDefault(); e.stopPropagation(); openHelp(key, b); });
    return b;
  }
  function attach(selector, key) {
    document.querySelectorAll(selector).forEach(el => {
      if (el.dataset.hasHelp) return;
      el.dataset.hasHelp = 'true';
      if (el.matches('input,select')) {
        const wrapper = el.closest('label.field,label.voice-choice');
        if (wrapper) {
          const div = document.createElement('div');
          for (const a of wrapper.attributes) div.setAttribute(a.name, a.value);
          const caption = document.createElement('label');
          el.id = el.id || 'rrca-help-field-' + key + '-' + (++fieldNumber);
          caption.htmlFor = el.id;
          caption.className = 'field-caption';
          while (wrapper.firstChild && wrapper.firstChild !== el) caption.appendChild(wrapper.firstChild);
          const heading = document.createElement('div');
          heading.className = 'field-heading';
          heading.append(caption, button(key));
          div.append(heading);
          while (wrapper.firstChild) div.appendChild(wrapper.firstChild);
          wrapper.replaceWith(div);
          return;
        }
        const label = el.closest('label');
        if (label) {
          if (label.parentElement.matches('.member-row')) {
            const controls = document.createElement('div');
            controls.className = 'role-control';
            label.replaceWith(controls);
            controls.append(label, button(key));
          } else {
            label.after(button(key));
          }
          return;
        }
      }
      if (el.matches('span,summary')) el.appendChild(button(key));
      else el.after(button(key));
    });
    refresh();
  }

  function setLanguage(value) {
    const matched = matchLanguage(value);
    if (!matched) return;
    language = matched;
    try { localStorage.setItem('rrca.uiLanguage', matched); } catch (_) { }
    refresh();
    document.dispatchEvent(new Event('rrca-language-changed'));
  }

  dialog = document.createElement('dialog');
  dialog.id = 'rrca-help-dialog';
  dialog.className = 'help-dialog';
  dialog.setAttribute('aria-labelledby', 'rrca-help-title');
  dialog.innerHTML = '<h2 id="rrca-help-title"></h2><p></p><button type="button" class="button primary"></button>';
  dialog.querySelector('button').addEventListener('click', () => {
    dialog.close();
    if (returnFocus && returnFocus.isConnected) returnFocus.focus();
  });
  dialog.addEventListener('close', () => {
    if (returnFocus && returnFocus.isConnected) returnFocus.focus();
  });
  document.body.appendChild(dialog);

  const helpKeys = Object.keys(defaultBundle.help || fallbackBundle.help || {});
  window.RRCAI18n = {
    t, pick, scan, attach, setLanguage, openDocument,
    get language() { return language; },
    get culture() { return (byCode[language] && byCode[language].culture) || 'en-GB'; },
    languages: langs,
    helpKeys
  };

  // Populate UI language selector and radioLanguage selector dynamically from languages.json.
  const optionsHtml = langs.map(l => `<option value="${l.code}">${l.displayName}</option>`).join('');
  const radioSelect = document.querySelector('[data-setting="radioLanguage"]');
  if (radioSelect) {
    const currentVal = radioSelect.value;
    const autoOpt = radioSelect.querySelector('option[value="auto"]');
    radioSelect.innerHTML = (autoOpt ? autoOpt.outerHTML : '<option value="auto">Automatisch (Windows)</option>') + optionsHtml;
    if (currentVal) radioSelect.value = currentVal;
  }

  const top = document.querySelector('.top-right');
  const wrap = document.createElement('label');
  wrap.className = 'language-choice';
  wrap.innerHTML = `<span>Oberflächensprache</span><select id="rrca-language" aria-label="Oberflächensprache">${optionsHtml}</select>`;
  top.prepend(wrap);
  wrap.querySelector('select').addEventListener('change', e => setLanguage(e.target.value));
  wrap.after(button('language'));
  const note = document.createElement('p');
  note.className = 'note language-note';
  note.textContent = 'Die Sprachwahl übersetzt die Oberfläche und Hilfen. Die Sprache des Funks stellst du unter KI & Funk ein.';
  document.querySelector('.top').after(note);

  const fields = {
    '#rrca-game': 'game', '#rrca-auto': 'game', '#rrca-ben-volume': 'memberVolume', '#rrca-mik-volume': 'memberVolume',
    '#rrca-sara-volume': 'memberVolume', '#rrca-messages-volume': 'volume', '#rrca-background-volume': 'volume',
    '[data-member]': 'roles', '[data-voice-select]': 'voices', '#rrca-spotter-mode': 'spotterMode',
    '[data-cmd=prepareVoices]': 'clips', '[data-cmd=saraPack]': 'voices',
    '#rrca-phrase-situation': 'phrases', '#rrca-phrase-variant': 'phrases', '#rrca-mik-numbers': 'numbers',
    '#rrca-mic': 'mic', '#rrca-ptt': 'mic', '#rrca-radio-effect': 'filter', '#rrca-keys summary': 'keys',
    '[data-setting=driverName]': 'name', '[data-setting=driverNickname]': 'name', '[data-setting=radioLanguage]': 'radioLanguage',
    '[data-setting=fastModel]': 'fast', '[data-setting=deepModel]': 'deep', '[data-setting=sttModel]': 'stt',
    '[data-setting=ttsModel]': 'tts', '[data-setting=reasoning]': 'reasoning', '[data-setting=callLimit]': 'limit',
    '#rrca-send-names': 'keys', '#rrca-voice-commands > strong': 'voiceCommands', '#rrca-memory': 'memory',
    '#rrca-recorder': 'recorder', '[data-setting=timeout]': 'timeout', '#rrca-send': 'question', '#m-gap-sub': 'metrics',
    '#rrca-records': 'records', '#rrca-records-clear': 'recordsClear', '#rrca-probe': 'probe'
  };
  for (const [selector, key] of Object.entries(fields)) attach(selector, key);
  scan(document.body);
})();

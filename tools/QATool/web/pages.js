// The PC report pages (WP-UX step 7, D-061; mockup boards 12, 15, 16): the Live Check report, the Code checks report and
// "What was checked". Each page is one self-contained HTML file that carries its data as JSON (QAToolLib.ps1, Write-QAPage);
// this script turns that data into the page, failures first, in QA words. Codes go under "Technical details".
(function (root) {
  'use strict';
  const W = root.QAWords, esc = W.esc;
  const P = {};

  function backLink(color) {
    return /^https?:$/.test(location.protocol) ? '<a class="tog back" href="/" style="' + (color || '') + '">‹ QA Tool</a>' : '';   // 6b: the same back button as the QA Tool pages
  }
  function banner(cls, title, sub) {
    return '<div class="banner ' + cls + '"><div class="in">' + backLink() + '<span class="h1">' + esc(title) + '</span><span class="s">' + esc(sub) + '</span></div></div>';
  }
  function tile(cls, n, label) { return '<div class="tile ' + cls + '"><b>' + esc(n) + '</b><span>' + esc(label) + '</span></div>'; }
  function warnIcon() {
    return '<svg width="20" height="20" viewBox="0 0 20 20" fill="none" stroke="#F2C14E" stroke-width="2" stroke-linecap="round" aria-hidden="true" style="flex-shrink:0;margin-top:3px"><path d="M10 3l8 14H2z"></path><path d="M10 8v4M10 15h0"></path></svg>';
  }
  function short(v) {
    v = String(v == null ? '' : v);
    return /^[0-9a-f]{8}-[0-9a-f]{4}-/i.test(v) ? v.slice(0, 8) + '…' + v.slice(-4) : (v.length > 60 ? v.slice(0, 57) + '…' : v);
  }
  // Problems only / everything: a pair of toggle buttons that hide rows marked .okrow
  function toggles(id, a, b) {
    return '<div class="row2" style="gap:8px"><button class="tog" data-tog="' + id + '" data-only="1">' + esc(a) + '</button>' +
      '<button class="tog on" data-tog="' + id + '" data-only="0">' + esc(b) + '</button></div>';
  }
  function wireToggles() {
    document.querySelectorAll('[data-tog]').forEach(btn => btn.addEventListener('click', () => {
      const id = btn.dataset.tog, only = btn.dataset.only === '1';
      document.querySelectorAll('[data-tog="' + id + '"]').forEach(x => x.classList.toggle('on', x === btn));
      document.querySelectorAll('#' + id + ' .okrow').forEach(r => { r.style.display = only ? 'none' : ''; });
    }));
  }

  // ---------------------------------------------------------------- compact Live Check (WP-UX step 9b, owner 2026-10-07)
  // One send's parameters in one line; the failed ones red with what was expected.
  // WP-TRUST T1: the proof of one send, one line per parameter: what the game sent, what was expected, ✓ or ✗
  // ("not checked" when no rule covers it, "extra" when the expected results don't list it).
  function sendCell(x) {
    const by = {}; (x.checks || []).forEach(k => { (by[k.param] = by[k.param] || []).push(k); });
    const params = x.params || {}, extra = x.unexpected || [];
    const names = Object.keys(params).concat(Object.keys(by).filter(p => !(p in params)));
    // the event's own rule, then the test case's ("0 or 1 (this test case: 0)")
    const expect = ks => { const w = o => Array.from(new Set(ks.filter(k => (k.origin === 'scenario') === o).map(k => W.ruleExpect(k.rule)))).join(' and '), a = w(false), b = w(true); return a && b ? a + ' (this test case: ' + b + ')' : a || b; };
    let cell = names.map(p => {
      const ks = by[p] || [], bad = ks.filter(k => k.verdict === 'FAIL'), sent = p in params ? 'sent ' + short(params[p]) : 'not sent';
      // a proven bug (D-074, RULES R2.2) says which one: still ✗, but not a new failure
      const known = Array.from(new Set(bad.map(k => k.known || '')));
      if (bad.length) return '<div class="c-bad"><b>✗ ' + esc(p) + '</b>: ' + esc(sent) + ' · expected ' + esc(expect(bad)) + (known.length === 1 && known[0] ? ' <span class="c-warn">known bug ' + esc(known[0]) + '</span>' : '') + '</div>';
      if (extra.indexOf(p) >= 0) return '<div class="c-warn">+ ' + esc(p) + ': ' + esc(sent) + ' · extra (not in the expected results)</div>';
      if (!ks.length) return '<div class="c-dim">· ' + esc(p) + ': ' + esc(sent) + ' · not checked</div>';
      return '<div>✓ ' + esc(p) + ': ' + esc(sent) + ' · expected ' + esc(expect(ks)) + '</div>';
    }).join('') || 'no parameters';
    if (x.verdict === 'UNEXPECTED') cell += ' <span class="c-warn">(' + (x.unexpected && x.unexpected.length ? 'not in the expected results: ' + esc(x.unexpected.join(', ')) : 'this event is not in the expected results') + ')</span>';
    if (x.note) cell += ' <span class="c-dim">(' + esc(W.noCode(x.note)) + ')</span>';
    return cell;
  }
  // WP-AUTO step 3e (D-074): the proven bug a failed send is, when every failed check of it is that bug; else ''.
  P.knownOf = function (x) {
    const bad = (x.checks || []).filter(k => k.verdict === 'FAIL'), ids = Array.from(new Set(bad.map(k => k.known || '')));
    return x.verdict === 'FAIL' && bad.length && ids.length === 1 && ids[0] ? ids[0] : '';
  };
  // Sends of the same event in one group, in the order they first came: {event, sends, fail, known, extra}.
  P.groupEvents = function (rows) {
    const by = new Map();
    rows.slice().sort((a, b) => a.t - b.t).forEach(x => {
      if (!by.has(x.event)) by.set(x.event, { event: x.event, sends: [], fail: 0, known: 0, knownIds: [], extra: 0 });
      const g = by.get(x.event); g.sends.push(x);
      const kn = P.knownOf(x);
      if (kn) { g.known++; if (g.knownIds.indexOf(kn) < 0) g.knownIds.push(kn); } else if (x.verdict === 'FAIL') g.fail++; else if (x.verdict === 'UNEXPECTED') g.extra++;
    });
    return Array.from(by.values()).sort((a, b) => (b.fail > 0) - (a.fail > 0));
  };
  // What a feature was, level by level: "locked at 1–2 · usable at 3–5" (one value: just the value).
  function valueRuns(checks, valueOf) {
    const seen = new Set(), runs = [];
    checks.slice().sort((a, b) => a.level - b.level || a.t - b.t).forEach(x => {
      const v = valueOf(x), key = x.level + '|' + v;
      if (seen.has(key)) return; seen.add(key);
      const last = runs[runs.length - 1];
      if (last && last.v === v) last.levels.push(x.level); else runs.push({ v: v, levels: [x.level] });
    });
    const vals = new Set(runs.map(r => r.v));
    return vals.size === 1 ? runs[0].v : runs.map(r => r.v + ' at ' + W.levels(r.levels)).join(' · ');
  }
  // Why a check was not passed, in a few words: the detail without timings or code hints; when the detail only says
  // "code says X, screen shows Y", what differed from the expected value.
  function unlockReason(x) {
    if (x.verdict === 'PASS') return '';
    let r = x.verdict === 'FAIL' ? '' : W.noCode(String(x.detail || '').replace(/\s*·\s*settled at [\d.]+ s/g, '')).trim();
    if (r && !/^code says .*, screen shows /.test(r)) return r;
    const parts = [];
    if (x.screen !== undefined && (x.screen || 'nothing') !== x.expected) parts.push('the screen showed ' + (x.screen || 'nothing'));
    if (x.code && x.code !== x.expected) parts.push('the game rule said ' + x.code);
    return parts.join(', ');
  }
  // Feature unlocks by kind (owner 2026-10-07): [{name, features: [{feature, checks, levels, what, results, fail, ok}]}].
  // A feature's label and tutorial sit right under it; every result of a feature is in its one row.
  P.unlockGroups = function (unl) {
    const vOrder = { FAIL: 0, PASS: 1, 'NOT SEEN': 2, SKIPPED: 3, PENDING: 4 };
    const kind = id => /\.label$/.test(id) ? 1 : /^tut\./.test(id) ? 2 : 0;
    const byFeature = new Map();
    unl.slice().sort((a, b) => a.t - b.t).forEach(x => { if (!byFeature.has(x.feature)) byFeature.set(x.feature, []); byFeature.get(x.feature).push(x); });
    const cats = new Map();
    byFeature.forEach((checks, feature) => {
      const res = new Map();
      checks.forEach(x => { const r = unlockReason(x), k = x.verdict + '|' + r; if (!res.has(k)) res.set(k, { verdict: x.verdict, reason: r, levels: [] }); res.get(k).levels.push(x.level); });
      const results = Array.from(res.values()).sort((a, b) => (vOrder[a.verdict] ?? 5) - (vOrder[b.verdict] ?? 5));
      const f = { feature: feature, checks: checks, levels: W.levels(checks.map(x => x.level)), what: valueRuns(checks, x => x.expected), results: results,
        fail: checks.some(x => x.verdict === 'FAIL'), ok: checks.every(x => x.verdict === 'PASS') };
      const g = W.featureGroup(feature);
      if (!cats.has(g.key)) cats.set(g.key, { name: g.name, order: g.order, features: [] });
      cats.get(g.key).features.push(f);
    });
    const list = Array.from(cats.values()).sort((a, b) => a.order - b.order || a.name.localeCompare(b.name));
    list.forEach(c => c.features.sort((a, b) => W.featureBase(a.feature).localeCompare(W.featureBase(b.feature)) || kind(a.feature) - kind(b.feature)));
    return list;
  };
  // "Passed" when every check passed; else one line per result: "Not checked this time at 3–5: the screen showed hidden".
  function unlockResult(f) {
    if (f.ok) return '<span class="b-ok">Passed</span>';
    return f.results.map(r => '<div class="' + (r.verdict === 'FAIL' ? 'b-bad' : r.verdict === 'PASS' ? 'b-ok' : 'c-dim') + '">' + esc((r.verdict === 'PASS' ? 'Passed' : W.verdict(r.verdict)) + ' at ' + W.levels(r.levels) + (r.reason ? ': ' + r.reason : '')) + '</div>').join('');
  }
  // Step 4b-e: the Game rules table of a Live Check: what happened, the rule, the readings (a wrong one in red).
  function rulesSection(grs) {
    const asked = (x, k) => (x.asked || []).indexOf(k) >= 0;
    const val = (x, k, v) => !asked(x, k) ? '<span class="c-dim">not asked</span>' : v == null ? '<span class="c-dim">none</span>' : (x.expected != null && v !== x.expected ? '<b class="c-bad">' + esc(v) + '</b>' : esc(v));
    if (!grs.length) return '<span class="h2">Game rules</span><div class="log"><span>No game rule was judged: nothing your rules name happened during this check.</span></div>';
    return '<span class="h2">Game rules (' + W.plural(grs.length, 'check') + ')</span><div class="tbox"><table style="min-width:760px"><thead><tr><th style="width:80px">When</th><th>What happened</th><th>Rule</th><th>Before</th><th>On screen</th><th>Save</th><th>Stored</th><th>Event</th><th style="width:110px">Result</th></tr></thead><tbody>' +
      grs.map(x => '<tr class="' + (x.verdict === 'FAIL' ? 'bad' : '') + '"><td>' + esc(W.clock(x.t)) + '</td><td><b>' + esc(x.name) + '</b><br>' + esc(x.when) + '</td><td>' + esc(x.rule) + ': ' + esc(x.change) + '<br><span class="c-dim">' + esc(x.expectedText || '') + '</span></td><td>' + esc(x.before == null ? '?' : x.before) + '</td><td>' +
        val(x, 'screen', x.screen) + (x.screenHow ? '<br><span class="c-dim">' + esc(x.screenHow) + '</span>' : '') + '</td><td>' + val(x, 'save', x.save) + '</td><td>' + val(x, 'stored', x.stored) + '</td><td>' + val(x, 'event', x.event) + '</td><td class="' + (x.verdict === 'PASS' ? 'b-ok' : x.verdict === 'FAIL' ? 'b-bad' : 'c-dim') + '">' + esc(W.verdict(x.verdict)) +
        (x.verdict !== 'PASS' ? '<br><span class="c-dim">' + esc(String(x.says || '').replace(/^[^:]*: /, '')) + '</span>' : '') + '</td></tr>').join('') + '</tbody></table></div>';
  }
  // The Feature unlocks table (Live Check and automatic tests): one row per feature by kind, every check folded under it.
  function unlockSection(unl) {
    const h = [];
    h.push('<div class="h2row"><span class="h2">Feature unlocks (' + W.plural(unl.length, 'check') + ')</span>' + toggles('unl', 'Problems only', 'All features') + '</div>');
    h.push('<div class="tbox"><table id="unl" style="min-width:680px"><thead><tr><th style="width:210px">Feature</th><th style="width:90px">Levels</th><th>What it was</th><th style="width:300px">Result</th></tr></thead><tbody>');
    P.unlockGroups(unl).forEach(c => {
      const allOk = c.features.every(f => f.ok);
      h.push('<tr class="grp' + (allOk ? ' okrow' : '') + '"><td colspan="4">' + esc(c.name) + (allOk ? ' <span class="b-ok" style="font-weight:600;text-transform:none;letter-spacing:0">· all passed</span>' : '') + '</td></tr>');
      c.features.forEach(f => h.push('<tr class="' + (f.fail ? 'bad' : f.ok ? 'okrow' : '') + '"><td style="font-weight:700;padding-left:26px">' + esc(W.feature(f.feature)) + '</td><td>' + esc(f.levels) + '</td><td>' + esc(f.what) + '</td><td>' + unlockResult(f) + '</td></tr>'));
    });
    h.push('</tbody></table></div>');
    // the pictures, by feature (the evidence of what the screen showed; none for checks judged on the game rule)
    // each picture once, under its feature (a lock label's or a tutorial's picture is the feature's own)
    const pics = [], seen = new Set(), byBase = new Map();
    unl.slice().sort((a, b) => a.t - b.t).forEach(x => {
      if (!x.screenshot || seen.has(x.screenshot)) return;
      seen.add(x.screenshot);
      const base = W.featureBase(x.feature);
      if (!byBase.has(base)) { byBase.set(base, { feature: base, shots: [] }); pics.push(byBase.get(base)); }
      byBase.get(base).shots.push(x.feature === base ? x : Object.assign({}, x, { expected: (unl.find(y => y.screenshot === x.screenshot && y.feature === base) || x).expected }));
    });
    if (pics.length) {
      const caption = x => 'Level ' + x.level + ': ' + (/_after_tutorial\.png$/.test(x.screenshot) ? x.expected + ', after the tutorial' : /_tutorial\.png$/.test(x.screenshot) ? 'the tutorial shows' : x.expected);
      h.push('<details class="tech" open><summary>Pictures (' + pics.reduce((n, p) => n + p.shots.length, 0) + ')</summary>' + pics.map(p => '<div style="margin:10px 0"><b>' + esc(W.feature(p.feature)) + '</b><div class="row2" style="gap:12px;flex-wrap:wrap;margin-top:6px">' +
        p.shots.map(x => '<a href="' + esc(x.screenshot) + '" target="_blank" style="text-align:center;font-size:13px"><img src="' + esc(x.screenshot) + '" style="height:260px;border:1px solid #445;border-radius:6px;display:block"><span>' + esc(caption(x)) + '</span></a>').join('') + '</div></div>').join('') + '</details>');
    }
    // every single check, folded (nothing removed)
    h.push('<details class="tech"><summary>Show every check (' + unl.length + ')</summary><div class="tbox" style="margin-top:8px"><table style="min-width:760px"><thead><tr><th>Feature</th><th>Level</th><th>Expected</th><th>Game rule</th><th>On screen</th><th>Result</th></tr></thead><tbody>' +
      unl.slice().sort((a, b) => a.t - b.t).map(x => '<tr class="' + (x.verdict === 'FAIL' ? 'bad' : '') + '"><td>' + esc(W.feature(x.feature)) + '</td><td>' + esc(x.level) + '</td><td>' + esc(x.expected) + '</td><td>' + esc(x.code || '') + '</td><td>' + esc(x.screen || 'not shown') +
        '</td><td>' + esc(x.verdict === 'PASS' ? 'Passed' : W.verdict(x.verdict) + (x.detail ? ': ' + W.noCode(x.detail) : '')) + '</td></tr>').join('') + '</tbody></table></div></details>');
    return h.join('');
  }

  // The Tracking events table (Live Check and automatic tests): one row per event name, each send folded under it.
  // whenOf(x): what to show for a send's time; the Live Check shows the session clock, an automatic run the test.
  function trackingSection(rows, none, whenOf, whenHead) {
    const h = [], at = whenOf || (x => W.clock(x.t));
    h.push('<div class="h2row"><span class="h2">Tracking events (' + rows.length + ' sent)</span>' + toggles('trk', 'Problems only', 'All events') + '</div>');
    if (!rows.length) { h.push('<div class="say grey"><span>' + esc(none) + '</span></div>'); return h.join(''); }
    h.push('<div class="tbox"><table id="trk" style="min-width:680px"><thead><tr><th style="width:190px">Event</th><th style="width:90px">Sent</th><th>' + esc(whenHead || 'When and what') + '</th><th style="width:130px">Result</th></tr></thead><tbody>');
    P.groupEvents(rows).forEach(g => {
      const bad = g.fail > 0, extra = g.extra > 0;
      const when = g.sends.map(at), whenText = when.length > 6 ? when.slice(0, 5).join(', ') + ' … ' + when[when.length - 1] : when.join(', ');
      const lines = g.sends.map(x => '<div style="margin:6px 0"><b' + (x.verdict === 'FAIL' ? ' class="c-bad"' : '') + '>' + esc(at(x)) + (x.step ? ' · step ' + esc(x.step) : '') + '</b><div style="padding-left:14px">' + sendCell(x) + '</div></div>').join('');
      const known = g.known > 0 ? W.plural(g.known, 'time') + ' a known bug (' + g.knownIds.join(', ') + ', not new)' : '';
      const sum = bad ? W.plural(g.fail, 'time') + ' wrong (see Problems above)' + (known ? ', ' + known : '') + ' · open to see what was sent and expected' : known ? known + ' · open to see what was sent and expected' : extra ? 'not in the expected results' : 'every parameter as expected · open to see what was sent and expected';
      const res = bad ? (g.fail === g.sends.length ? 'Failed' : g.fail + ' of ' + g.sends.length + ' failed') : known ? 'Known bug' : extra ? W.verdict('UNEXPECTED') : 'Passed';
      h.push('<tr class="' + (bad ? 'bad' : 'okrow') + '"><td style="font-weight:700">' + esc(g.event) + '</td><td>' + (g.sends.length > 1 ? g.sends.length + ' times' : 'once') + '</td><td>' + esc(whenText) +
        '<details><summary class="' + (bad ? 'c-bad' : extra || known ? 'c-warn' : 'c-dim') + '" style="cursor:pointer">' + esc(sum) + '</summary>' + lines + '</details></td><td class="' + (bad ? 'b-bad' : extra || known ? 'c-warn' : 'b-ok') + '">' + esc(res) + '</td></tr>');
    });
    h.push('</tbody></table></div>');
    return h.join('');
  }

  // A test case's steps as an automatic run played them: "1. start a level · game_start ✓", never-sent events in red.
  function caseSteps(c, rows) {
    const never = [];
    (c.notSeen || []).forEach(n => {
      const m = /^step (\S+) \((.*?)\): (?!no )([A-Za-z0-9_]+)/.exec(n.what || '');
      if (m && !never.some(x => x.step === m[1] && x.ev === m[3])) never.push({ step: m[1], ev: m[3] });
    });
    const lines = (c.steps || []).map(s => {
      // the step's sends (WP-AUTO step 3e): a new failure is ✗, a proven bug says which one
      const sends = (rows || []).filter(x => x.test === c.test && x.step === s.step && x.verdict === 'FAIL');
      const knownIds = Array.from(new Set(sends.map(P.knownOf)));
      const failed = (s.checks || []).some(k => k.verdict === 'FAIL') || never.some(n => n.step === s.step) || knownIds.some(k => !k);
      const known = !failed && knownIds.length ? ' · known bug ' + knownIds.join(', ') : '';
      const evs = Object.keys(s.events || {});
      return '<span class="' + (failed ? 'c-bad' : known ? 'c-warn' : '') + '">' + esc(s.step + '. ' + W.stepShort(s.action)) + (evs.length ? ' · ' + esc(evs.join(', ')) + ' sent' : '') + (failed ? ' ✗' : s.status === 'done' ? ' ✓' : '') + esc(known) + '</span>';
    });
    never.forEach(n => lines.push('<span class="c-bad">Step ' + esc(n.step) + ': ' + esc(n.ev) + ' was never sent</span>'));
    return '<div style="margin:10px 0"><b>' + esc(c.title || c.id) + '</b> <span class="' + (c.result === 'PASS' ? 'b-ok' : W.verdictClass(c.result) === 'bad' ? 'b-bad' : 'c-dim') + '">' + esc(W.verdict(c.result)) + '</span>' +
      '<div class="log" style="margin-top:6px">' + lines.join('') + '</div></div>';
  }

  // "Not checked this time" in plain words: events never sent on one line, unlocks as what to play.
  P.notSeenLines = function (list, unl) {
    const events = [], out = [], judged = new Set((unl || []).map(x => x.feature));
    (list || []).forEach(n => {
      const l = W.notSeenLine(n.what);
      if (l.event) events.push(l.event);
      else if (l.feature && judged.has(l.feature)) out.push(W.feature(l.feature) + ': only skipped this time (see Feature unlocks)');
      else out.push(l.text);
    });
    if (events.length) out.unshift((events.length === 1 ? 'Event not sent: ' : 'Events not sent: ') + events.join(', '));
    return out;
  };

  // ---------------------------------------------------------------- 6a (owner 2026-10-23): problem cards
  // One card per problem: {kind: 'new'|'known'|'tool', title, when, what, rows: [{label, expected, seen, ok}], note,
  // verdict, next, pics, source, tech, times}. Every report builds its cards from its own data with the makers below.
  const absentV = v => v == null || v === '(absent)' || v === '';
  const seenWord = v => absentV(v) ? 'not sent' : short(v);
  // "when level_abandoned = 1 then =-1" in a rule's source: the reason the expected value applies
  function becauseOf(sources) {
    for (const s of sources) { const m = /when (\S+) = (\S+) then /.exec(s || ''); if (m) return ' (because ' + m[1] + ' is ' + m[2] + ')'; }
    return '';
  }
  // A send with wrong values. ctx: {when, what} in words. Two checks of the same value (the event's rule and the test
  // case's) are one row.
  P.cardFromSend = function (x, ctx) {
    const bad = (x.checks || []).filter(k => k.verdict === 'FAIL'), by = new Map();
    bad.forEach(k => { if (!by.has(k.param)) by.set(k.param, []); by.get(k.param).push(k); });
    const rows = Array.from(by.entries()).map(([p, ks]) => ({ label: p, expected: W.ruleExpect(ks[0].rule) + becauseOf(ks.map(k => k.source)), seen: seenWord(ks[0].actual), ok: false }));
    const good = new Set((x.checks || []).filter(k => k.verdict === 'PASS' && !by.has(k.param)).map(k => k.param)).size;
    const one = rows.length === 1 ? rows[0] : null;
    const title = one ? (one.seen === 'not sent' ? x.event + ' was sent without ' + one.label : x.event + ' sent the wrong ' + one.label) : x.event + ' was sent with ' + rows.length + ' wrong values';
    const known = P.knownOf(x);
    return { kind: known ? 'known' : 'new', known: known, title: title, when: ctx.when, what: ctx.what, rows: rows, note: good ? 'The other ' + W.plural(good, 'value') + ' of this ' + x.event + ' were as expected.' : '',
      source: Array.from(new Set(bad.map(k => k.source).filter(Boolean))), tech: x.event + ' ' + JSON.stringify(x.params || {}) };
  };
  // A game rule that did not hold: the readings that were asked, each against the value the rule gives.
  P.cardFromRule = function (x, ctx) {
    const asked = x.asked || [], names = { screen: 'On screen', save: 'In the save', stored: 'Stored copy', event: 'In the event' };
    const rows = [];
    ['screen', 'save', 'stored', 'event'].filter(k => asked.indexOf(k) >= 0).forEach(k => rows.push({ label: names[k], expected: String(x.expected), seen: x[k] == null ? 'not read' : String(x[k]), ok: x[k] != null && x[k] === x.expected }));
    const wrong = rows.find(r => r.ok === false);
    const title = W.cap(x.when) + ': ' + x.name + ' should be ' + x.expected + (wrong ? ', but ' + (wrong.label === 'On screen' ? 'the screen shows ' : wrong.label.toLowerCase().replace(/^in the /, 'the ') + ' has ') + wrong.seen : '');
    return { kind: x.known ? 'known' : 'new', known: x.known || '', title: title, when: ctx.when, what: W.cap(x.when), rule: x.rule + ': ' + x.name + ' ' + x.change + ' when ' + x.when + (x.expectedText ? ', so ' + x.expectedText : ''), rows: rows,
      pics: x.screenshot ? [x.screenshot] : [], source: [x.row ? x.row.replace('!', ' row ').replace(/ row [A-Z]+/, ' row ') : ''].filter(Boolean), tech: x.screenHow ? 'read on screen from ' + x.screenHow : '' };
  };
  // A feature unlock check that failed: what was expected, what the game's own rule says, what the screen showed.
  P.cardFromUnlock = function (x, ctx) {
    const rows = [{ label: 'On screen', expected: x.expected, seen: x.screen || 'nothing', ok: (x.screen || 'nothing') === x.expected }];
    if (x.code) rows.push({ label: 'The game’s own rule', expected: x.expected, seen: x.code, ok: x.code === x.expected });
    return { kind: 'new', title: W.feature(x.feature) + ' at level ' + x.level + ' should be ' + x.expected + ', but is ' + (x.screen || 'not shown'), when: ctx.when, what: ctx.what || 'Level ' + x.level + ' was open', rows: rows,
      pics: x.screenshot ? [x.screenshot] : [], source: [x.source, x.row].filter(Boolean), tech: [x.codeHow, x.screenHow].filter(Boolean).join(' · ') };
  };
  // A problem with no expected/seen data (a test that stopped, a level that did not open): the test's own words.
  P.cardFromText = function (title, text, ctx, kind) {
    return { kind: kind || 'new', title: title, when: ctx.when, what: ctx.what, rows: [], note: W.noCode(text || ''), tech: text || '' };
  };
  // The same problem again (same title and readings) folds into one card that lists every place it happened.
  P.foldCards = function (cards) {
    const out = [], by = new Map();
    cards.forEach(c => {
      const key = c.kind + '|' + c.title + '|' + c.rows.map(r => r.label + r.expected + r.seen).join('|');
      const at = { what: c.what || '', when: c.when || '' };
      if (by.has(key)) { const o = by.get(key); o.at.push(at); (c.pics || []).forEach(p => o.pics.indexOf(p) < 0 && o.pics.push(p)); return; }
      const o = Object.assign({}, c, { at: [at], pics: (c.pics || []).slice() }); by.set(key, o); out.push(o);
    });
    return out;
  };
  // "Leave the app mid-level, step 2 at 0:20"; several places one per line, the same place once with all its times
  function happened(c) {
    const at = c.at || [{ what: c.what || '', when: c.when || '' }], by = new Map();
    at.forEach(a => { if (!by.has(a.what)) by.set(a.what, []); if (a.when) by.get(a.what).push(a.when); });
    const lines = Array.from(by.entries()).map(([w, ts]) => (w || 'While you played') + (ts.length ? ' at ' + ts.join(', ') : ''));
    return (at.length > 1 ? 'Happened ' + at.length + ' times:\n' : '') + lines.join('\n');
  }
  const VERDICT = {
    new: ['New problem', 'bad', 'Looks like a game bug: the game did not do what your expected results say.', 'Play it once by hand to confirm, then report it with this card. If the game is right, fix the expected result instead.'],
    known: ['Known bug', 'known', '', 'Nothing to do now: it is already reported. It stays listed here until it is fixed.'],
    tool: ['Tool problem', 'grey', 'The test could not finish, so the game was not judged here.', 'Run it again. If it happens again, tell the QA owner.']
  };
  P.renderCard = function (c) {
    const v = VERDICT[c.kind] || VERDICT.new;
    const verdict = c.kind === 'known' ? 'Known bug ' + (c.known || '') + ': already reported, not new.' : v[2];
    const h = ['<div class="pcard ' + (c.kind === 'known' ? 'known' : c.kind === 'tool' ? 'tool' : '') + '"><div class="ptop"><span class="badge ' + v[1] + '">' + esc(c.kind === 'known' && c.known ? 'Known bug ' + c.known : v[0]) + '</span><span class="pt">' + esc(c.title) + '</span></div>'];
    h.push('<div class="pgrid"><span class="k">What happened</span><span style="white-space:pre-line">' + esc(happened(c)) + '</span>' + (c.rule ? '<span class="k">The rule</span><span>' + esc(c.rule) + '</span>' : '') + '</div>');
    if (c.rows.length) {
      const hasExp = c.rows.some(r => r.expected);
      h.push('<table class="pev"><thead><tr><th class="l"></th>' + (hasExp ? '<th>Expected</th>' : '') + '<th>Seen</th><th class="m"></th></tr></thead><tbody>' +
        c.rows.map(r => '<tr class="' + (r.ok === false ? 'no' : r.ok ? 'yes' : '') + '"><td>' + esc(r.label) + '</td>' + (hasExp ? '<td>' + esc(r.expected) + '</td>' : '') + '<td>' + esc(r.seen) + '</td><td class="m">' + (r.ok === false ? '✗' : r.ok ? '✓' : '') + '</td></tr>').join('') + '</tbody></table>');
    }
    const g2 = [];
    if (c.note) g2.push(['Also', c.note]);
    g2.push(['Verdict', c.verdict || verdict], ['Next step', c.next || v[3]]);
    h.push('<div class="pgrid">' + g2.map(r => '<span class="k">' + esc(r[0]) + '</span><span>' + esc(r[1]) + '</span>').join('') +
      ((c.pics || []).length ? '<span class="k">Evidence</span><span>' + c.pics.map((p, i) => '<a href="' + esc(p) + '" target="_blank">See the screen' + (c.pics.length > 1 ? ' ' + (i + 1) : '') + '</a>').join(' · ') + '</span>' : '') + '</div>');
    const more = [];
    if ((c.source || []).length) more.push('<details class="pmore"><summary>Where this rule comes from</summary><div>' + c.source.map(s => esc(W.noCode(s) || s)).join('<br>') + '</div></details>');
    if (c.tech) more.push('<details class="pmore"><summary>Technical details</summary><div>' + esc(c.tech) + '</div></details>');
    h.push(more.join(''));
    h.push('</div>');
    return h.join('');
  };
  P.cardsSection = function (title, cards, cap) {
    if (!cards.length) return '';
    return '<span class="h2">' + esc(title) + ' (' + cards.length + ')</span><div class="pcards">' + cards.map(P.renderCard).join('') + '</div>' + (cap ? '<span class="cap">' + esc(cap) + '</span>' : '');
  };

  // ================================================================ Live Check (REPORT_FORMATS section 10; board 12)
  P.livecheck = function (d) {
    const r = d.report || {}, run = r.run || {}, m = r.module || {}, c = r.counts || {}, env = r.environment || {};
    const app = env.app || {}, dev = env.device || {}, svc = env.services || {};
    const sc = m.scenario || null, caseName = sc ? (sc.title || (d.meta && d.meta.caseTitle) || sc.id) : 'Free play';
    const rows = (m.tracking || []).filter(x => !x.planted);
    const unl = (m.unlocks || []).filter(x => !x.planted);
    const result = String(run.result || '').toUpperCase();
    const unfinished = result === 'INCOMPLETE' || result === 'RUNNING' || result === 'ABORTED' || !run.endedUtc;
    const fails = +c.fail || 0;
    const nothing = !unfinished && fails === 0 && !(+c.pass);   // judged nothing: not "passed" (step 10 note, fixed in step 4)
    const title = unfinished ? 'Live Check: not finished' : fails > 0 ? 'Live Check: ' + W.plural(fails, 'problem') : nothing ? 'Live Check: nothing checked' : 'Live Check: passed';
    const cls = fails > 0 ? 'bad' : unfinished || nothing ? 'grey' : 'ok';
    const sub = [caseName, W.when(run.startedUtc || run.runId, true), run.durationSec != null ? W.duration(run.durationSec) : '',
      (d.meta && d.meta.game ? d.meta.game : 'the game') + ' ' + (app.versionName || '') + (d.meta && d.meta.phone ? ' on ' + d.meta.phone : '')].filter(Boolean).join(' · ');
    const h = [];
    h.push(banner(cls, title, sub));
    h.push('<div class="wrap">');
    const u = c.unlocks || {};
    const gr = c.rules || {};   // step 4b-e: game rules have their own tile too
    // step 10 note (fixed in step 4): the unlock checks have their own tile, so "checks passed" counts the tracking checks
    // only, as the phone's report does (c.pass includes the unlock passes)
    // 6a (owner 2026-10-23): every tile says what it counts, so the numbers agree ("0 checks passed" beside "31 / 37" did not)
    const judgedSends = rows.filter(x => x.verdict === 'PASS' || x.verdict === 'FAIL');
    h.push('<div class="tiles">' + tile(fails ? 'bad' : 'ok', fails, fails === 1 ? 'problem' : 'problems') +
      (judgedSends.length ? tile(judgedSends.some(x => x.verdict === 'FAIL') ? 'bad' : '', judgedSends.filter(x => x.verdict === 'PASS').length + ' / ' + judgedSends.length, 'tracking events as expected') : '') +
      tile('', c.notSeen || 0, 'not checked this time') +
      (u.checks ? tile('', (u.pass || 0) + ' / ' + u.checks, 'feature unlocks passed' + (u.skipped ? ' · ' + u.skipped + ' skipped' : '')) : '') +
      (gr.checks ? tile(gr.fail ? 'bad' : '', (gr.pass || 0) + ' / ' + gr.checks, 'game rules passed' + (gr.notSeen ? ' · ' + gr.notSeen + ' not seen' : '')) : '') + '</div>');
    // warnings
    const warns = [];
    if (m.start && m.start.needed && !m.start.setUp) warns.push('This test case needs ' + W.startState(m.start.needed) + '. This session didn’t start from one, so its problems may not be bugs.');
    if (unfinished) warns.push(result === 'RUNNING' ? 'This check was still running when the report was copied.' : 'This check was closed before Stop. Open the game again to finish it.');
    // step 4 (owner 2026-10-13): only when the ads were on (adsOn false = switched off in the Cheat Panel; older reports have none)
    if (String(svc.adMode || '').toLowerCase() === 'real' && svc.adsOn === true) warns.push('Ads were on: any ad shown was a real one (never tap it).');
    const tc = (m.toCheck && m.toCheck.count) || 0;   // WP-PICK (D-063)
    if (tc) warns.push(W.plural(tc, 'value') + ' copied from the game code still to check: open Expected results and confirm ' + (tc === 1 ? 'it' : 'them') + '.');
    if (svc.firebaseIsDev === false || (svc.adjustEnv && svc.adjustEnv !== 'sandbox')) warns.push('The test setup was not the test environment: see Technical details.');
    if (warns.length) h.push('<div class="warnbox">' + warnIcon() + '<span>' + warns.map(esc).join('<br>') + '</span></div>');
    // problems first, one card each (6a)
    const probs = [];
    const played = x => ({ when: W.clock(x.t), what: '' });
    rows.filter(x => x.verdict === 'FAIL').forEach(x => probs.push({ t: x.t, c: (x.checks || []).some(k => k.verdict === 'FAIL') ? P.cardFromSend(x, { when: W.clock(x.t), what: x.event + ' was sent while you played' }) :
      P.cardFromText(x.event + ': ' + W.noCode(x.note || 'failed'), '', played(x)) }));
    unl.filter(x => x.verdict === 'FAIL').forEach(x => probs.push({ t: x.t, c: P.cardFromUnlock(x, { when: W.clock(x.t), what: 'You were at level ' + x.level }) }));
    (m.rules || []).filter(x => x.verdict === 'FAIL' && !x.planted).forEach(x => probs.push({ t: x.t, c: P.cardFromRule(x, played(x)) }));
    probs.sort((a, b) => a.t - b.t);
    const cards = P.foldCards(probs.map(p => p.c));
    h.push(P.cardsSection('Problems', cards.filter(c => c.kind !== 'known')));
    h.push(P.cardsSection('Known bugs, not new', cards.filter(c => c.kind === 'known')));
    // tracking: one row per event name (WP-UX step 9b), each send folded under it
    // step 4b-d: with a watch list, events may have been sent but not watched
    const watchesEv = !m.watch || m.watch.some(w => w !== 'Feature unlocks' && w !== 'Saved progress' && w !== 'Game rules');
    if (watchesEv || rows.length) h.push(trackingSection(rows, m.watch ? 'No watched tracking event was sent in this session.' : 'No tracking event was sent in this session.', null));
    // feature unlocks: by kind (Boosters, Ads, ...), one row per feature with all its results (owner 2026-10-07)
    if (unl.length) h.push(unlockSection(unl));
    // not checked this time, extra
    const ns = P.notSeenLines((m.notSeen || []).concat(m.unlocksNotSeen || []), unl);
    // step 4b-d: Saved progress while playing, and what was not watched
    const rsv = (m.resume || []).filter(x => !x.planted);
    if (rsv.length) {
      const pic = p => p ? 'level ' + p.level + ', ' + W.plural(p.hearts, 'heart') + ', ' + (p.progress || '') : 'not read';
      h.push('<span class="h2">Saved progress (' + rsv.length + ')</span><div class="tbox"><table style="min-width:620px"><thead><tr><th style="width:110px">Left at</th><th style="width:110px">Result</th><th>Before leaving</th><th>After coming back</th><th>What happened</th></tr></thead><tbody>' +
        rsv.map(x => '<tr class="' + (x.verdict === 'FAIL' ? 'bad' : '') + '"><td>' + esc(W.clock(x.t)) + '</td><td class="' + (x.verdict === 'PASS' ? 'b-ok' : 'b-bad') + '">' + esc(W.verdict(x.verdict)) + '</td><td>' + esc(pic(x.before)) + '</td><td>' + esc(pic(x.after)) + '</td><td>' + esc(x.says || '') + '</td></tr>').join('') + '</tbody></table></div>');
    }
    // step 4b-e: Game rules while playing: the three readings and the rule
    const grs = (m.rules || []).filter(x => !x.planted);
    if (grs.length || (m.watch && m.watch.indexOf('Game rules') >= 0)) h.push(rulesSection(grs));
    if (m.watch) {
      const nw = m.notWatched || [];
      h.push('<span class="h2">Not watched this time</span><div class="log"><span>Watched: <b>' + esc(m.watch.join(', ')) + '</b>.</span>' +
        (nw.length ? nw.map(x => '<span>' + esc(x.event) + ' ×' + x.sends + ' <span class="c-dim">(' + esc(x.topics) + ')</span></span>').join('') + '<span class="cap">Sent while you played, but not judged: neither passed nor failed. Watch their topic next time to check them.</span>'
          : '<span class="cap">Nothing else was sent.</span>') + '</div>');
    }
    if (ns.length) h.push('<span class="h2">Not checked this time</span><div class="log">' + ns.map(t => '<span>' + esc(t) + '</span>').join('') + '<span class="cap">You didn’t play that part, so it can’t be judged. This is not a bug.</span></div>');
    const ex = m.unexpected || [];
    if (ex.length) h.push('<span class="h2">Extra (' + ex.length + ')</span><div class="log">' + ex.map(n => '<span>' + esc(n.what) + (n.count > 1 ? ' × ' + n.count : '') + '</span>').join('') + '<span class="cap">The game sent these, and the expected results don’t list them.</span></div>');
    // technical
    const failedRules = [];
    rows.forEach(x => (x.checks || []).filter(k => k.verdict === 'FAIL').forEach(k => failedRules.push(x.event + '.' + k.param + ' ' + k.rule + ' (' + (k.source || k.row || '') + ')')));
    unl.filter(x => x.verdict === 'FAIL').forEach(x => failedRules.push(x.feature + ' ' + x.checkpoint + ': code ' + (x.codeHow || '') + '; screen ' + (x.screenHow || '') + ' (' + (x.source || '') + ' ' + (x.row || '') + ')'));
    const specs = (m.specs || app.specs || []).map(s => s.name + ' ' + (s.origin || ('r' + s.revision))).join(', ');
    h.push('<details class="tech"><summary>Technical details</summary><div>' + esc([
      'session ' + (run.runId || ''), 'result ' + (run.result || ''), 'build ' + (app.versionName || '') + ' (' + (app.versionCode || '') + ')' + (app.obfuscated ? ', obfuscated' : '') + ', ' + (app.buildProfile || '') + ', commit ' + (app.gitCommit || ''),
      (dev.model || '') + (dev.emulator ? ' (emulator)' : '') + ', ' + (dev.os || ''), 'expected results: ' + specs,
      'Firebase ' + (svc.firebaseProjectId || '?') + ', Adjust ' + (svc.adjustEnv || '?') + ', IAP receipt ' + (svc.iapReceiptEnv || '?') + ', ads ' + (svc.adMode || '?'),
      m.start ? 'start state ' + m.start.needed + (m.start.setUp ? ' (set up by the tool)' : ' (not set up)') : '',
      (m.notTested || []).length ? 'not tested (in the game code, not picked, or unticked): ' + m.notTested.map(n => n.what + (n.count > 1 ? ' x' + n.count : '')).join(', ') : '',
      tc ? 'from the game code, still to check: ' + (m.toCheck.items || []).join(', ') : '',
      failedRules.length ? 'failed rules: ' + failedRules.join(' | ') : '', 'file: report.json, report.html (the phone’s own page)'
    ].filter(Boolean).join(' · ')) + '</div></details>');
    h.push('</div>');
    return h.join('');
  };

  // ================================================================ code checks (board 15)
  // ================================================================ an automatic test run (WP-AUTO step 3, SIGNATURE_INDEX section 14)
  // The phone's own report.json in plain words: what the tests were for, their results, the feature unlocks as in a Live
  // Check, and the tool's own checks (controls). Codes under Technical details.
  const SUITE_NAMES = { CONTRACT: 'Test build is safe', FLOW: 'Feature unlocks', TRK: 'Tracking events', LVL: 'Every level', REG: 'Saved progress' };
  P.autotest = function (d) {
    const r = d.report || {}, run = r.run || {}, c = r.counts || {}, m = r.module || {}, env = r.environment || {};
    const app = env.app || {}, dev = env.device || {}, svc = env.services || {};
    const tests = r.tests || [], unl = (m.unlocks || []).filter(x => !x.planted);
    const trk = (m.tracking || []).filter(x => !x.planted), cases = (m.cases || []).filter(x => x.result !== 'SKIPPED');
    const titleOf = {}; tests.forEach(t => { titleOf[t.id] = t.title; });
    const name = SUITE_NAMES[String(run.suite || '').toUpperCase()] || run.suite || 'Automatic tests';
    const result = String(run.result || '').toUpperCase();
    const unfinished = result === 'INCOMPLETE' || result === 'RUNNING' || result === 'ABORTED' || !run.endedUtc;
    const real = tests.filter(t => !t.expectedResult), controls = tests.filter(t => t.expectedResult);
    const failed = real.filter(t => ['FAIL', 'FLAKY', 'ASSIST_TIMEOUT', 'INCOMPLETE'].indexOf(t.result) >= 0), missed = controls.filter(t => !t.controlMatched);
    // problems first, one card each (6a): built from what each test recorded (sends, unlocks, levels, saved progress,
    // level cases); a test that recorded nothing comparable says why in its own words
    const knownT = real.filter(t => t.result === 'KNOWN');
    const cards = [];
    const testName = t => String(t.title || t.id || 'a test').replace(/^Test case: /, '').replace(/, as expected$/, '');
    const stepWords = (t, step) => { const s = ((t.trackingCase || {}).steps || []).find(z => String(z.step) === String(step)); return s ? 'step ' + step + ' (' + W.stepShort(s.action).toLowerCase() + ')' : 'step ' + step; };
    failed.concat(knownT).forEach(t => {
      const mine = list => (list || []).filter(x => x.test === t.id && !x.planted);
      const before = cards.length;
      mine(trk).filter(x => x.verdict === 'FAIL').forEach(x => cards.push(P.cardFromSend(x, { when: W.clock(x.t), what: testName(t) + (x.step ? ', ' + stepWords(t, x.step) : '') })));
      // unlock checks carry no test id: a Feature unlocks test (FLOW-UNLOCK-<feature>) owns its feature's checks
      const flowF = /^FLOW-UNLOCK-(.+)$/.exec(t.id || '');
      const myUnl = mine(unl).length ? mine(unl) : flowF ? unl.filter(x => W.featureBase(x.feature) === flowF[1]) : [];
      myUnl.filter(x => x.verdict === 'FAIL').forEach(x => cards.push(P.cardFromUnlock(x, { when: W.clock(x.t), what: testName(t) + ', level ' + x.level })));
      mine(m.levels).filter(x => W.verdictClass(x.result) === 'bad').forEach(x => cards.push(P.cardFromText('Level ' + x.level + ' did not play through', x.says, { when: W.clock(x.t), what: testName(t) })));
      mine(m.resume).filter(x => W.verdictClass(x.result) === 'bad').forEach(x => {
        // what the case expects after coming back (empty = as before leaving), each against what was read
        const e = x.expect || {}, b = x.before || {}, a = x.after || {}, rows = [];
        const want = (k, label, word) => { const v = e[k] != null ? e[k] : b[k]; if (v == null && a[k] == null) return; rows.push({ label: label, expected: word(v), seen: word(a[k]), ok: v === a[k] }); };
        want('level', 'Level', v => v == null ? 'not read' : 'level ' + v);
        want('hearts', 'Hearts', v => v == null ? 'not read' : W.plural(v, 'heart'));
        want(e.fossils != null ? 'fossils' : 'found', 'Fossils found', v => v == null ? 'not read' : String(v) + (b.total ? ' of ' + b.total : ''));
        if (!e.anyBoard && b.board != null) rows.push({ label: 'Board', expected: 'as it was left', seen: a.board === b.board ? 'as it was left' : 'different', ok: a.board === b.board });
        if (e.gameStartSent === false) rows.push({ label: 'game_start', expected: 'not sent again', seen: x.gameStarts ? 'sent ' + W.plural(x.gameStarts, 'time') : 'not sent', ok: !x.gameStarts });
        const how = x.how === 'relaunch' ? 'Closed and opened the game' : x.how === 'app' ? 'Left the app and came back' : 'Went back to Home and resumed';
        cards.push({ kind: x.result === 'KNOWN' ? 'known' : 'new', known: x.knownIssue || '', title: (w => w ? how + ': ' + w.label.replace(/^(Level|Hearts|Board)$/, s => s.toLowerCase()) + ' should be ' + w.expected + ', but ' + (w.label === 'Hearts' ? 'are ' : 'is ') + w.seen : how + ': ' + String(x.says || 'not as it was left'))(rows.find(r => r.ok === false)), when: x.t ? W.clock(x.t) : '', what: testName(t) + (x.moves ? ' (' + x.moves + ')' : ''),
          rows: rows, source: [x.expect && x.expect.source].filter(Boolean), tech: x.helper ? x.helper + ' (' + x.tier + ')' : '' });
      });
      mine(m.levelCases).filter(x => W.verdictClass(x.result) === 'bad').forEach(x => cards.push({ kind: 'new', title: (w => 'Level ' + x.level + (w ? ' (' + w.when + ', ' + w.check + '): expected ' + w.expectedWords + ', but ' + w.actual : ': level case ' + x.id + ' did not hold'))((x.checks || []).find(k => k.verdict === 'FAIL')), when: '', what: testName(t),
        rows: (x.checks || []).map(k => ({ label: k.when + ', ' + k.check, expected: k.expectedWords, seen: k.actual, ok: k.verdict === 'PASS' ? true : k.verdict === 'FAIL' ? false : null })), tech: x.says || '' }));
      ((t.trackingCase || {}).notSeen || []).forEach(n => { const mm = /^step (\S+) \((.*?)\): (?!no )([A-Za-z0-9_]+)/.exec(n.what || ''); if (mm) cards.push({ kind: 'new', title: mm[3] + ' was never sent', when: '', what: testName(t) + ', ' + stepWords(t, mm[1]),
        rows: [{ label: mm[3], expected: 'sent', seen: 'not sent', ok: false }], tech: n.what }); });
      if (cards.length === before) {
        const tool = ['ASSIST_TIMEOUT', 'INCOMPLETE', 'BLOCKED'].indexOf(t.result) >= 0;
        cards.push(P.cardFromText(testName(t) + (tool ? ' could not finish' : ' failed'), String(t.failure || W.verdict(t.result)).replace(/^known bug [^:]+: /, ''), { when: '', what: testName(t) }, t.result === 'KNOWN' ? 'known' : tool ? 'tool' : 'new'));
        if (t.result === 'KNOWN') cards[cards.length - 1].known = t.knownIssue || '';
      }
    });
    missed.forEach(t => cards.push(P.cardFromText('A self-check did not catch its planted mistake', 'The self-check "' + t.title + '" plants a mistake on purpose and must catch it; it was ' + W.verdict(t.result).toLowerCase() + '. The results of this run can’t be trusted.', { when: '', what: t.title }, 'tool')));
    const folded = P.foldCards(cards);
    const nNew = folded.filter(c => c.kind !== 'known').length;   // 6a: the banner counts the same problems the list shows
    const title = name + ': ' + (unfinished ? W.verdict(result || 'INCOMPLETE').toLowerCase() : nNew ? W.plural(nNew, 'problem') : failed.length || missed.length ? W.plural(failed.length + missed.length, 'problem') : 'passed');
    const cls = failed.length || missed.length || result === 'FAIL' ? 'bad' : unfinished ? 'grey' : 'ok';
    const h = [];
    h.push(banner(cls, title, [W.when(run.startedUtc || run.runId, true), run.durationSec != null ? W.duration(run.durationSec) : '',
      (d.meta && d.meta.game ? d.meta.game : 'the game') + ' ' + (app.versionName || '') + (d.meta && d.meta.phone ? ' on ' + d.meta.phone : '')].filter(Boolean).join(' · ')));
    h.push('<div class="wrap">');
    const u = c.unlocks || {};
    h.push('<div class="tiles">' + tile('ok', real.filter(t => t.result === 'PASS').length, 'tests passed') + tile(failed.length ? 'bad' : '', failed.length, 'failed') +
      tile('', real.filter(t => t.result === 'SKIPPED').length, 'skipped') +
      (real.some(t => t.result === 'KNOWN') ? tile('', real.filter(t => t.result === 'KNOWN').length, 'known bugs (not new)') : '') +
      (u.checks ? tile('', (u.pass || 0) + ' / ' + u.checks, 'feature unlocks passed' + (u.skipped ? ' · ' + u.skipped + ' skipped' : '')) : '') +
      (c.tracking && c.tracking.sends ? (() => { const kn = trk.filter(x => P.knownOf(x)).length, fresh = (c.tracking.fail || 0) - kn;
        return tile(fresh > 0 || c.tracking.notSent ? 'bad' : '', (c.tracking.pass || 0) + ' / ' + c.tracking.sends, 'events sent as expected' + (kn ? ' · ' + kn + ' a known bug' : '') + (c.tracking.notSent ? ' · ' + c.tracking.notSent + ' never sent' : '')); })() : '') +
      (c.levels && c.levels.levels ? tile(c.levels.failed ? 'bad' : '', (c.levels.won || 0) + ' / ' + c.levels.levels, 'levels won' + (c.levels.skipped ? ' · ' + c.levels.skipped + ' skipped' : '')) : '') +
      // step 4 (owner 2026-10-13): the self-checks show only when one did not catch its planted mistake
      (missed.length ? tile('bad', (controls.length - missed.length) + ' / ' + controls.length, 'self-checks: planted mistakes caught') : '') + '</div>');
    const warns = [];
    if (run.abortReason) warns.push('Stopped before the tests: ' + W.noCode(run.abortReason));
    if (unfinished && !run.abortReason) warns.push('This run did not finish (the report was copied while it ran, or the game was closed).');
    if (run.stateRestore && run.stateRestore !== 'restored') warns.push('Your game progress could not be put back: ' + run.stateRestore);
    if (tests.some(t => (t.steps || []).some(s => /^switch ads off/.test(s.action || '')))) warns.push('Ads were switched off for this run (no real ad may stop it, and nothing taps an ad). They are on again after the game restarts.');
    const tc = (m.toCheck && m.toCheck.count) || 0;   // WP-PICK (D-063), as in the Live Check
    if (tc && trk.length) warns.push(W.plural(tc, 'value') + ' in your expected results came from the game code and nobody has checked ' + (tc === 1 ? 'it' : 'them') + ' yet: open Expected results and confirm ' + (tc === 1 ? 'it' : 'them') + '.');
    if (warns.length) h.push('<div class="warnbox">' + warnIcon() + '<span>' + warns.map(esc).join('<br>') + '</span></div>');
    if (run.stateRestore === 'restored') h.push('<div class="say ok"><span>Your game progress was put back after the run.</span></div>');
    h.push(P.cardsSection('Problems', folded.filter(c => c.kind !== 'known')));
    // WP-AUTO step 3e (D-074): tests that found only a bug already proven (RULES R2.2): listed, not counted as problems
    h.push(P.cardsSection('Known bugs, not new', folded.filter(c => c.kind === 'known'), 'These failed only on a bug that is already reported (see Known bugs on the Project page). Any other problem in the same test would be listed under Problems.'));
    // WP-AUTO step 3e (D-074): each level left and come back to, before and after, and who did the step outside the app
    const rs = (m.resume || []).filter(x => !x.planted);
    if (rs.length) {
      const pic = p => p ? 'level ' + p.level + ', ' + W.plural(p.hearts, 'heart') + ', ' + (p.progress || '') : 'not read';
      h.push('<span class="h2">Saved progress (' + rs.length + ')</span><div class="tbox"><table style="min-width:620px"><thead><tr><th style="width:170px">How it was left</th><th style="width:110px">Result</th><th>Before leaving</th><th>After coming back</th><th>What happened</th></tr></thead><tbody>' +
        rs.map(x => '<tr class="' + (W.verdictClass(x.result) === 'bad' ? 'bad' : '') + '"><td style="font-weight:700">' + (x.caseId ? 'Case ' + esc(x.caseId) + '<br>' : '') + esc(x.how === 'relaunch' ? 'Closed and opened again' : x.how === 'app' ? 'Left the app and came back' : 'Back to Home') + '</td><td class="' + (x.result === 'PASS' ? 'b-ok' : W.verdictClass(x.result) === 'bad' ? 'b-bad' : 'c-dim') + '">' + esc(W.verdict(x.result)) + '</td><td>' +
          esc(pic(x.before)) + '</td><td>' + esc(pic(x.after)) + '</td><td>' + esc(W.noCode(x.says || '')) + (x.helper ? '<br><span class="c-dim">' + esc(x.helper) + ' (' + esc(x.tier) + ')</span>' : '') + '</td></tr>').join('') + '</tbody></table></div>');
    }
    if (unl.length) h.push(unlockSection(unl));
    // WP-AUTO step 3c (D-070): every send the tests judged, as in a Live Check; when = the test that sent it
    if (trk.length || cases.length) {
      // when in the run, and the test that judged the send
      const by = x => W.clock(x.t) + ' ' + String(titleOf[x.test] || x.test || 'a test').replace(/^Test case: /, '').replace(/, as expected$/, '');
      h.push(trackingSection(trk, 'No tracking event was checked in this run.', by, 'When, which test, and what'));
      if (cases.length) h.push('<span class="h2">Test cases, step by step</span>' + cases.map(x => caseSteps(x, trk)).join(''));
    }
    // WP-TRUST T2: the events you test that no test of this run made the game send, in your own words for them
    const nc = m.notChecked || [];
    if (nc.length) h.push('<span class="h2">Not checked in this run (' + nc.length + ')</span><div class="log">' +
      nc.map(n => '<span><b>' + esc(n.event) + '</b>' + (n.description ? ' · sent when: ' + esc(W.noCode(n.description)) : '') + '</span>').join('') +
      '<span class="cap">No test of this run did what makes the game send these. They are not failures: add a test case that does it, or check them in a Live Check while you play.</span></div>');
    // WP-AUTO step 3d (D-071): every level, one row each, in words (in place of the test list: one test per level)
    const lv = (m.levels || []).filter(x => !x.planted);
    if (lv.length) {
      const pics = {}; tests.forEach(t => { pics[t.id] = (t.screenshots || []).filter(s => !/_failure\.png$/.test(s)); });
      h.push('<span class="h2">Levels (' + lv.length + ')</span><div class="tbox"><table style="min-width:620px"><thead><tr><th style="width:90px">Level</th><th style="width:110px">Result</th><th>What happened</th></tr></thead><tbody>' +
        lv.map(x => '<tr class="' + (W.verdictClass(x.result) === 'bad' ? 'bad' : '') + '"><td style="font-weight:700">Level ' + esc(x.level) + '</td><td class="' + (x.result === 'PASS' ? 'b-ok' : W.verdictClass(x.result) === 'bad' ? 'b-bad' : 'c-dim') + '">' + esc(W.verdict(x.result)) + '</td><td>' +
          esc(W.noCode(x.says || '')) + (pics[x.test] || []).map(s => ' <a href="' + esc(s) + '" target="_blank">See the screen</a>').join('') + '</td></tr>').join('') + '</tbody></table></div>');
    }
    // WP-AUTO step 4b-c: the testers' Level cases, one row per fact
    const lcs = (m.levelCases || []).filter(x => !x.planted);
    if (lcs.length) {
      const cls = v => v === 'PASS' ? 'b-ok' : v === 'FAIL' ? 'b-bad' : 'c-dim';
      h.push('<span class="h2">Level cases (' + lcs.length + ')</span><div class="tbox"><table style="min-width:620px"><thead><tr><th style="width:150px">Case</th><th style="width:110px">Result</th><th>Facts</th></tr></thead><tbody>' +
        lcs.map(x => '<tr class="' + (W.verdictClass(x.result) === 'bad' ? 'bad' : '') + '"><td style="font-weight:700">' + esc(x.id) + '<br><span class="c-dim">level ' + esc(x.level) + '</span></td><td class="' + (x.result === 'PASS' ? 'b-ok' : W.verdictClass(x.result) === 'bad' ? 'b-bad' : 'c-dim') + '">' + esc(W.verdict(x.result)) + '</td><td>' +
          (x.checks || []).map(k => '<div class="' + cls(k.verdict) + '">' + esc(k.when + ', ' + k.check + ': expected ' + k.expectedWords + '; ' + k.actual) + '</div>').join('') +
          (x.result !== 'PASS' ? '<div>' + esc(W.noCode(x.says || '')) + '</div>' : '') + '</td></tr>').join('') + '</tbody></table></div>');
    }
    // every test, in its own words
    if (!lv.length) h.push('<span class="h2">Tests (' + real.length + ')</span><div class="tbox"><table style="min-width:620px"><thead><tr><th>What it checks</th><th style="width:110px">Result</th><th>What happened</th></tr></thead><tbody>' +
      real.map(t => {
        const sends = (t.tracking || []).length;
        const said = t.result === 'PASS' && sends ? W.plural(sends, 'event') + ' checked, all as expected' + (t.trackingCase ? ', every step done' : '') : t.result === 'PASS' ? ((t.unlocks || []).length ? W.plural((t.unlocks || []).filter(x => x.verdict === 'PASS').length, 'check') + ' passed' + ((t.unlocks || []).some(x => x.verdict !== 'PASS') ? ', ' + (t.unlocks || []).filter(x => x.verdict !== 'PASS').length + ' skipped (see Feature unlocks)' : '') : '') : t.result === 'KNOWN' ? 'Known bug ' + (t.knownIssue || '') + ', not new (see Known bugs above)' : W.verdictClass(t.result) === 'bad' ? 'See Problems above' : W.noCode(t.failure || '');
        // who did the step outside the app (D-074): the PC (T3) or a person (T2)
        const helped = t.helper ? '<br><span class="c-dim">' + esc(t.helper) + ' (' + esc(t.tier) + ')</span>' : '';
        return '<tr class="' + (W.verdictClass(t.result) === 'bad' ? 'bad' : '') + '"><td style="font-weight:700">' + esc(t.title) + '</td><td class="' + (t.result === 'PASS' ? 'b-ok' : W.verdictClass(t.result) === 'bad' ? 'b-bad' : 'c-dim') + '">' + esc(W.verdict(t.result)) + '</td><td>' + esc(said) + helped + '</td></tr>';
      }).join('') + '</tbody></table></div>');
    if (missed.length) h.push('<span class="h2">Self-checks: is the tool itself working?</span><div class="log">' + controls.map(t => '<span>' + (t.controlMatched ? '✓ ' : '✗ ') + esc(t.title) + ': ' +
      esc(t.controlMatched ? 'caught, as it should be' : 'NOT caught (it was ' + W.verdict(t.result).toLowerCase() + ')') + '</span>').join('') +
      '<span class="cap">Each one plants a mistake on purpose, and the tool must catch it. If one is not caught, do not trust this report. They are not counted with the tests.</span></div>');
    h.push('<details class="tech"><summary>Technical details</summary><div>' + esc([
      'run ' + (run.runId || ''), 'result ' + (run.result || ''), 'tests ' + tests.map(t => t.id + ' ' + t.result + (t.failure ? ' (' + t.failure + ')' : '')).join(' | '),
      'build ' + (app.versionName || '') + ' (' + (app.versionCode || '') + ')' + (app.obfuscated ? ', obfuscated' : '') + ', ' + (app.buildProfile || '') + ', commit ' + (app.gitCommit || ''),
      (dev.model || '') + (dev.emulator ? ' (emulator)' : '') + ', ' + (dev.os || ''), 'expected results: ' + (app.specs || []).map(s => s.name + ' ' + (s.origin || '')).join(', '),
      'Firebase ' + (svc.firebaseProjectId || '?') + ', Adjust ' + (svc.adjustEnv || '?') + ', IAP receipt ' + (svc.iapReceiptEnv || '?'),
      'tool checks: ' + (r.probes || []).map(p => p.name + ' ' + p.selfTest).join(', '),
      (r.unexpectedErrors || []).length ? 'unexpected errors: ' + r.unexpectedErrors.map(e => e.message + ' x' + e.count).join(' | ') : 'no unexpected errors',
      'files: report.json, report.html (the phone’s own page), log.txt'
    ].filter(Boolean).join(' · ')) + '</div></details>');
    h.push('</div>');
    return h.join('');
  };

  function combined(scanner, unit) {
    const vs = [scanner || '', unit || ''];
    if (vs.some(v => v === 'FAIL' || v === 'NOT FOUND')) return 'FAIL';
    const k = vs.find(v => v.startsWith('KNOWN'));
    if (k) return k;
    if (vs.some(v => v === 'PASS')) return 'PASS';
    return 'PLAY';
  }
  function resultWords(v) {
    if (v === 'FAIL') return ['Failed', 'b-bad'];
    if (v === 'PASS') return ['Passed', 'b-ok'];
    if (v.startsWith('KNOWN')) return ['Known bug ' + v.slice(6).trim(), 'c-dim'];
    if (v === 'NOTTESTED') return ['Not tested (your choice)', 'c-dim'];
    return ['Checked while playing (Live Check)', 'c-dim'];
  }
  function whatOf(row) {
    const w = String(row.what || '');
    if (row.kind === 'scenario') {
      const m = /^(\S+) step (\d+)(?: \([^)]*\))? (\w+)\.(\w+) (.+)$/.exec(w);
      if (m) return 'Test case ' + m[1] + ' · step ' + m[2] + ' · ' + m[3] + ' · ' + m[4] + ': ' + W.ruleExpect(m[5]);
    }
    if (row.spec === 'tracking_plan') return w.replace('.', ' · ');
    if (row.spec === 'unlock_flow') return W.feature(w) + ' · when it unlocks';
    if (row.spec === 'level_spec') {
      let m = /^lv(\d+)\.\.lv(\d+)$/.exec(w); if (m) return 'Levels ' + m[1] + ' to ' + m[2];
      m = /^lv(\d+) (\d+)x(\d+)$/.exec(w); if (m) return 'Level ' + m[1] + ' · board ' + m[2] + ' × ' + m[3];
      return w;
    }
    if (row.kind === 'iap.product') return 'Product ' + w;
    if (row.kind === 'iap.entry') return 'Where to buy · ' + W.screen(w.split(' ')[0]) + (w.indexOf(' ') > 0 ? ' ' + w.slice(w.indexOf(' ') + 1) : '');
    if (row.kind === 'iap.outcome') return 'After a purchase · ' + w;
    return w;
  }
  function gameCode(scan, unitMsg) {
    if (scan && scan.code) return W.noCode(scan.code).replace(/^sent by \d+ call site\(s\) in .*$/, 'sends it');
    const m = /but (?:the code says|was|.*? gives) (.+?)(?:\s*\(|\s*Expected:|$)/.exec(unitMsg || '');
    return m ? m[1] : W.noCode(unitMsg || '');
  }
  // The rows and counts of the Code checks page (also used by the QA Tool's Code checks card).
  P.codeModel = function (d) {
    const cov = d.coverage || { rows: [] }, scan = d.scan || {}, unit = d.unit || {};
    const scanBy = {}; (scan.expectations || []).forEach(e => { scanBy[e.spec + '|' + e.row] = e; });
    const unitBy = {}; (unit.rows || []).forEach(u => { const mm = /^(\w+) r\d+ (\S+)/.exec(u.expectation || ''); if (mm && !u.control) (unitBy[mm[1] + '|' + mm[2]] = unitBy[mm[1] + '|' + mm[2]] || []).push(u); });
    const rows = (cov.rows || []).map(r => {
      const s = scanBy[r.spec + '|' + r.row], us = unitBy[r.spec + '|' + r.row] || [];
      const v = r.notTested ? 'NOTTESTED' : combined(r.scanner, r.unit);   // WP-PICK: unticked, by choice
      const uBad = us.find(u => u.verdict === 'FAIL' || u.verdict === 'KNOWN');
      let expected = s ? W.plainExpected(s.expected) : '';
      if (!expected && uBad) { const mm = /expected (.+?) \(/.exec(uBad.message || ''); if (mm) expected = mm[1]; }
      return { area: W.specTitle(r.spec), what: whatOf(r) + (r.toCheck ? ' (from the game code, check by hand)' : ''), expected: expected || '—', code: v === 'NOTTESTED' ? '—' : v === 'PASS' ? (s && s.checkedAs !== 'value' ? gameCode(s, '') : 'the same') : v === 'PLAY' ? 'only known while playing' : gameCode(s, uBad && uBad.message),
        v, tech: [r.spec + ' r' + r.revision + ' ' + r.row, 'Code Scanner ' + (r.scanner || '-'), 'unit ' + (r.unit || '-'), s && s.where ? s.where.join(', ') : '', s && s.detail ? s.detail : '', uBad ? uBad.id + ': ' + uBad.message : ''].filter(Boolean).join(' · ') };
    });
    // unit cases that are not one expected result (e.g. the level files), when they fail
    const covKeys = new Set((cov.rows || []).map(r => r.spec + '|' + r.row));
    const onRow = u => { const mm = /^(\w+) r\d+ (\S+)/.exec(u.expectation || ''); return !!mm && covKeys.has(mm[1] + '|' + mm[2]); };
    (unit.rows || []).filter(u => !u.control && u.verdict === 'FAIL' && !onRow(u)).forEach(u =>
      rows.push({ area: 'Other checks', what: u.expectation || u.id, expected: '—', code: W.noCode(u.message), v: 'FAIL', tech: u.id + ' ' + u.name + ': ' + u.message }));
    const order = v => v === 'FAIL' ? 0 : v.startsWith('KNOWN') ? 1 : v === 'PLAY' ? 2 : v === 'NOTTESTED' ? 4 : 3;
    rows.sort((a, b) => order(a.v) - order(b.v));
    const n = { pass: rows.filter(r => r.v === 'PASS').length, fail: rows.filter(r => r.v === 'FAIL').length, known: rows.filter(r => r.v.startsWith('KNOWN')).length, play: rows.filter(r => r.v === 'PLAY').length,
      notTested: rows.filter(r => r.v === 'NOTTESTED').length, toCheck: (cov.rows || []).filter(r => r.toCheck).length };
    const knownIds = Array.from(new Set(rows.filter(r => r.v.startsWith('KNOWN')).map(r => r.v.slice(6).trim())));
    const controlsBad = (unit.counts && unit.counts.controls !== unit.counts.controlsMatched) || (scan.counts && scan.counts.controls !== scan.counts.controlsMatched);
    const ranOk = unit.result === 'PASS' || (!unit.result && n.fail === 0);
    return { rows, n, knownIds, controlsBad, ranOk, firstFail: rows.find(r => r.v === 'FAIL') || null };
  };
  P.codechecks = function (d) {
    const scan = d.scan || {}, unit = d.unit || {};
    const { rows, n, knownIds, controlsBad, ranOk } = P.codeModel(d);
    const title = n.fail > 0 ? 'Code checks: ' + W.plural(n.fail, 'problem') : !ranOk ? 'Code checks: failed' : 'Code checks: no new problems';
    const h = [];
    h.push(banner(n.fail > 0 || !ranOk ? 'bad' : 'ok', title, [W.when(d.when, true), unit.durationSec ? W.duration(unit.durationSec) : '', (d.game || '') + ' · checked before any build, against the expected results on this PC'].filter(Boolean).join(' · ')));
    h.push('<div class="wrap">');
    h.push('<div class="tiles">' + tile('ok', n.pass, 'checks passed') + tile(n.fail ? 'bad' : '', n.fail, 'failed') +
      tile('', n.known, 'known bugs, not new' + (knownIds.length ? ' (' + knownIds.join(', ') + ')' : '')) + tile('', n.play, 'can only be checked while playing') + '</div>');
    const lines = [];
    if (d.sync) lines.push([d.sync.ok ? 'done' : 'fail', d.sync.ok ? 'Expected results: in step' : 'Expected results: out of step (tap Sync in the QA Tool)']);
    if (controlsBad) lines.push(['fail', 'Tool check: NOT OK (see Technical details)']);   // shown only when not OK (step 4)
    const seeds = unit.seeds || scan.seeds || [];
    if (seeds.length && seeds[0] !== 'none') lines.push(['warn', 'Your seeded change is in the game files: ' + seeds.map(s => String(s).split(/[\\/]/).pop()).join(', ')]);
    if (!ranOk && n.fail === 0) lines.push(['fail', 'The checks did not finish normally: see Technical details.']);
    if (n.toCheck) lines.push(['warn', W.plural(n.toCheck, 'value') + ' from the game code still to check (copied from the code: a bug in them passes until a QA checks them)']);
    if (n.notTested) lines.push(['done', W.plural(n.notTested, 'expected result') + ' not tested, by your choice (unticked events)']);
    h.push('<div class="log" style="flex-direction:row;flex-wrap:wrap;gap:10px 28px">' + lines.map(l => '<div class="step"><span class="dot ' + (l[0] === 'warn' ? '' : l[0]) + '" style="' + (l[0] === 'warn' ? 'background:var(--warndot)' : '') + '"></span><span>' + esc(l[1]) + '</span></div>').join('') +
      (/^https?:$/.test(location.protocol) && d.coverageLink ? '<a href="' + esc(d.coverageLink) + '">What was checked, by which tool</a>' : '') + '</div>');
    // 6a: each new problem as a card (what, expected, what the game code gives); the full list stays below
    // the value the code gives, without where it was found ('Manager.ShowUI: "out of lives" — paths from ...' -> out of lives)
    const codeValue = s => { s = String(s || ''); const q = /"([^"]*)"/.exec(s); return q ? q[1] : s.split(' — ')[0]; };
    // a summary check ("every row of ...") fails because of the rows above it: no card of its own when they have one
    const failRows = rows.filter(r => r.v === 'FAIL'), realRows = failRows.filter(r => !(r.area === 'Other checks' && /^every row of /.test(r.what)));
    h.push(P.cardsSection('Problems', (realRows.length ? realRows : failRows).map(r => ({ kind: 'new', when: '', what: r.area + ', checked in the game code before any build',
      title: r.area === 'Other checks' ? 'A check of the expected results failed: ' + r.what : r.what.replace(/: [^:]*$/, '') + ': the game code gives ' + codeValue(r.code) + ', expected ' + r.expected,
      rows: [{ label: 'Game code', expected: r.expected, seen: r.area === 'Other checks' ? short(r.code) : codeValue(r.code), ok: false }], source: [], tech: r.tech,
      verdict: 'The game code gives a different value from your expected result.', next: 'Ask a developer to look at it, or fix the expected result if the code is right.' }))));
    h.push('<div class="h2row"><span class="h2">Checks (' + rows.length + ')</span>' + toggles('cc', 'Problems only', 'Problems first') + '</div>');
    h.push('<div class="tbox"><table id="cc" style="min-width:900px"><thead><tr><th style="width:150px">Area</th><th>What</th><th>Expected</th><th>Game code</th><th style="width:180px">Result</th></tr></thead><tbody>');
    rows.forEach(r => {
      const [word, cls] = resultWords(r.v);
      h.push('<tr class="' + (r.v === 'FAIL' ? 'bad' : r.v === 'PASS' ? 'okrow' : '') + '" title="' + esc(r.tech) + '"><td>' + esc(r.area) + '</td><td style="font-weight:700">' + esc(r.what) + '</td><td>' + esc(r.expected) +
        '</td><td' + (r.v === 'FAIL' ? ' class="b-bad"' : r.v === 'PLAY' ? ' class="c-dim"' : '') + '>' + esc(r.code) + '</td><td class="' + cls + '">' + esc(word) + '</td></tr>');
    });
    h.push('</tbody></table></div>');
    const c = unit.counts || {}, sc = scan.counts || {};
    h.push('<details class="tech"><summary>Technical details</summary><div>' + esc([
      'run ' + (d.folder || ''), 'commit ' + (unit.commit || scan.commit || ''), 'Unity ' + (unit.unity || scan.unity || ''),
      unit.counts ? 'unit tests ' + c.passed + ' pass, ' + c.failed + ' fail, ' + c.known + ' known, ' + c.skipped + ' skipped, controls ' + c.controlsMatched + '/' + c.controls : 'unit tests: see unit_report.md',
      scan.counts ? 'Code Scanner ' + sc.pass + ' pass, ' + sc.fail + ' fail, ' + sc.notFound + ' not found (' + sc.known + ' known), controls ' + sc.controlsMatched + '/' + sc.controls : '',
      d.sync ? d.sync.summary : '', 'hover a row for its spec row, verdicts and file:line', 'files: unit_report.md, scan/scan_report.html, coverage.md, nunit.xml, unity.log'
    ].filter(Boolean).join(' · ')) + '</div></details>');
    h.push('</div>');
    return h.join('');
  };

  // ================================================================ what was checked (board 16)
  function toolCell(v) {
    v = v || '';
    if (!v) return '<td class="c-dim" style="color:var(--dim)">—</td>';
    if (v === 'PASS') return '<td class="b-ok">Passed</td>';
    if (v === 'FAIL' || v === 'NOT FOUND') return '<td class="b-bad">' + esc(W.verdict(v)) + '</td>';
    if (v.startsWith('KNOWN')) return '<td class="c-dim">Known bug ' + esc(v.slice(6).trim()) + '</td>';
    if (v.startsWith('SKIPPED')) return '<td class="c-dim">Skipped</td>';
    return '<td class="c-dim">' + esc(W.verdict(v)) + '</td>';
  }
  P.coverage = function (d) {
    const cov = d.coverage || { rows: [] }, rows = (cov.rows || []).slice();
    const flagWord = f => ({ 'DISAGREE': 'Tools disagree', 'NOT JUDGED': 'Not checked by any tool', 'KNOWN vs PASS': 'Known bug not seen again', 'NOT TESTED': 'Not tested (your choice)' })[f] || f;
    const order = f => f === 'DISAGREE' ? 0 : f === 'NOT JUDGED' ? 1 : f === 'NOT TESTED' ? 4 : f ? 2 : 3;
    const tc = (cov.toCheck && cov.toCheck.count) || rows.filter(r => r.toCheck).length;   // WP-PICK (D-063)
    rows.sort((a, b) => order(a.flag) - order(b.flag));
    const vr = (cov.validatorRuns || []).map(v => typeof v === 'string' ? v : (v.runId || v.folder || '')).filter(Boolean);
    const checked = rows.filter(r => r.judgedBy > 0).length, dis = rows.filter(r => r.flag === 'DISAGREE').length, none = rows.filter(r => r.flag === 'NOT JUDGED').length;
    const h = [];
    h.push(banner('grey', 'What was checked', 'Every expected result, and what each tool said about it · code checks of ' + W.when(d.when) + ' · Live Checks: ' + (vr.length ? vr.map(v => W.when((/(\d{8}-\d{6})/.exec(v) || [])[1] || v)).join(', ') : 'none')));
    h.push('<div class="wrap">');
    h.push('<div class="tiles">' + tile('', rows.length, 'expected results') + tile('ok', checked, 'checked by at least one tool') + tile(dis ? 'warn' : '', dis, 'tools disagree') + tile(none ? 'warn' : '', none, 'not checked by any tool') + (tc ? tile('warn', tc, 'values from the game code still to check') : '') + '</div>');
    h.push('<div class="log"><span><b style="color:var(--text)">Code</b>: read the game code without running it. <b style="color:var(--text)">Unit test</b>: ran the game’s own functions. <b style="color:var(--text)">Live Check</b>: you played, the phone watched.</span>' +
      '<span><b class="c-warn">Tools disagree</b>: one tool passed it and another found a new failure. Look here first after a seeded bug.</span>' +
      (tc ? '<span><b class="c-warn">From the game code, check by hand</b>: a value copied from the game code when its event was picked. It passes until a QA checks it, so a bug in it would not show.</span>' : '') +
      (vr.length ? '' : '<span>No Live Check was included. In the QA Tool, pick the Live Checks to add under Code checks › What was checked.</span>') + '</div>');
    h.push('<div class="h2row"><span class="h2">Expected results (' + rows.length + ')</span>' + toggles('cov', 'Flags only', 'Flags first') + '</div>');
    h.push('<div class="tbox"><table id="cov" style="min-width:960px"><thead><tr><th style="width:140px">Area</th><th>Expected result</th><th style="width:130px">Code</th><th style="width:130px">Unit test</th><th style="width:170px">Live Check</th><th style="width:210px">Flag</th></tr></thead><tbody>');
    rows.forEach(r => {
      h.push('<tr class="' + (r.flag === 'DISAGREE' || r.flag === 'NOT JUDGED' ? 'warn' : 'okrow') + '" title="' + esc(r.spec + ' r' + r.revision + ' ' + r.row) + '"><td>' + esc(W.specTitle(r.spec)) + '</td><td style="font-weight:700">' + esc(whatOf(r)) + (r.toCheck ? ' <span class="c-warn">· from the game code, check by hand</span>' : '') + '</td>' +
        toolCell(r.scanner) + toolCell(r.unit) + toolCell(r.validator) + '<td>' + (r.flag ? '<span class="flag">' + esc(flagWord(r.flag)) + '</span>' : '') + '</td></tr>');
    });
    h.push('</tbody></table></div>');
    const k = cov.counts || {};
    h.push('<details class="tech"><summary>Technical details</summary><div>' + esc(['coverage of ' + (d.folder || ''), 'Live Checks ' + (vr.join(', ') || 'none'),
      'judged by the Code Scanner ' + (k.scanner ?? '?') + ', the unit tests ' + (k.unit ?? '?') + ', the Live Validator ' + (k.validator ?? '?'), 'hover a row for its spec row', 'files: coverage.json, coverage.md'].join(' · ')) + '</div></details>');
    h.push('</div>');
    return h.join('');
  };

  P.render = function () {
    const el = document.getElementById('qa-data');
    const d = JSON.parse(el.textContent);
    W.names = d.names || {};
    document.getElementById('app').innerHTML = (P[d.kind] || (() => 'Unknown page'))(d);
    wireToggles();
  };
  root.QAPages = P;
})(typeof window !== 'undefined' ? window : globalThis);

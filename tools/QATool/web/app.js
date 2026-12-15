// The QA Tool window (WP-UX step 7, D-061; mockup boards 11, 13, 14, 17, 18). Talks only to Start-QATool.ps1 on this PC.
// Every job runs the scripts in the kit tools folder; this screen shows their result in QA words (UX_AUDIT section 3).
(function () {
  'use strict';
  const W = window.QAWords, esc = W.esc;
  const S = { sel: {}, selB: {}, caseKind: 'tracking', state: null, overview: null, settings: null, setVals: {}, setRun: {}, setSets: {}, view: location.hash || '#', choices: {}, dismissed: '', sheetUrl: '', picked: null, codeData: null, codeDataFor: '', lastKey: '', startedLook: false, logFor: '', log: [], catalog: null, picks: {}, confirms: {}, evFilter: 'all', project: null, local: null, draft: {}, localSaved: '' };
  const JOB_WORD = { look: 'looking for the phone', sync: 'the sync', codechecks: 'the code checks', build: 'the test build', prove: 'the proof', sheet: 'reading the sheet', coverage: 'What was checked', pick: 'saving your picks', autotest: 'the automatic tests', storage: 'freeing space', settings: 'saving the Test settings', testcase: 'saving the test case' };

  // ---------------------------------------------------------------- server
  async function api(path, body) {
    const opt = body === undefined ? {} : { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(body || {}) };
    const r = await fetch(path, opt);
    if (r.status === 403) throw new Error('closed');
    return r.json();
  }
  async function run(job, args) {
    try {
      const r = await api('/api/job/' + job, args || {});
      if (r.error === 'busy') alert('Wait for ' + (JOB_WORD[r.running] || r.running) + ' to finish.');
      await poll();
    } catch (e) { showClosed(); }
  }
  const fileUrl = p => '/files/' + String(p || '').split(/[\\/]/).map(encodeURIComponent).join('/');
  const link = (p, text) => p ? '<a class="big plain" href="' + fileUrl(p) + '" target="_blank" rel="noopener">' + esc(text) + '</a>' : '';   // 6b: an action is a button
  const inLink = (p, text) => p ? '<a href="' + fileUrl(p) + '" target="_blank" rel="noopener">' + esc(text) + '</a>' : '';

  // ---------------------------------------------------------------- what the jobs said
  const last = name => S.state && S.state.last ? S.state.last[name] : null;
  const busy = () => S.state && S.state.busy ? S.state.current : null;
  function newest() {   // the newest of look/sync that carries spec status
    const c = [last('look'), last('sync')].filter(x => x && x.result && x.result.specs);
    c.sort((a, b) => (b.endedUtc || '').localeCompare(a.endedUtc || ''));
    return c[0] || null;
  }
  function phoneInfo() {
    const c = [last('look'), last('sync'), last('build')].filter(x => x && x.result && x.result.phone);
    c.sort((a, b) => (b.endedUtc || '').localeCompare(a.endedUtc || ''));
    return c[0] ? c[0].result.phone : null;
  }
  function placeWord(p) { return p === 'pc' ? 'this PC' : 'the ' + p; }
  function keepWord(p) { return p === 'pc' ? "Keep the PC's" : 'Keep the ' + p + "'s"; }
  function changeLine(spec) {
    const rows = spec.rows || [];
    const r = rows.find(x => !/\.(source|note|description|title)$/.test(x.key)) || rows[0];
    if (!r) return '';
    const other = r.phone !== undefined ? r.phone : r.sheet;
    return W.specKey(spec.name, r.key) + ' ' + W.specValue(r.key, r.pc) + ' → ' + W.specValue(r.key, other) + '.';
  }
  const count = n => n === 1 ? '1 change' : n + ' changes';

  // ---------------------------------------------------------------- pieces
  function stepsBox(cur) {
    const st = cur.status || {};
    const started = st.startedUtc ? new Date(st.startedUtc) : new Date();
    const secs = Math.max(0, (Date.now() - started.getTime()) / 1000), exp = st.expectSec || 60;
    const pct = Math.min(95, Math.round(secs * 100 / exp));
    let h = '<span class="sub">Running · ' + W.clock(secs) + (exp >= 60 ? ' of about ' + Math.round(exp / 60) + ' minute' + (Math.round(exp / 60) === 1 ? '' : 's') : '') + '</span>';
    h += '<div class="bar"><div style="width:' + pct + '%"></div></div>';
    (st.steps || []).forEach(s => { h += '<div class="step"><span class="dot ' + (s.state === 'done' ? 'done' : s.state === 'now' ? 'now' : s.state === 'fail' ? 'fail' : '') + '"></span><span' + (s.state === 'now' ? ' style="font-weight:700"' : s.state === 'todo' ? ' class="c-dim"' : '') + '>' + esc(s.text) + '</span></div>'; });
    return h;
  }
  function resultBox(st, okWord) {
    if (!st || !st.result) return '';
    const lines = st.result.lines || [];
    const cls = st.state === 'failed' ? 'bad' : st.state === 'blocked' ? 'warn' : st.state === 'conflict' ? 'warn' : 'ok';
    const head = st.state === 'failed' ? 'Something went wrong' : st.state === 'blocked' ? 'Could not start' : okWord || 'Done';
    return '<div class="say ' + cls + '"><b class="h">' + esc(head) + ' · ' + esc(W.time(st.endedUtc)) + '</b>' + lines.map(l => '<span>' + esc(l) + '</span>').join('') + '</div>';
  }
  function jobButton(job, label, cls, args, extra) {
    const cur = busy();
    // 6b: a waiting button keeps its own words (same size as when ready); why it waits is in its tooltip and the running card
    if (cur) return '<button class="big" disabled title="' + esc(cur.name === job ? 'Running now' : 'Waits for ' + (JOB_WORD[cur.name] || cur.name)) + '">' + esc(label) + '</button>';
    return '<button class="big ' + (cls || 'blue') + '" data-job="' + job + '"' + (args ? " data-args='" + esc(JSON.stringify(args)) + "'" : '') + (extra || '') + '>' + esc(label) + '</button>';
  }

  // ---------------------------------------------------------------- the main window (board 11)
  function header() {
    const ph = phoneInfo(), cur = busy(), g = (S.overview && S.overview.game) || {};
    let pill;
    if (cur && cur.name === 'look') pill = '<span style="width:10px;height:10px;border-radius:5px;background:var(--blue)"></span><span>Looking for the phone…</span>';
    else if (ph && ph.found) pill = '<span style="width:10px;height:10px;border-radius:5px;background:var(--okdot)"></span><span>Phone: ' + esc(ph.name) + ' · connected' + (ph.installed ? ' · ' + esc(g.title || 'the game') + ' ' + esc(ph.version) : ' · the game is not installed') + '</span>';
    else pill = '<span style="width:10px;height:10px;border-radius:5px;background:var(--dim)"></span><span>No phone found</span>';
    const ok = ph && ph.found;
    return '<div class="h2row"><div style="display:flex;flex-direction:column;gap:2px"><span style="font-size:26px;font-weight:700">QA Tool</span><span class="sub" style="color:var(--text3)">' + esc((S.overview && S.overview.place) || g.title || '') + ' · main copy of the expected results on this PC</span></div>' +
      '<div style="display:flex;align-items:center;gap:10px;flex-wrap:wrap"><div style="display:flex;align-items:center;gap:10px;padding:10px 14px;border-radius:12px;background:' + (ok ? '#13261B' : 'var(--card)') + ';border:1px solid ' + (ok ? '#1F5A36' : 'var(--line)') + '">' + pill + '</div>' +
      (cur ? '' : '<button class="tog" data-job="look">Look again</button>') + '</div></div>' +
      '<div class="navrow"><button class="big plain" data-go="#projects">Switch game</button><button class="big plain" data-go="#project">Project settings</button><button class="big plain" data-go="#reports">All reports</button><button class="big plain" data-go="#help">Help</button></div>';
  }

  function expectedCard() {
    const src = newest(), cur = busy();
    const syncLast = last('sync');
    let h = '<div class="card' + '">';
    h += '<span class="t">Expected results</span>';
    if (cur && cur.name === 'sync') return h + stepsBox(cur) + '</div>';
    if (!src) return h + '<span class="sub">' + (cur && cur.name === 'look' ? 'Comparing the copies…' : 'Not compared yet: tap Look again.') + '</span>' + jobButton('sync', 'Sync expected results', 'plain') + '</div>';
    const specs = src.result.specs || [], ph = src.result.phone || {};
    const by = st => specs.filter(s => s.state === st);
    let say, cls = 'info', emph = true;
    const two = by('two-places');
    if (two.length) { cls = 'warn'; say = ['<b class="h">' + esc(two.map(s => W.specTitle(s.name)).join(', ')) + ' changed in two places</b>', '<span>' + esc(two.map(s => 'On ' + placeWord(s.places[0]) + ' and ' + placeWord(s.places[1]) + '.').join(' ') + (showsRows() ? ' Pick which one to keep at the top of this window.' : ' Tap Sync to see the rows and choose.') + ' Nothing is overwritten until you do.') + '</span>']; }
    else if (by('sheet-error').length) { cls = 'bad'; const e = by('sheet-error')[0]; say = ['<b class="h">The sheet could not be read</b>', '<span>' + esc(W.specTitle(e.name) + ': ' + e.error) + '</span>']; }
    else if (by('phone-edits').length || by('same-edits').length) { const l = by('phone-edits').concat(by('same-edits')); say = ['<b class="h">The phone has edits not yet on the PC</b>'].concat(l.map(s => '<span>' + esc(W.specTitle(s.name) + ': ' + count((s.rows || []).length) + '. ' + changeLine(s)) + '</span>')); }
    else if (by('sheet-edits').length) { const l = by('sheet-edits'); say = ['<b class="h">The sheet has edits not yet on the PC</b>'].concat(l.map(s => '<span>' + esc(W.specTitle(s.name) + ': ' + count((s.rows || []).length) + '. ' + changeLine(s)) + '</span>')); }
    else if (by('pc-edits').length) { say = ['<b class="h">The sheet lacks this PC’s changes</b>', '<span>' + esc(by('pc-edits').map(s => W.specTitle(s.name)).join(', ')) + '. Sync writes them into the sheet.</span>']; }
    else if (by('phone-older').length) { say = ['<b class="h">The phone has an older copy</b>', '<span>' + esc(by('phone-older').map(s => W.specTitle(s.name)).join(', ')) + '. Sync sends the PC’s copy to the phone. Nothing on the phone is lost: it has no edits of its own.</span>']; }
    else if (!ph.found) { cls = 'grey'; emph = false; say = ['<b class="h">No phone found</b>', '<span>Start BlueStacks or plug in the phone, then tap Look again. The sheet and this PC were still compared: ' + (specs.every(s => s.state === 'match') ? 'they match.' : 'see below.') + '</span>']; }
    else { cls = 'ok'; emph = false; say = ['<b class="h">All copies match</b>', '<span>The phone, the sheet and this PC have the same expected results.</span>']; }
    h += '<div class="say ' + cls + '">' + say.join('') + '</div>';
    if (syncLast && syncLast.state !== 'conflict' && syncLast.endedUtc >= (src.endedUtc || '') && src === syncLast) h += resultBox(syncLast, 'Synced');
    else if (syncLast && syncLast.state === 'failed') h += resultBox(syncLast);
    specs.forEach(s => {
      const word = { 'match': ['all copies match', 'c-ok'], 'phone-edits': ['the phone has edits', 'c-info'], 'sheet-edits': ['the sheet has edits', 'c-info'], 'same-edits': ['the phone and the sheet have edits', 'c-info'], 'pc-edits': ['the sheet lacks this PC’s changes', 'c-info'], 'phone-older': ['the phone has an older copy', 'c-info'], 'two-places': ['changed in two places', 'c-warn'], 'sheet-error': ['the sheet could not be read', 'c-bad'] }[s.state] || [s.state, ''];
      const w = s.state === 'match' && s.phone === 'no-phone' ? ['the sheet and this PC match', 'c-ok'] : word;
      h += '<div class="okline"><span>' + esc(W.specTitle(s.name)) + '</span><span class="' + w[1] + '">' + esc(w[0]) + '</span></div>';
    });
    h += jobButton('sync', 'Sync expected results', emph || two.length ? 'go' : 'plain');
    // step 4 (owner 2026-10-13): an edit went into SpecTemplates (the starter copy for new games) and changed nothing; say
    // which folder is this game's sheet
    const at = [...new Set(specs.map(s => String(s.sheetAt || '').split(',')[0]).filter(Boolean))];
    if (at.length) h += '<span class="cap">Your sheet: ' + esc(at.map(a => a.replace(/\//g, '\\')).join(', ')) + ' (open the CSV files there)</span>';
    // WP-PICK (D-063): the events of the game code, and the values copied from it that no QA checked yet
    const ev = (S.overview || {}).events;
    if (ev && ev.events) h += '<button class="big plain" data-go="#events">Events in the game code (' + ev.tested + ' of ' + ev.events + ')</button>';
    if (ev && ev.toCheck) h += '<div class="say warn"><b class="h">' + esc(W.plural(ev.toCheck, 'value')) + ' from the game code still to check</b><span>They were copied from the code when their event was picked, so a bug in them would pass. Check them in Events in the game code, the phone, or the sheet (Check By Hand column).</span></div>';
    return h + '</div>';
  }

  function showsRows() { const sl = last('sync'); return !!sl && sl.state === 'conflict' && !busy() && S.dismissed !== sl.endedUtc && newest() === sl; }
  // the "changed in two places" view (board 13): differing rows and the Keep buttons; nothing is written until chosen
  function conflictPanel() {
    const sl = last('sync');
    if (!sl || sl.state !== 'conflict' || busy() || S.dismissed === sl.endedUtc) return '';
    const src = newest();
    if (src !== sl) return '';
    const conflicts = sl.result.conflicts || [];
    let h = '';
    conflicts.forEach(c => {
      const [a, b] = c.places, chosen = S.choices[c.name];
      h += '<div class="card amber" style="gap:14px"><div style="display:flex;flex-direction:column;gap:4px"><span style="font-size:22px;font-weight:700">' + esc(W.specTitle(c.name)) + ': changed in two places</span>' +
        '<span class="sub">' + esc(cap(placeWord(a)) + ' and ' + placeWord(b) + ' both changed this since they last agreed. Nothing has been written yet. Pick which one to keep.') + '</span></div>';
      const cols = ['pc'].concat(c.places.filter(p => p !== 'pc'));
      const head = { pc: 'On this PC now', phone: 'The phone says', sheet: 'The sheet says' };
      h += '<div class="tbox"><table style="min-width:720px"><thead><tr><th>What</th>' + cols.map(p => '<th>' + head[p] + '</th>').join('') + '</tr></thead><tbody>';
      (c.rows || []).forEach(r => {
        h += '<tr class="warn"><td style="font-weight:700">' + esc(W.specKey(c.name, r.key)) + '</td>' + cols.map(p => '<td' + (p !== 'pc' && r[p] !== r.pc ? ' style="font-weight:700;color:var(--warn)"' : '') + '>' + esc(W.specValue(r.key, r[p])) + '</td>').join('') + '</tr>';
      });
      h += '</tbody></table></div>';
      h += '<div class="row2"><button class="big ' + (chosen === a ? 'go' : 'blue') + '" data-keep="' + c.name + '" data-place="' + a + '">' + esc(keepWord(a)) + (chosen === a ? ' ✓' : '') + '</button>' +
        '<button class="big ' + (chosen === b ? 'go' : 'blue') + '" data-keep="' + c.name + '" data-place="' + b + '">' + esc(keepWord(b)) + (chosen === b ? ' ✓' : '') + '</button>' +
        '<button class="big plain" style="flex:0 1 200px" data-later="' + esc(sl.endedUtc) + '">Decide later</button></div>';
      h += '<span class="cap">The copy you don’t keep is saved in Builds\\QA\\qatool\\backup, never deleted. You can also change the sheet by hand and tap Sync again.</span></div>';
    });
    if (conflicts.length > 1) {
      const all = conflicts.every(c => S.choices[c.name]);
      h += all ? jobButton('sync', 'Sync with these choices', 'go', { choices: S.choices, source: sl.result.source || '' }) : '<span class="cap">Pick one side for each, then Sync.</span>';
    }
    return h;
  }
  const cap = s => s.charAt(0).toUpperCase() + s.slice(1);

  function reportsCard() {
    const ov = S.overview || {}, lk = last('look');
    const runs = (ov.runs || []).filter(r => r.suite === 'VAL').slice(0, 3);
    let h = '<div class="card"><span class="t">Reports from the phone</span>';
    const copied = lk && lk.result ? (lk.result.copied || []).length : 0;
    h += '<span class="sub">' + (lk && lk.result && lk.result.phone && lk.result.phone.found ? (copied ? W.plural(copied, 'new report') + ' copied at ' + W.time(lk.endedUtc) : 'No new reports on the phone') : 'Reports already on this PC') + '</span>';
    runs.forEach(r => {
      const bad = r.result === 'FAIL', unf = r.result === 'INCOMPLETE' || r.result === 'RUNNING';
      const word = unf ? (r.result === 'RUNNING' ? 'Running' : 'Not finished') : bad ? 'Failed' : 'Passed';
      const why = unf ? 'closed before Stop' : (r.title || 'Free play') + (bad ? ' · ' + W.plural(r.problems, 'problem') : '');
      h += '<a href="' + fileUrl(r.page) + '" target="_blank" rel="noopener" style="display:flex;justify-content:space-between;gap:8px;padding:12px;border-radius:12px;background:' + (bad ? 'var(--badcard);border:1px solid var(--badline)' : 'var(--btn2)') + ';color:var(--text);text-decoration:none">' +
        '<span><b>Live Check · ' + esc(word) + '</b><br>' + esc(why) + '</span><span class="cap" style="white-space:nowrap">' + esc(W.when(r.runId)) + '</span></a>';
    });
    if (!runs.length) h += '<span class="cap">No Live Check report yet.</span>';
    return h + '<button class="big plain" data-go="#reports">All reports</button></div>';
  }

  function codeCard() {
    const ov = S.overview || {}, cc = ov.codeChecks, cur = busy(), lj = last('codechecks');
    let h = '<div class="card' + (cur && (cur.name === 'codechecks' || cur.name === 'coverage') ? ' blue' : '') + '"><span class="t">Code checks</span>';
    if (cur && cur.name === 'codechecks') return h + stepsBox(cur) + '</div>';
    if (cc) {
      const m = S.codeData && S.codeDataFor === cc.data ? window.QAPages.codeModel(S.codeData) : null;
      const failed = m ? m.n.fail > 0 || !m.ranOk : cc.result !== 'PASS';
      h += '<span class="sub">Last run ' + esc(W.when(cc.runId)) + ' · <b class="' + (failed ? 'b-bad' : 'b-ok') + '">' + (failed ? 'Failed' : 'Passed') + '</b></span>';
      if (m && m.firstFail) h += '<div class="say bad"><span>' + esc(m.firstFail.what) + ': expected <b>' + esc(m.firstFail.expected) + '</b>, the game code says <b>' + esc(m.firstFail.code) + '</b>' + (m.n.fail > 1 ? ' (and ' + (m.n.fail - 1) + ' more)' : '') + '</span></div>';
      else if (m) h += '<div class="say ok"><b class="h">No new problems</b><span>' + m.n.pass + ' checks passed</span></div>';
      if (m && m.knownIds.length) h += '<span class="cap">Known bugs, not new: ' + esc(m.knownIds.join(', ')) + ' (' + W.plural(m.n.known, 'check') + ')</span>';
    } else h += '<span class="sub">Not run yet.</span>';
    if (lj && lj.state === 'failed') h += resultBox(lj);
    h += jobButton('codechecks', 'Run code checks', 'blue');
    h += '<span class="cap">About 3 minutes · close Unity first</span>';
    if (cc) h += '<div class="acts">' + link(cc.page, 'Open the code checks report') + '<button class="big plain" data-go="#coverage">What was checked</button></div>';
    return h + '</div>';
  }

  function buildCard() {
    const cur = busy(), ph = phoneInfo(), lb = last('build');
    let h = '<div class="card' + (cur && cur.name === 'build' ? ' blue' : '') + '"><span class="t">Test build</span>';
    if (cur && cur.name === 'build') return h + stepsBox(cur) + '</div>';
    if (ph && ph.found) h += '<span class="sub">On ' + esc(ph.name) + ': ' + (ph.installed ? esc(((S.overview || {}).game || {}).title || 'The game') + ' ' + esc(ph.version) + ' · installed ' + esc(W.when(ph.installedAt)) : 'not installed') + '</span>';
    else h += '<span class="sub">No phone found</span>';
    if (lb && lb.state === 'failed') h += resultBox(lb);   // 6b: an old 'Installed' box under a newer install read as a contradiction
    h += jobButton('build', 'Make a test build and install it', 'blue');
    h += '<span class="cap">About 6 minutes · close Unity first</span>';
    h += '<button class="big plain" data-go="#advanced">Advanced</button>';
    return h + '</div>';
  }

  // WP-AUTO step 3 (SIGNATURE_INDEX section 14): the automatic tests, written once for any game, run on the phone
  // [suite, button words, what it checks, how long]
  const SUITES = [['CONTRACT', 'Test build is safe', 'Test services only, the tool’s own checks, screens known, expected results valid, the save untouched while idle', 'about 1 minute'],
    ['FLOW', 'Feature unlocks', 'Opens the level before each feature unlocks and its unlock level, and checks the feature is locked, then usable (as your Feature unlocks say); ads are switched off for the run', 'about 1 minute'],
    ['TRK', 'Tracking events', 'Starts a level and wins it, uses each booster once, loses a level, and plays your test cases step by step (the PC presses the phone’s Home key where a test case leaves the app); every event the game sends is checked as in a Live Check, and the report lists the events this run could not make the game send; ads are switched off for the run', 'about 3 minutes'],
    ['REG', 'Saved progress', 'Plays part of a level, goes Back to Home, then closes the game and opens it again (the PC does that), and checks the level, the hearts and the board come back as they were, with no new game_start; then plays your saved progress cases (Test cases); ads are switched off for the run', 'about 2 minutes'],
    ['LVL', 'Every level', 'Plays every level your Levels list to a win, one after the other, and checks each one opens with the board size your Level_sizes gives, the win popup comes and the next level is saved, with no errors; then plays your level cases (Test cases); ads are switched off for the run', 'about 10 minutes']];
  function autoCard() {
    const cur = busy(), la = last('autotest');
    let h = '<div class="card wide' + (cur && cur.name === 'autotest' ? ' blue' : '') + '"><span class="t">Automatic tests</span>';
    if (cur && cur.name === 'autotest') return h + stepsBox(cur) + '</div>';
    h += '<span class="sub">The phone plays and checks by itself. The game restarts; your progress is put back afterwards.</span>';
    if (la && la.result) {
      const r = la.result, ok = r.result === 'PASS';
      // the summary's counts line in plain words: "5 passed · 0 failed" (+ skipped, blocked; the tool's own checks)
      const m = (r.lines || []).map(l => /tests: [a-z ]+ \(([^)]*)\)/.exec(l)).find(x => x);   // the job's plain line: "(5 passed, 0 failed)"
      const said = m ? m[1].replace(/, /g, ' · ') : '';
      if (r.suite === 'ALL' && (r.runs || []).length) {
        // Run all (step 4b-a): one line and one report per set
        h += '<div class="say ' + (ok ? 'ok' : 'bad') + '"><b class="h">Run all: ' + (ok ? 'every set passed' : 'a set did not pass') + '</b>' +
          r.runs.map(x => '<span>' + esc(x.name + ': ' + (x.result === 'PASS' ? 'passed' : W.verdict(x.result).toLowerCase()) + (x.said ? ' (' + x.said + ')' : '')) + '</span>').join('') +
          ((r.skippedSets || []).length ? '<span>Not run (switched off in Test settings): ' + esc(r.skippedSets.map(k => (SUITES.find(s => s[0] === k) || [k, k])[1]).join(', ')) + '</span>' : '') +
          '<span>' + esc(W.when(la.endedUtc)) + '</span></div>' + r.runs.filter(x => x.page).map(x => link(x.page, 'Open the report: ' + x.name)).join('');
      } else
      h += la.state === 'done' ? '<div class="say ' + (ok ? 'ok' : 'bad') + '"><b class="h">' + esc((SUITES.find(s => s[0] === r.suite) || [r.suite, r.suite])[1] + ': ' + (ok ? 'passed' : W.verdict(r.result).toLowerCase())) + '</b>' +
        '<span>' + esc(said) + (said ? ' · ' : '') + esc(W.when(la.endedUtc)) + '</span></div>' + link(r.page, 'Open the report') : resultBox(la);
    }
    // one tile per set, side by side (2 to 4 columns, by the window's width)
    h += '<div class="suites">' + SUITES.map(s => '<div class="suite"><b>' + esc(s[1]) + '</b><span class="cap">' + esc(s[2]) + '</span><span class="cap">' + esc(s[3]) + '</span>' + jobButton('autotest', 'Run: ' + s[1], 'blue', { suite: s[0] }) + '</div>').join('') + '</div>';
    // step 4b-a (D-076): Run all and the Test settings
    const line = settingsLine();
    // 6b: one row of equal buttons (Run all, Test settings, Test cases), what each holds in one line under it
    h += '<div class="acts">' + jobButton('autotest', 'Run all', 'blue', { suite: 'ALL' }) +
      // owner 2026-10-20: Test settings and Test cases as buttons, each with what it holds
      '<button class="big plain" data-go="#settings">Test settings</button>' +
      '<button class="big plain" data-go="#cases">Test cases' + (S.cases ? ' (' + (kindCount('tracking') + kindCount('progress') + kindCount('level') + kindCount('rule')) + ')' : '') + '</button></div>' +
      '<span class="cap">Run all: the sets one after another (about 15 minutes), except those switched off · Test settings: ' + esc(line || 'levels to play, seconds to wait, tests switched off') + ' · Test cases: add, change and run one</span>';
    return h + '</div>';
  }

  function happened() {
    const items = [];
    Object.keys((S.state && S.state.last) || {}).forEach(k => { const st = S.state.last[k]; (st.result && st.result.lines || []).forEach(l => items.push({ t: st.endedUtc, l })); });
    items.sort((a, b) => (b.t || '').localeCompare(a.t || ''));
    const top = items.slice(0, 8).reverse();
    let h = '<div class="log"><span class="cap">What happened</span>' + (top.length ? top.map(i => '<span>' + esc(W.time(i.t)) + ' · ' + esc(i.l) + '</span>').join('') : '<span>Nothing yet.</span>');
    const ov = S.overview || {};
    h += '<details class="tech" style="padding:8px 0 0;border:none;background:none"><summary style="font-size:15px">Technical details</summary><div>' +
      'Developer log: ' + inLink(ov.log, ov.log || '') + (S.state && S.state.current ? ' · running job: ' + esc(S.state.current.dir) + '<br>' + (S.state.current.log || []).map(esc).join('<br>') : '') +
      ' · the scripts in the kit’s tools folder also work from PowerShell.</div></details></div>';
    return h;
  }

  function mainView() {
    // owner 2026-10-20: the automatic test sets first
    return header() + conflictPanel() + '<div class="grid">' + autoCard() + expectedCard() + reportsCard() + codeCard() + buildCard() + '</div>' + happened();
  }

  // ---------------------------------------------------------------- All reports (board 17)
  function reportsView() {
    const ov = S.overview || {}, f = (S.view.split('/')[1] || 'all'), st0 = S.storage;
    const rows = [];
    // 6c: every run on this PC from the storage list (the home page's list stops at the newest 60), with its folder name
    // so a row can be pinned or selected for deleting
    const phoneRuns = st0 ? st0.runs.map(r => Object.assign({}, r, { runId: r.runId })) : (ov.runs || []).map(r => Object.assign({}, r, { name: String(r.folder || '').split(/[\\/]/).pop() }));
    phoneRuns.forEach(r => {
      if (r.suite === 'SELF' ? f !== 'self' : f === 'self') return;
      const unf = r.result === 'INCOMPLETE' || r.result === 'RUNNING';
      rows.push({ id: r.runId, name: r.name, kind: W.reportKind(r.suite), cat: r.suite === 'VAL' ? 'val' : r.suite === 'SELF' ? 'self' : 'other', res: unf ? [r.result === 'RUNNING' ? 'Running' : 'Not finished', ''] : r.result === 'FAIL' ? ['Failed', 'bad'] : ['Passed', 'ok'],
        say: unf ? 'Closed before Stop' : r.suite === 'VAL' ? (r.title || 'Free play') + (r.problems ? ' · ' + W.plural(r.problems, 'problem') : '') + (r.startNeeded && !r.startSetUp ? ' (start state not set up)' : '') : r.problems ? W.plural(r.problems, 'failure') : '', page: r.page });
    });
    if (f !== 'self') {
      (st0 ? st0.units.map(u => ({ runId: u.name, result: u.result, page: u.page })) : (ov.unitRuns || [])).forEach(u => rows.push({ id: u.runId, name: u.runId, kind: 'Code checks', cat: 'unit', res: u.result === 'PASS' ? ['Passed', 'ok'] : ['Failed', 'bad'], say: u.result === 'PASS' ? 'No new problems' : 'See the report', page: u.page }));
      (ov.proofs || []).forEach(p => rows.push({ id: p.runId, kind: 'Game untouched', cat: 'proof', res: p.result === 'PASS' ? ['Passed', 'ok'] : ['Failed', 'bad'], say: p.result === 'PASS' ? 'No game file changed since the frozen copy' : (p.failed || []).join('; '), page: p.file }));
    }
    const shown = rows.filter(r => f === 'all' || f === 'self' || r.cat === f).sort((a, b) => b.id.localeCompare(a.id));
    const tab = (k, t) => '<a class="tog' + (f === k ? ' on' : '') + '" href="#reports/' + k + '">' + t + '</a>';
    let h = '<div class="phead"><button class="tog back" data-go="#">‹ QA Tool</button><span class="h1">' + (f === 'self' ? 'Tool self-test reports' : 'All reports') + '</span><span class="sub" style="color:var(--text3)">On this PC, newest first · copied from the phone, and made by the code checks</span></div>';
    if (f !== 'self') h += storageCard() + '<div class="row2" style="gap:8px;flex:none">' + tab('all', 'All') + tab('val', 'Live Checks') + tab('unit', 'Code checks') + tab('proof', 'Game untouched proofs') + tab('versions', 'Versions') + tab('builds', 'Test builds') + '</div>';
    if (f === 'versions') return h + versionsList();
    if (f === 'version') return versionView(decodeURIComponent(S.view.split('/')[2] || ''));
    if (f === 'builds') return h + buildsList();
    // a row can be deleted unless it is pinned, the newest of its kind, or a proof (tiny, kept)
    const st = S.storage, info = {};
    if (st) { (st.runs || []).forEach(x => { info[x.name] = x; }); (st.units || []).forEach(x => { info[x.name] = x; }); }
    const can = r => r.name && info[r.name] && !info[r.name].pinned && !info[r.name].newest;
    const sel = shown.filter(r => S.sel[r.name] && can(r));
    const selBytes = sel.reduce((n, r) => n + ((info[r.name] || {}).bytes || 0), 0);
    h += '<div class="acts">' + (busy() ? '<button class="big danger" disabled>Delete the selected reports</button>' : '<button class="big danger" data-store="delete"' + (sel.length ? '' : ' disabled') + '>Delete ' + (sel.length ? W.plural(sel.length, 'selected report') + ' (' + mb(selBytes) + ')' : 'the selected reports') + '</button>') + '</div>';
    h += '<div class="tbox"><table style="min-width:960px"><thead><tr><th style="width:44px"></th><th style="width:140px">When</th><th style="width:170px">Kind</th><th style="width:120px">Result</th><th>What it says</th><th style="width:100px">Size</th><th style="width:290px"></th></tr></thead><tbody>';
    shown.forEach(r => {
      const i = info[r.name] || {};
      const box = can(r) ? '<input type="checkbox" data-selrun="' + esc(r.name) + '"' + (S.sel[r.name] ? ' checked' : '') + ' style="width:20px;height:20px">' : '<span class="cap" title="' + (i.pinned ? 'Pinned: kept' : i.newest ? 'The newest of its kind: kept' : 'Kept') + '">—</span>';
      const pin = r.name && info[r.name] ? '<button class="big plain" data-pin="' + esc(r.name) + '" data-on="' + (i.pinned ? '0' : '1') + '">' + (i.pinned ? 'Pinned ★' : 'Pin') + '</button>' : '';
      h += '<tr><td style="vertical-align:middle">' + box + '</td><td>' + esc(W.when(r.id)) + '</td><td>' + esc(r.kind) + '</td><td><span class="badge ' + (r.res[1] || 'grey') + '">' + esc(r.res[0]) + '</span></td><td>' + esc(r.say) + '</td><td>' + (i.bytes != null ? mb(i.bytes) : '') +
        '</td><td><span class="rowacts">' + pin + link(r.page, 'Open') + '</span></td></tr>';
    });
    if (!shown.length) h += '<tr><td colspan="7" class="c-dim">No reports yet.</td></tr>';
    h += '</tbody></table></div><span class="cap">Reports stay in Automation\\DebugLogs on this PC (not in git). A pinned report and the newest report of each kind are never deleted; a deleted report’s results stay in its version’s summary.' + (f === 'self' ? '' : ' The tool’s own self-tests are under Advanced.') + '</span>';
    return h;
  }
  const mb = b => (b >= 1073741824 ? (b / 1073741824).toFixed(1) + ' GB' : b > 0 && b < 1048576 ? '<1 MB' : Math.round((b || 0) / 1048576) + ' MB');
  // 6c (owner 2026-10-23): what takes space on this PC, and the two ways to free it
  function storageCard() {
    const st = S.storage;
    let h = '<div class="card"><span class="t">Space on this PC</span>';
    if (!st) return h + '<span class="cap">Measuring…</span></div>';
    const est = S.shrinkEst, olds = (st.builds || []).filter(b => !b.keep);
    h += '<div class="tiles">' + '<div class="tile"><b>' + mb(st.logsBytes) + '</b><span>reports (' + ((st.runs || []).length + (st.units || []).length) + ')</span></div>' +
      '<div class="tile' + (st.buildsBytes > 5368709120 ? ' warn' : '') + '"><b>' + mb(st.buildsBytes) + '</b><span>test builds (' + (st.builds || []).length + ')</span></div>' +
      '<div class="tile"><b>' + (est ? mb(est.estimate) : '…') + '</b><span>can be saved by making old runs smaller</span></div></div>';
    h += '<div class="acts">' + (busy() ? '<button class="big plain" disabled>Make old runs smaller</button><button class="big plain" disabled>Delete old test builds</button>' :
      '<button class="big plain" data-store="shrink">Make old runs smaller</button><button class="big plain" data-go="#reports/builds">Delete old test builds (' + olds.length + ')</button>') + '</div>';
    const ls = last('storage'); if (ls && ls.result) h += resultBox(ls, 'Space freed');
    return h + '<span class="cap">Making runs smaller halves the pictures and zips the long logs of old runs; every report page still opens. The newest run of each kind and pinned runs are not touched.</span></div>';
  }
  function versionsList() {
    const st = S.storage; if (!st) return '';
    let h = '<div class="tbox"><table style="min-width:760px"><thead><tr><th style="width:160px">Game version</th><th>Runs</th><th style="width:140px">Last run</th><th style="width:110px">Size</th><th style="width:290px"></th></tr></thead><tbody>';
    (st.versions || []).forEach(v => { h += '<tr><td style="font-weight:700">' + esc(v.version) + '</td><td>' + v.runs + (v.deleted ? ' (' + v.deleted + ' deleted, results kept)' : '') + '</td><td>' + esc(W.when(v.last)) + '</td><td>' + mb(v.bytes) + '</td><td><span class="rowacts"><button class="big plain" style="width:270px" data-go="#reports/version/' + encodeURIComponent(v.version) + '">Open the summary</button></span></td></tr>'; });
    if (!(st.versions || []).length) h += '<tr><td colspan="5" class="c-dim">No phone runs yet.</td></tr>';
    return h + '</tbody></table></div><span class="cap">A version’s summary keeps every run’s result, also after the run itself is deleted.</span>';
  }
  const SET_NAMES = { CONTRACT: 'Test build is safe', FLOW: 'Feature unlocks', TRK: 'Tracking events', REG: 'Saved progress', LVL: 'Every level', VAL: 'Live Checks (while you play)', SELF: 'Tool self-tests' };
  function versionView(v) {
    const d = S.version && S.version.version === v ? S.version : null;
    let h = '<div class="phead"><button class="tog back" data-go="#reports/versions">‹ All reports</button><span class="h1">' + esc(((S.overview || {}).game || {}).title || 'The game') + ' ' + esc(v) + ': summary</span><span class="sub" style="color:var(--text3)">Every run of this version on this PC, also the deleted ones</span></div>';
    if (!d) return h + '<div class="say grey"><span>Reading…</span></div>';
    const lastBad = d.sets.filter(s => s.last && s.last.result === 'FAIL').length;
    h += '<div class="tiles"><div class="tile"><b>' + d.runs.length + '</b><span>runs</span></div><div class="tile ' + (lastBad ? 'bad' : 'ok') + '"><b>' + (d.sets.length - lastBad) + ' / ' + d.sets.length + '</b><span>test sets passed in their last run</span></div>' +
      '<div class="tile' + (d.knownIds.length ? ' warn' : '') + '"><b>' + d.knownIds.length + '</b><span>known bugs seen' + (d.knownIds.length ? ': ' + esc(d.knownIds.join(', ')) : '') + '</span></div></div>';
    h += '<div class="tbox"><table style="min-width:860px"><thead><tr><th style="width:230px">Test set</th><th style="width:150px">Last run</th><th style="width:120px">Result</th><th>What the last run found</th><th style="width:170px">Runs passed</th></tr></thead><tbody>';
    d.sets.slice().sort((a, b) => (SET_NAMES[a.suite] || a.suite).localeCompare(SET_NAMES[b.suite] || b.suite)).forEach(s => {
      const l = s.last || {}, ok = l.result === 'PASS';
      const found = l.result === 'FAIL' ? (l.problems || []).join('; ') || W.plural(l.failed, 'problem') : (l.known ? 'only known bugs: ' + (l.knownIds || []).join(', ') : 'nothing wrong');
      h += '<tr><td style="font-weight:700">' + esc(SET_NAMES[s.suite] || s.suite) + '</td><td>' + esc(W.when(l.when)) + '</td><td><span class="badge ' + (ok ? 'ok' : l.result === 'FAIL' ? 'bad' : 'grey') + '">' + esc(ok ? 'Passed' : W.verdict(l.result || '')) + '</span></td><td>' + esc(found) + '</td><td>' + s.passedRuns + ' of ' + s.runs + '</td></tr>';
    });
    h += '</tbody></table></div>';
    h += '<details class="tech"><summary>Every run (' + d.runs.length + ')</summary><div class="tbox" style="margin-top:8px"><table style="min-width:760px"><thead><tr><th>When</th><th>Test set</th><th>Result</th><th>Passed · failed · known</th><th>Report</th></tr></thead><tbody>' +
      d.runs.map(r => '<tr><td>' + esc(W.when(r.when)) + '</td><td>' + esc(SET_NAMES[r.suite] || r.suite) + '</td><td>' + esc(r.result === 'PASS' ? 'Passed' : W.verdict(r.result || '')) + '</td><td>' + r.passed + ' · ' + r.failed + ' · ' + r.known + '</td><td>' + (r.deleted ? '<span class="c-dim">deleted (results kept here)</span>' : 'on this PC') + '</td></tr>').join('') + '</tbody></table></div></details>';
    return h;
  }
  function buildsList() {
    const st = S.storage; if (!st) return '';
    const bs = st.builds || [], sel = bs.filter(b => !b.keep && S.selB[b.stem]), selBytes = sel.reduce((n, b) => n + b.bytes, 0), olds = bs.filter(b => !b.keep);
    let h = '<div class="acts">' + (busy() ? '<button class="big danger" disabled>Delete the selected builds</button><button class="big plain" disabled>Select all old builds</button>' :
      '<button class="big danger" data-store="builds"' + (sel.length ? '' : ' disabled') + '>Delete ' + (sel.length ? W.plural(sel.length, 'selected build') + ' (' + mb(selBytes) + ')' : 'the selected builds') + '</button>' +
      '<button class="big plain" data-selallb="' + (sel.length === olds.length && olds.length ? '0' : '1') + '">' + (sel.length === olds.length && olds.length ? 'Select none' : 'Select all old builds') + '</button>') + '</div>';
    h += '<div class="tbox"><table style="min-width:760px"><thead><tr><th style="width:44px"></th><th style="width:160px">Made</th><th style="width:200px">Kind</th><th>Game commit</th><th style="width:110px">Size</th></tr></thead><tbody>';
    bs.forEach(b => { h += '<tr><td style="vertical-align:middle">' + (b.keep ? '<span class="cap" title="The newest of its kind: kept">—</span>' : '<input type="checkbox" data-selbuild="' + esc(b.stem) + '"' + (S.selB[b.stem] ? ' checked' : '') + ' style="width:20px;height:20px">') + '</td><td>' + esc(W.when(b.when)) + '</td><td>' + esc(b.profile === 'QA-Automation' ? 'QA build' : b.profile === 'QA-Baseline-Dev' ? 'Normal build (for the proof)' : b.profile) + (b.seeded ? ' · seeded bug' : '') + (b.keep ? ' <span class="badge ok">newest, kept</span>' : '') + '</td><td>' + esc(b.commit) + '</td><td>' + mb(b.bytes) + '</td></tr>'; });
    if (!bs.length) h += '<tr><td colspan="5" class="c-dim">No test builds on this PC.</td></tr>';
    return h + '</tbody></table></div><span class="cap">Test builds are in Builds\\QA (not in git). The newest build of each kind is never deleted: the phone and the proof use it. A deleted build can be made again with Make a test build.</span>';
  }
  async function loadStorage() {
    try { S.storage = await api('/api/storage'); } catch (e) { return showClosed(); }
    if (!S.shrinkEst) { try { S.shrinkEst = await api('/api/storage/estimate'); } catch (e) { } }
    const v = S.view.split('/'); if (v[1] === 'version') { try { S.version = await api('/api/version/' + v[2]); } catch (e) { } }
  }
  async function storeAction(act) {
    const st = S.storage || {};
    if (act === 'shrink') {
      const e = S.shrinkEst || {};
      if (!confirm('Make old runs smaller?\n\n' + (e.pictures || 0) + ' pictures will be halved and ' + (e.logs || 0) + ' long logs zipped (about ' + mb(e.estimate) + ' saved). Every report page still opens. The newest run of each kind and pinned runs are not touched.')) return;
      S.shrinkEst = null; return run('storage', { action: 'shrink' });
    }
    if (act === 'delete') {
      const names = Object.keys(S.sel).filter(k => S.sel[k]); if (!names.length) return;
      const bytes = names.reduce((n, k) => n + (((st.runs || []).concat(st.units || [])).find(x => x.name === k) || {}).bytes || 0, 0);
      if (!confirm('Delete ' + W.plural(names.length, 'report') + ' (' + mb(bytes) + ') from this PC for good?\n\nTheir results stay in the version summary. This cannot be undone.')) return;
      S.sel = {}; return run('storage', { action: 'delete', names: names });
    }
    if (act === 'builds') {
      const names = Object.keys(S.selB).filter(k => S.selB[k]); if (!names.length) return;
      const bytes = (st.builds || []).filter(b => names.indexOf(b.stem) >= 0).reduce((n, b) => n + b.bytes, 0);
      if (!confirm('Delete ' + W.plural(names.length, 'test build') + ' (' + mb(bytes) + ') from this PC for good?\n\nA build can be made again from its game commit. This cannot be undone.')) return;
      S.selB = {}; return run('storage', { action: 'builds', names: names });
    }
  }

  // ---------------------------------------------------------------- Advanced (board 18)
  function advancedView() {
    const ov = S.overview || {}, cur = busy(), changes = ov.gameChanges || [];
    let h = '<div class="phead"><button class="tog back" data-go="#">‹ QA Tool</button><span style="font-size:26px;font-weight:700">Advanced</span><span class="sub" style="color:var(--text3)">Each one asks before it changes anything.</span></div><div class="grid">';
    // seeded bug
    h += '<div class="card"><span class="t">Build with my seeded bug</span><span class="cap">For checking that the tools catch a bug you planted. Your change stays as it is: the QA Tool never undoes it.</span>';
    if (changes.length) h += '<span>Game files you changed:</span>' + changes.map(c => '<span class="file">' + esc(c) + '</span>').join('');
    else h += '<div class="say grey"><span>No game file is changed. Change a game file first (your seeded bug), then come back.</span></div>';
    if (cur && cur.name === 'build') h += stepsBox(cur);
    else if (changes.length) h += jobButton('build', 'Build with my change and install it', 'blue', { seeded: true }, ' data-confirm="Build the game WITH your changed game files and install it on the phone?"') + jobButton('codechecks', 'Run code checks with my change', 'plain', { seeded: true });
    h += '<span class="cap">The build’s name ends in SEEDED, and its reports say which files were seeded.</span></div>';
    // proof
    const lp = last('prove');
    h += '<div class="card"><span class="t">Prove the game is untouched</span><span class="cap">Checks that no game file differs from the frozen copy and that a normal build holds no QA code (R0.8). About 1 minute; it uses the latest builds in Builds\\QA.</span>';
    if (cur && cur.name === 'prove') h += stepsBox(cur);
    else h += jobButton('prove', 'Prove it', 'blue');
    if (lp && lp.result) {
      const yes = lp.result.result === 'PASS';
      h += lp.state === 'done' ? '<div class="say ' + (yes ? 'ok' : 'warn') + '"><b class="h">Game untouched: ' + (yes ? 'yes' : 'no') + '</b><span>' + esc(W.when(lp.endedUtc)) + ' · ' + esc((lp.result.lines || [])[0] || '') + '</span></div>' + link(lp.result.file, 'Open the proof') : resultBox(lp);
    }
    h += '</div>';
    // sheet
    const ls = last('sheet');
    h += '<div class="card"><span class="t">Read the Google Sheet</span><span class="cap">Reads the sheet only; the QA Tool never writes to Google. The sheet must be shared by link.</span>' +
      '<label class="field">Google Sheet link<input type="text" id="sheetUrl" placeholder="https://docs.google.com/spreadsheets/d/..." value="' + esc(S.sheetUrl) + '"></label>';
    if (cur && cur.name === 'sheet') h += stepsBox(cur);
    else h += cur ? jobButton('sheet', 'Read it') : '<button class="big blue" data-sheet="read">Read it</button>';
    if (ls && ls.result) {
      h += resultBox(ls, 'Sheet read');
      const news = (ls.result.specs || []).filter(s => s.sheet === 'sheet-edits' || s.sheet === 'conflict');
      if (ls.state === 'done' && news.length) h += jobButton('sync', 'Sync from this sheet', 'go', { source: ls.result.url });
      if ((ls.result.warnings || []).length) h += '<details class="tech"><summary>Cells that could not be read (' + ls.result.warnings.length + ')</summary><div>' + ls.result.warnings.map(esc).join('<br>') + '</div></details>';
    }
    h += '<span class="cap">When this PC has changes the sheet lacks, the tabs to upload by hand go to Builds\\QA\\specs-export.</span></div>';
    h += '</div><div class="card"><span class="t">For developers</span><div class="acts"><button class="big plain" data-go="#reports/self">Tool self-test reports</button>' + link(ov.log, 'Developer log') + '</div>' + '<span class="c-dim">The scripts in the kit’s tools folder also work from PowerShell.</span></div>';
    return h;
  }

  // ---------------------------------------------------------------- What was checked: pick the Live Checks (board 16's "Choose Live Checks")
  function coverageView() {
    const ov = S.overview || {}, cur = busy(), lc = last('coverage'), cc = ov.codeChecks;
    const vals = (ov.runs || []).filter(r => r.suite === 'VAL' && r.result !== 'INCOMPLETE' && r.result !== 'RUNNING');
    if (!S.picked) { const weekAgo = new Date(Date.now() - 7 * 864e5); S.picked = {}; vals.forEach(r => { const d = /^(\d{4})(\d{2})(\d{2})/.exec(r.runId); if (d && new Date(+d[1], d[2] - 1, +d[3]) >= weekAgo) S.picked[r.folder] = true; }); }
    let h = '<div class="phead"><button class="tog back" data-go="#">‹ QA Tool</button><span style="font-size:26px;font-weight:700">What was checked</span><span class="sub" style="color:var(--text3)">Every expected result, and what each tool said about it. Pick the Live Checks to add to the last code checks.</span></div>';
    if (!cc) return h + '<div class="say grey"><span>There are no code checks yet: run them first.</span></div>';
    h += '<div class="card">';
    if (!vals.length) h += '<span class="sub">No Live Check report on this PC yet.</span>';
    vals.slice(0, 30).forEach(r => {
      h += '<label class="okline" style="cursor:pointer;align-items:center"><span><input type="checkbox" data-pick="' + esc(r.folder) + '"' + (S.picked[r.folder] ? ' checked' : '') + ' style="width:20px;height:20px;vertical-align:middle;margin-right:10px">Live Check · ' + esc(r.title || 'Free play') + ' · ' + (r.result === 'FAIL' ? W.plural(r.problems, 'problem') : 'passed') + '</span><span class="cap">' + esc(W.when(r.runId)) + '</span></label>';
    });
    if (cur && cur.name === 'coverage') h += stepsBox(cur);
    else h += jobButton('coverage', 'Show What was checked', 'blue', { runs: Object.keys(S.picked).filter(k => S.picked[k]) });
    if (lc && lc.result) h += resultBox(lc, 'Ready') + (lc.state === 'done' ? link(lc.result.coveragePage, 'Open What was checked') : '');
    else if (cc.coveragePage) h += link(cc.coveragePage, 'Open the last What was checked');
    return h + '</div>';
  }

  // ---------------------------------------------------------------- Events in the game code (WP-PICK, D-063, D-064)
  function evTested(r) { return S.picks[r.name] !== undefined ? S.picks[r.name] : r.tested === 'yes'; }
  function eventsView() {
    const c = S.catalog, cur = busy(), lp = last('pick');
    let h = '<div class="phead"><button class="tog back" data-go="#">‹ QA Tool</button><span style="font-size:26px;font-weight:700">Events in the game code</span>' +
      '<span class="sub" style="color:var(--text3)">Tick the events to test. A picked event comes with its parameters and the values the code makes obvious, marked <b class="c-warn">from the game code, check by hand</b>. Unticked events are Not tested: the Live Check stays quiet about them, and nothing is deleted.</span></div>';
    if (!c) return h + '<div class="say grey"><span>Reading the list…</span></div>';
    if (!c.present) return h + '<div class="say grey"><b class="h">No list yet</b><span>Tap Run code checks on the main screen: the code checks write the list of the game code’s events.</span></div>';
    const rows = c.rows || [], f = S.evFilter;
    const changed = rows.filter(r => S.picks[r.name] !== undefined && S.picks[r.name] !== (r.tested === 'yes'));
    const oks = Object.keys(S.confirms).filter(k => S.confirms[k]);
    const nT = rows.filter(evTested).length;
    h += '<div class="tiles">' + '<div class="tile"><b>' + rows.length + '</b><span>events in the game code</span></div><div class="tile ok"><b>' + nT + '</b><span>tested</span></div><div class="tile"><b>' + (rows.length - nT) + '</b><span>not tested</span></div>' +
      '<div class="tile' + (c.toCheck.length ? ' warn' : '') + '"><b>' + c.toCheck.length + '</b><span>values from the code to check</span></div></div>';
    const tab = (k, t) => '<button class="tog' + (f === k ? ' on' : '') + '" data-evf="' + k + '">' + t + '</button>';
    h += '<div class="row2" style="gap:8px">' + tab('all', 'All') + tab('tested', 'Tested') + tab('not', 'Not tested') + '</div>';
    h += '<div class="tbox"><table style="min-width:860px"><thead><tr><th style="width:70px">Test it</th><th style="width:240px">Event</th><th>What it sends</th><th style="width:250px">Note</th></tr></thead><tbody>';
    rows.filter(r => f === 'all' || (f === 'tested') === evTested(r)).forEach(r => {
      const on = evTested(r), was = r.tested === 'yes', notes = [];
      if (r.status === 'unused') notes.push('<span class="c-warn">Never sent: unused code</span>');
      else if (r.status === 'no-caller') notes.push('<span class="c-warn">Never sent: nothing in the game calls it</span>');
      if (r.destination === 'adjust') notes.push('Adjust only');
      if (r.pattern) notes.push('Name built at runtime');
      if (r.tested === 'no') notes.push('Unticked: its expected results are kept');
      if (on !== was) notes.push('<b class="c-info">' + (on ? (r.tested === 'not-picked' ? 'Will be added' : 'Will be tested again') : 'Will not be tested') + '</b>');
      if ((r.toCheck || []).length) notes.push('<span class="c-warn">' + esc(W.plural(r.toCheck.length, 'value')) + ' to check</span>');
      h += '<tr class="' + (on ? 'okrow' : '') + '" title="' + esc((r.where || []).join(', ') + (r.why ? ' · ' + r.why : '') + ' · sent to ' + r.destination) + '"><td><input type="checkbox" data-ev="' + esc(r.name) + '"' + (on ? ' checked' : '') + ' style="width:22px;height:22px"></td>' +
        '<td style="font-weight:700">' + esc(r.name) + '</td><td>' + (r.sends.length ? esc(r.sends.join(' · ')) : '<span class="c-dim">no parameters</span>') + '</td><td>' + notes.join('<br>') + '</td></tr>';
    });
    h += '</tbody></table></div>';
    if (c.toCheck.length) {
      h += '<div class="card"><span class="t">Values from the game code still to check</span><span class="cap">Each one was copied from the game code. Compare it with what the game should do; if it is right, tick Looks right. To change a value, use the phone’s Expected results or the sheet.</span>';
      c.toCheck.forEach(k => { h += '<label class="okline" style="cursor:pointer;align-items:center"><span><input type="checkbox" data-ok="' + esc(k) + '"' + (S.confirms[k] ? ' checked' : '') + ' style="width:20px;height:20px;vertical-align:middle;margin-right:10px">' + esc(k.replace('.', ' · ')) + '</span><span class="cap">Looks right</span></label>'; });
      h += '</div>';
    }
    if ((c.typed || []).length) h += '<span class="cap">Your own events that the game code does not send: ' + esc(c.typed.map(x => x.name).join(', ')) + '. The code checks list them as not found.</span>';
    const n = changed.length + oks.length;
    if (cur && cur.name === 'pick') h += '<div class="card blue">' + stepsBox(cur) + '</div>';
    else if (n) h += jobButton('pick', 'Save my picks (' + n + ')', 'go', { tested: changed.filter(evTested).map(r => r.name), notTested: changed.filter(r => !evTested(r)).map(r => r.name), confirm: oks });
    else h += '<button class="big" disabled>No changes yet</button>';
    h += '<span class="cap">Saving writes the main copy on this PC (a backup is kept in Builds\\QA\\qatool\\backup), then syncs the sheet and the phone. The list comes from the code checks (game commit ' + esc(c.gameCommit || '?') + ').</span>';
    if (lp && lp.result) h += resultBox(lp, 'Saved');
    return h;
  }
  async function loadCatalog() { try { S.catalog = await api('/api/catalog'); } catch (e) { showClosed(); } }

  // ---------------------------------------------------------------- Test cases (WP-AUTO step 4b-b, SIGNATURE_INDEX 19)
  // S.cases: /api/testcases; S.caseEdit: the form ({original, id, title, fixture, idTouched, steps [{verb, arg, expects [{event,
  // param, kind, a, b, c, note}]}]}), null = the list. Nothing is written until Save.
  const START_WORDS = [['level_N_first_play', 'a level played for the first time (the level Home is on)'], ['fresh_install', 'a fresh install (level 1, tutorials not done)'], ['', 'the game as it is']];
  const stepWord = v => (W.stepWords.find(s => s[0] === v) || [v, v])[1];
  function caseLine(c) { return (c.steps || []).map(s => { const p = String(s.action || '').split(/\s+/); return stepWord(p[0]) + (p[1] ? ' ' + p[1] : ''); }).join(' · '); }
  function toEdit(c) {
    return { original: c ? c.id : '', id: c ? c.id : '', title: c ? (c.title || '') : '', fixture: c ? (c.fixture || '') : 'level_N_first_play', idTouched: !!c,
      steps: c ? (c.steps || []).map(s => { const p = String(s.action || '').trim().split(/\s+/);
        return { verb: p[0], arg: p.slice(1).join(' '), expects: (s.expects || []).map(x => { const r = W.parseRule(x.rule);
          return { event: x.event || '', param: x.param || '', kind: W.ruleKinds.some(k => k[0] === r.k) ? r.k : 'Raw', a: r.k === 'Raw' ? x.rule : Array.isArray(r.a) ? r.a.join(', ') : (r.a || ''), b: r.b || '', c: r.c || '', note: x.note || '' }; }) }; })
        : [{ verb: 'level.load', arg: 'N', expects: [] }] };
  }
  function fromEdit(e) {
    return { id: e.id.trim(), title: e.title.trim(), fixture: e.fixture, steps: e.steps.map(s => ({ action: (s.verb + (String(s.arg).trim() ? ' ' + String(s.arg).trim() : '')),
      expects: s.expects.map(x => ({ event: x.event, param: x.param, rule: W.buildRule(x.kind, x.a, x.b, x.c), note: x.note })) })) };
  }
  // the checks as typed: the same ones the save job makes on the PC
  function caseProblems(e) {
    const d = S.cases || { events: [], cases: [] }, out = [], ev = {};
    d.events.forEach(x => { ev[x.name] = x.params.map(p => p.name); });
    if (!/^[A-Za-z0-9][A-Za-z0-9_-]{0,39}$/.test(e.id.trim())) out.push('Id: letters, digits, - or _, up to 40 (e.g. S6-magnifier).');
    else if (e.id.trim() !== e.original && d.cases.some(c => c.id === e.id.trim())) out.push('There is already a test case ' + e.id.trim() + ': choose another id.');
    if (!e.title.trim()) out.push('Give the test case a name.');
    if (!e.steps.length) out.push('Add at least one step.');
    let prev = '';
    e.steps.forEach((s, i) => {
      const n = 'Step ' + (i + 1) + ': ', a = String(s.arg).trim();
      if (s.verb === 'level.load' && !/^(N|\d+)$/.test(a)) out.push(n + 'start a level needs N or a level number.');
      if (s.verb === 'wait' && !/^\d+$/.test(a)) out.push(n + 'wait needs a number of seconds.');
      if (s.verb === 'app.focus' && prev !== 'app.unfocus') out.push(n + 'Come back must come right after Leave the app.');
      if (prev === 'app.unfocus' && s.verb !== 'app.focus') out.push(n + 'after Leave the app, the next step must be Come back.');
      s.expects.forEach(x => {
        if (!ev[x.event]) out.push(n + 'pick an event from your Tracking events.');
        else if (x.param && ev[x.event].indexOf(x.param) < 0) out.push(n + x.event + ' has no parameter ' + x.param + '.');
        const boxes = (W.ruleKinds.find(k => k[0] === x.kind) || [0, 0, []])[2];
        if (boxes.length && x.kind !== 'Between' && x.kind !== 'SameAsEvent' && !String(x.a).trim()) out.push(n + 'type the expected value (' + boxes[0].toLowerCase() + ').');
        if (x.kind === 'SameAsEvent' && !(String(x.a).trim() && String(x.c).trim())) out.push(n + 'same as an earlier event needs its event and parameter.');
      });
      prev = s.verb;
    });
    if (prev === 'app.unfocus') out.push('The last step is Leave the app: add Come back after it.');
    return out;
  }
  // ---------------------------------------------------------------- guides on the forms (owner 2026-10-20: "I'm stuck choosing Exactly or a pattern")
  const hint = (text, indent) => text ? '<span class="cap" style="display:block;margin:4px 0 0 ' + (indent || 0) + 'px;color:var(--text2)">' + esc(text) + '</span>' : '';
  // under a picked kind: what it means, when to choose it, an example
  function kindHint(kind, indent) {
    const k = W.ruleHelp[kind]; if (!k) return '';
    return '<span class="cap" style="display:block;margin:4px 0 0 ' + (indent || 0) + 'px;color:var(--text2)"><b>' + esc((W.ruleKinds.find(r => r[0] === kind) || [0, kind])[1]) + ':</b> ' + esc(k[0] + ' ' + k[1]) + ' <i>Example: ' + esc(k[2]) + '</i></span>';
  }
  const guideBox = (title, body) => '<details class="card" data-guide="1" style="gap:6px"' + (S.guideOpen ? ' open' : '') + '><summary style="cursor:pointer;font-weight:700">' + esc(title) + '</summary><div style="display:flex;flex-direction:column;gap:8px;margin-top:8px">' + body + '</div></details>';
  const rows2 = (head, list) => '<table style="width:100%"><thead><tr><th style="text-align:left;width:38%">' + esc(head[0]) + '</th><th style="text-align:left">' + esc(head[1]) + '</th></tr></thead><tbody>' + list.map(r => '<tr><td>' + esc(r[0]) + '</td><td>' + esc(r[1]) + '</td></tr>').join('') + '</tbody></table>';
  function guideTracking() {
    return guideBox('How to fill in a tracking test case (open me)',
      '<span>A test case is a little play script: the steps the phone does, and under each step the events the game must send then, with the value each parameter must have.</span>' +
      '<span><b>1. Name and start.</b> Give it a name you will recognise in reports. “A level played for the first time” is the usual start; “a fresh install” when you test the very first play; “the game as it is” keeps your progress.</span>' +
      '<span><b>2. Steps.</b> Pick what the phone does, in order: usually Start a level first, then Win, Use a booster, Back to Home… The line under each step says what it does.</span>' +
      '<span><b>3. Expected events.</b> Under the step that makes the game send something, + Expected event: pick the event, then the parameter (or “the event itself” to check only that it comes, or that it does not), then how to judge the value:</span>' +
      rows2(['If…', 'choose'], W.rulePick) +
      '<span>Not sure? Use <b>Exactly</b> when your tracking plan names one value, <b>One of</b> when it lists a few. Leave a parameter out to let your Tracking events judge it as usual (every parameter of the event is still checked against them).</span>' +
      rows2(['Kind', 'Means · example'], W.ruleKinds.filter(k => W.ruleHelp[k[0]]).map(k => [k[1], W.ruleHelp[k[0]][0] + ' Example: ' + W.ruleHelp[k[0]][2]])));
  }
  function guideProgress() {
    return guideBox('How to fill in a saved progress case (open me)',
      '<span>The phone opens a level, plays part of it, leaves it, comes back, and checks that the level is still as it was (or as you say).</span>' +
      rows2(['Box', 'What to write'], [
        ['Level', 'N = level 1, never played (the usual choice); or a level number.'],
        ['Find fossils · Mark X · Lose hearts', 'How much is played before leaving. Keep at least one fossil hidden and one heart left: finding them all wins the level, losing every heart ends it.'],
        ['Then it leaves by', 'Back to Home: the phone does it alone. Leave the app / Close the game: the PC does it during a run from the QA Tool (a person in Assisted mode); otherwise the case is Skipped.'],
        ['Away seconds', 'How long it stays away. Empty = Test settings (5 s). Try 30 or 60 for a long break.'],
        ['Level / Hearts / Fossils found after', 'Leave EMPTY to mean “the same as just before leaving” (the normal expectation). Type a number only when the game should change it, e.g. Hearts after 2 if hearts should refill.'],
        ['Board', 'Every cell as before (normal), or not compared (when the game is allowed to redraw it).'],
        ['game_start', 'Not sent: the level goes on (normal). Sent: the level should start again (for example after closing the game, if that is the rule).'],
      ]));
  }
  function guideLevel() {
    return guideBox('How to fill in a level case (open me)',
      '<span>The phone sets the game to your level, plays it, and checks the facts you list, each at its moment. Every value is yours: take it from the game design, never from the running game.</span>' +
      rows2(['When', 'Means'], WHEN_WORDS.map(w => [w[1], LC_WHEN_HELP[w[0]]])) +
      rows2(['Expected', 'Choose it when · example'], LC_KIND_HELP) +
      '<span>A popup (chapter reward, win popup, coming soon notice) is only <b>shows</b> or <b>does not show</b>. Numbers are read the moment you pick: board size and hearts when the level opened, boosters and chapter after the reward is claimed.</span>');
  }
  const LC_WHEN_HELP = { 'opened': 'the level is on screen, before any move: board size, fossils, hearts', 'won': 'the win popup is up: the saved level has moved on', 'home after win': 'back on Home after the win: a chapter reward popup shows here', 'reward claimed': 'after Claim on the reward: the boosters and the chapter have changed' };
  const LC_KIND_HELP = [['Exactly', 'one right number. Board size · Exactly 6'], ['One of', 'any of a few numbers. Board size · One of 6, 7'], ['Between', 'a number within limits; leave a box empty for “or more / or less”. Hearts · Between 1 and 2'],
    ['More than at the start by', 'it must grow by this much from its value on Home before the level. Hint · More by 1 (a reward gives one)'], ['Less than at the start by', 'it must drop by this much. Hearts · Less by 1'],
    ['Anything except', 'any number but this one. Chapter · Anything except 3'], ['shows / does not show', 'for popups only. Chapter reward · shows']];
  const LC_KIND_LINE = { Exactly: 'Exactly: one right number.', OneOf: 'One of: any of the numbers you list, separated by commas.', Between: 'Between: within the limits; an empty box means no limit on that side.', More: 'More than at the start by: compared with its value on Home before the level opened.', Less: 'Less than at the start by: compared with its value on Home before the level opened.', Not: 'Anything except: every number but this one.', Shows: 'Shows: the popup must come (waited for up to the win popup time limit).', NotShown: 'Does not show: watched for 3 seconds; it must not come.' };

  // ---------------------------------------------------------------- the side panel: help for the box you are on (owner 2026-10-20)
  // S.helpPath: the data-cf path of the box last focused ('' = the overview). Examples with a Use button fill that box.
  const RULE_EXAMPLES = {
    Exactly: [['classic', 'game_mode'], ['1', 'attempts on the first try'], ['broom', 'virtual_currency_name of the hint booster'], ['out of lives', 'lose_cause']],
    OneOf: [['0, 1', 'context, level_abandoned'], ['source, sink', 'flow_type'], ['broom, magnifying', 'virtual_currency_name']],
    Between: [['0|', '0 or more (balance)'], ['1|', '1 or more (attempts)'], ['1|120', 'between 1 and 120 (time_spent in seconds)']],
    SameAsGame: [['level', 'the level being played'], ['hearts', 'hearts left'], ['booster.hint', 'hint boosters left'], ['booster.magnifier', 'magnifiers left'], ['chapter', 'the chapter'], ['fossils.unlocked', 'fossils found'], ['fossils.total', 'fossils in the level']],
    SameAsEvent: [['game_start||ID', 'the ID of the last game_start'], ['game_start|1|level_id', 'level_id of game_start in step 1']],
    Except: [['-1', 'anything but -1']],
    Pattern: [['^[0-9]+$', 'digits only'], ['^-?[0-9]+$', 'a whole number, maybe negative'], ['^[0-9]{3}$', 'exactly 3 digits'], ['^lv_', 'starts with lv_'], ['_ad$', 'ends with _ad'], ['booster', 'contains booster'], ['^[a-z_]+$', 'small letters and _ only'], ['^[0-9]{4}-[0-9]{2}-[0-9]{2}$', 'a date like 2026-10-20']],
    Raw: [['=5', 'exactly 5'], ['in:0|1', '0 or 1'], ['range:0..', '0 or more']],
  };
  const PATTERN_SYMBOLS = [['^', 'the value starts here'], ['$', 'the value ends here'], ['[0-9]', 'one digit'], ['[a-z]', 'one small letter'], ['+', 'the thing before, once or more'], ['*', 'the thing before, any number of times'], ['?', 'the thing before is optional'], ['{3}', 'the thing before, exactly 3 times'], ['|', 'or'], ['( )', 'groups things'], ['.', 'any one character'], ['\\.', 'a real dot']];
  const guideLink = (sec, words) => '<a href="#guide/' + sec + '">' + esc(words || 'More in the guide') + '</a>';
  function panelFor() {
    const e = S.caseEdit, p = String(S.helpPath || '').split('.'), kind = S.caseKind;
    const box = (title, body) => '<span class="t">' + esc(title) + '</span>' + body;
    const para = s => '<span style="display:block">' + s + '</span>';
    const uses = (path, list) => '<div style="display:flex;flex-direction:column;gap:6px">' + list.map(x => '<div style="display:flex;gap:8px;align-items:center"><button class="tog" data-use="' + esc(path + '|' + x[0]) + '">Use</button><span><code>' + esc(x[0].replace(/\|/g, x[0].indexOf('|') === x[0].length - 1 ? ' and (empty)' : ' · ')) + '</code> ' + esc(x[1]) + '</span></div>').join('') + '</div>';
    const kindPanel = (base, k) => {
      const h = W.ruleHelp[k] || ['', '', ''];
      let s = box((W.ruleKinds.find(r => r[0] === k) || [0, k])[1], para(esc(h[0])) + para(esc(h[1])) + para('<i>Example: ' + esc(h[2]) + '</i>'));
      if (RULE_EXAMPLES[k]) s += '<span class="cap">Tap Use to put it in the box:</span>' + uses(base, RULE_EXAMPLES[k]);
      if (k === 'Pattern') {
        s += '<span class="t">How a pattern works</span>' + para('It describes the <b>shape</b> of the value. Put <code>^</code> at the start and <code>$</code> at the end when the whole value must have that shape.') +
          '<div class="tbox"><table><tbody>' + PATTERN_SYMBOLS.map(x => '<tr><td><code>' + esc(x[0]) + '</code></td><td>' + esc(x[1]) + '</td></tr>').join('') + '</tbody></table></div>' +
          '<span class="t">Try it</span><input type="text" id="tryre" placeholder="type a value the game might send" style="width:100%"><span id="tryres" class="cap">Type a value: it says whether your pattern matches it.</span>';
      }
      if (k === 'NotSent') s += para('Pick the parameter to check that one value is missing, or <b>the event itself</b> to check that the whole event does not come in this step.');
      return s + guideLink('2-5-every-kind-with-examples');
    };
    const intro = () => box('Help for the box you are on', para('Tap or click any box in the form: this panel explains it, with examples you can put in with one tap.') +
      para('New here? Start from an example (below the list of cases), change what differs, and save.')) + guideLink('1-which-kind-of-test-case', 'Open the full guide');
    if (!e) return intro();
    if (kind === 'rule') return box('Game rules', para('Pick the <b>feature</b> (what changes) and <b>when</b> (what happens), then how the value changes and which readings must agree.') +
      para('<b>On screen</b>: the number or icons drawn. <b>In the save</b>: the game data now. <b>Stored</b>: what is written to the phone (some values only when you leave the app or end the level). <b>In the event</b>: e.g. bi_resource_event balance.') +
      para('Example: Hint · a hint used · goes down by 1 · on screen, in the save, in the event.')) + guideLink('5-game-rules');
    if (kind === 'tracking') {
      if (p[0] === 'title' || p[0] === 'id') return box('Name and id', para('The name is how reports call the case: write what a person does, e.g. <i>Use the hint booster at level 5</i>. The id is made from it; letters, digits, - and _.')) + guideLink('2-1-name-id-and-start');
      if (p[0] === 'fixture') return box('Start from', para('<b>A level played for the first time</b>: almost always. <b>A fresh install</b>: the very first play or a tutorial. <b>The game as it is</b>: your progress untouched (you set it up by hand).')) + guideLink('2-1-name-id-and-start');
      if (p[0] === 's' && (p[2] === 'verb' || p[2] === 'arg')) {
        const s = e.steps[+p[1]] || {};
        return box('Step: ' + ((W.stepWords.find(x => x[0] === s.verb) || [0, s.verb])[1]), para(esc(W.stepHelp[s.verb] || '')) +
          (s.verb === 'level.load' ? para('<b>N is only for this box.</b> In an expected value, use <i>Same as the game shows: level</i> instead.') : '')) + guideLink('2-2-steps');
      }
      if (p[0] === 's' && p[2] === 'e') {
        const x = (e.steps[+p[1]] || { expects: [] }).expects[+p[3]] || {};
        if (p[4] === 'event' || p[4] === 'param') return box('Event and parameter', para('Pick the event this step makes the game send, then the parameter whose value you check. <b>The event itself</b> checks only that the event comes (or, with Not sent, that it does not).') +
          para('You don’t need a row for every parameter: all of them are still checked against your Tracking events. Add rows only for what is special at this step.')) + guideLink('2-3-expected-events');
        if (p[4] === 'note') return box('Note', para('Optional: why you expect this, e.g. <i>tracking plan row 12</i>. Shown in the report.'));
        return kindPanel('s.' + p[1] + '.e.' + p[3], x.kind);
      }
      return intro();
    }
    if (kind === 'progress') {
      const help = {
        title: ['Name and id', 'How reports call it, e.g. <i>Close the game after finding 2 fossils</i>.'],
        id: ['Name and id', 'Made from the name; starts with a letter.'],
        level: ['Level', '<b>N</b> = level 1, never played (the usual choice), or a level number.'],
        fossils: ['Find fossils', 'Fossils found before leaving. Keep at least one hidden: finding them all wins the level.'],
        marks: ['Mark X', 'X marks placed before leaving.'],
        hearts: ['Lose hearts', 'Hearts lost with wrong taps before leaving. Keep at least one: losing all ends the level.'],
        leave: ['Then it leaves by', '<b>Back to Home</b>: the phone alone. <b>Leave the app</b> / <b>Close the game</b>: done for real by the PC during a run from the QA Tool, or by a person in Assisted mode; with nobody to help the case is Skipped.'],
        awaySec: ['Away seconds', 'How long it stays away. Empty = Test settings (5 s). Try 30 or 60 for a long break.'],
        levelAfter: ['What must come back', '<b>Leave it empty</b> = the same as just before leaving (the normal expectation). Type a number only if the game should change it.'],
        heartsAfter: ['What must come back', '<b>Leave it empty</b> = the same hearts as before leaving. A number only if hearts should refill or drop.'],
        fossilsAfter: ['What must come back', '<b>Leave it empty</b> = the same fossils found as before leaving.'],
        board: ['Board', '<b>Every cell as before</b> (normal) or <b>not compared</b> when the game may redraw it.'],
        gameStart: ['game_start', '<b>Not sent</b>: the level goes on (normal). <b>Sent</b>: the level should start over.'],
        note: ['Note', 'Optional: why, e.g. <i>design doc: progress is kept 24 h</i>.'],
      }[p[0]];
      return help ? box(help[0], para(help[1])) + guideLink('3-saved-progress-cases') : intro();
    }
    if (p[0] === 'title' || p[0] === 'id' || p[0] === 'level') return box('Name, id and level', para('A name like <i>Level 12 has a 6×6 board</i>, and the level the phone sets the game to.')) + guideLink('4-level-cases');
    if (p[0] === 'k') {
      const x = e.checks[+p[1]] || {};
      if (p[2] === 'when') return box('When', WHEN_WORDS.map(w => para('<b>' + esc(w[1]) + '</b>: ' + esc(LC_WHEN_HELP[w[0]]))).join('')) + guideLink('4-level-cases');
      if (p[2] === 'check') return box('What to check', para('Numbers: board size, fossils, fossils found, hearts, hint, magnifier, chapter, level. Popups: win popup, chapter reward, coming soon notice.') +
        para('Read at the moment you picked: board size and hearts when the level opened; boosters and chapter after the reward is claimed.')) + guideLink('4-level-cases');
      if (p[2] === 'note') return box('Note', para('Optional: where the value comes from, e.g. <i>Level_sizes</i>.'));
      const k = isPopup(x.check) ? (x.kind === 'NotShown' ? 'NotShown' : 'Shows') : x.kind;
      const lc = { Exactly: [['6', 'board size 6 (6×6)'], ['2', 'hearts']], OneOf: [['6, 7', 'board size 6 or 7']], Between: [['1|2', 'between 1 and 2']], More: [['1', 'one more (a reward gives 1)']], Less: [['1', 'one less']], Not: [['3', 'anything but 3']] }[k];
      return box('Expected', para(esc(LC_KIND_LINE[k] || ''))) + (lc ? '<span class="cap">Tap Use to put it in the box:</span>' + uses('k.' + p[1], lc) : '') + guideLink('4-level-cases');
    }
    return intro();
  }
  // the form on the left, the panel on the right (below it on a narrow window)
  // (qa.css .formside: the form takes the room, the panel keeps 420 px; below the form on a narrow window)
  const withPanel = form => '<div class="formside"><div class="form">' + form + '</div><aside class="card helppanel" id="helppanel">' + panelFor() + '</aside></div>';
  // "Use": fills the box(es) of an example; Between and Same as an earlier event fill several
  function useExample(spec) {
    const i = spec.indexOf('|'), base = spec.slice(0, i), parts = spec.slice(i + 1).split('|'), set = S.caseKind === 'tracking' ? caseSet : kindSet;
    ['a', 'b', 'c'].forEach((k, n) => { if (n < parts.length) set(base + '.' + k, parts[n]); });
  }
  // ---------------------------------------------------------------- examples to start from (owner 2026-10-20)
  const EXAMPLES = {
    tracking: [
      { title: 'Start a level: the basics', fixture: 'level_N_first_play', steps: [{ action: 'level.load N', expects: [{ event: 'game_start', param: 'game_mode', rule: '=classic' }, { event: 'game_start', param: 'level_id', rule: '=state.level' }, { event: 'game_start', param: 'attempts', rule: '=1' }, { event: 'game_start', param: 'ID', rule: 'uuid' }] }] },
      { title: 'Use the hint booster', fixture: 'level_N_first_play', steps: [{ action: 'level.load 5', expects: [{ event: 'game_start', param: 'level_id', rule: '=5' }] }, { action: 'booster.use hint', expects: [{ event: 'bi_resource_event', param: 'virtual_currency_name', rule: '=broom' }, { event: 'bi_resource_event', param: 'flow_type', rule: '=sink' }, { event: 'bi_resource_event', param: 'balance', rule: 'range:0..' }] }] },
      { title: 'Back to Home and play again', fixture: 'level_N_first_play', steps: [{ action: 'level.load N', expects: [] }, { action: 'home.back', expects: [{ event: 'game_over', param: 'level_abandoned', rule: '=1' }] }, { action: 'level.resume', expects: [{ event: 'game_start', param: '', rule: 'absent' }] }, { action: 'level.win', expects: [{ event: 'game_over', param: 'level_abandoned', rule: '=0' }] }] },
      { title: 'Lose, restart, win', fixture: 'level_N_first_play', steps: [{ action: 'level.load N', expects: [{ event: 'game_start', param: 'attempts', rule: '=1' }] }, { action: 'level.lose', expects: [{ event: 'game_over', param: 'lose_cause', rule: '=out of lives' }] }, { action: 'level.restart', expects: [{ event: 'game_start', param: 'attempts', rule: '=2' }] }, { action: 'level.win', expects: [{ event: 'game_over', param: 'ID', rule: '=event(game_start@3).ID' }] }] },
    ],
    progress: [
      { title: 'Close the game mid-level', level: 'N', fossils: 2, marks: 1, hearts: 1, leave: 'close', awaySec: null, board: 'as before', gameStart: 'not sent' },
      { title: 'A long break outside the app', level: 'N', fossils: 1, marks: 1, hearts: 0, leave: 'app', awaySec: 60, board: 'as before', gameStart: 'not sent' },
    ],
    level: [
      { title: 'Level 12 has a 6×6 board', level: 12, checks: [{ when: 'opened', check: 'board size', expected: '=6' }, { when: 'opened', check: 'hearts', expected: '=2' }] },
      { title: 'Chapter 3 ends at level 23', level: 23, checks: [{ when: 'home after win', check: 'chapter reward', expected: 'shows' }, { when: 'reward claimed', check: 'hint', expected: '+1' }, { when: 'reward claimed', check: 'chapter', expected: '=4' }] },
    ],
    rule: [   // step 4b-e
      { title: 'A hint used: one less, everywhere', feature: 'Hint', when: 'a hint used', change: '-1', readings: 'screen, save, event' },
      { title: 'A wrong tap costs a heart', feature: 'Hearts', when: 'a wrong reveal', change: '-1', readings: 'screen, save' },
      { title: 'A won level moves the level on', feature: 'Level', when: 'a level won', change: '+1', readings: 'screen, save, stored', waitSec: 600 },
    ],
  };
  function examplesRow() {
    return '<span class="cap">Or start from an example (it fills the form; change what differs, then save):</span><div class="row2" style="gap:8px;flex-wrap:wrap">' +
      EXAMPLES[S.caseKind].map((x, i) => '<button class="big plain" data-example="' + i + '">' + esc(x.title) + '</button>').join('') + '</div>';
  }
  function startFromExample(i) {
    const x = JSON.parse(JSON.stringify(EXAMPLES[S.caseKind][i]));
    const e = S.caseKind === 'tracking' ? toEdit(Object.assign({ id: '' }, x)) : kindToEdit(Object.assign({ id: '' }, x));
    e.original = ''; e.idTouched = false; e.title = '';
    S.caseEdit = e;
    (S.caseKind === 'tracking' ? caseSet : kindSet)('title', x.title);
  }

  function casesView() {
    const d = S.cases, cur = busy(), la = last('autotest');
    const lc0 = last('testcase'), lc = lc0 && lc0.result && (lc0.result.kind || 'tracking') !== 'tracking' ? null : lc0;   // step 4b-c: this kind's last save only
    let h = '<div class="phead"><button class="tog back" data-go="#">‹ QA Tool</button><span style="font-size:26px;font-weight:700">Test cases</span></div>';
    if (!d) return h + '<div class="say grey"><span>Reading the test cases…</span></div>';
    // step 4b-c: three kinds of test case, one page
    h += '<div class="row2" style="gap:8px;flex-wrap:wrap">' + CASE_KINDS.map(k => '<button class="tog' + (S.caseKind === k[0] ? ' on' : '') + '" data-casekind="' + k[0] + '">' + esc(k[1]) + ' (' + kindCount(k[0]) + ')</button>').join('') + '<button class="big plain" data-go="#guide" style="margin-left:auto;flex:0 0 280px">Guide: how to write a test case</button></div>';
    if (S.caseKind !== 'tracking') return h + kindView(d);
    h += '<span class="sub" style="color:var(--text3)">Tracking test cases: what the phone does, step by step, and the events each step must send. Saved in your Tracking events like the sheet’s Tracking_scenarios tab; Sync sends them to the sheet and the phone. Run: Tracking events plays every case.</span>';
    const e = S.caseEdit;
    if (!e) {
      h += '<div class="card">';
      d.cases.forEach(c => {
        const busyRun = cur && cur.name === 'autotest';
        h += '<div class="okline" style="align-items:flex-start;gap:12px"><span><b>' + esc(c.title || c.id) + '</b> <span class="cap">' + esc(c.id) + '</span><br><span class="cap">' + esc('Start: ' + (START_WORDS.find(s => s[0] === (c.fixture || '')) || ['', 'the game as it is'])[1] + ' · ' + caseLine(c)) + '</span></span>' +
          '<span class="rowacts"><button class="big plain" data-caseedit="' + esc(c.id) + '">Change</button>' +
          (busyRun ? '' : jobButton('autotest', 'Run it now', 'blue', { suite: 'TRK', testIds: ['TRK-TC-' + c.id] })) +
          '<button class="big danger" data-casedel="' + esc(c.id) + '">Delete</button></span></div>';
      });
      if (!d.cases.length) h += '<span class="sub">No test case yet.</span>';
      h += '<button class="big go" data-casenew="1">New test case</button>' + examplesRow() + '</div>';
      if (cur && (cur.name === 'testcase' || cur.name === 'autotest')) h += '<div class="card blue">' + stepsBox(cur) + '</div>';
      if (lc && lc.result) h += resultBox(lc, lc.result.mode === 'delete' ? 'Deleted' : 'Saved');
      if (la && la.result && la.state === 'done' && la.result.suite === 'TRK') h += '<div class="say ' + (la.result.result === 'PASS' ? 'ok' : 'bad') + '"><b class="h">Tracking events: ' + (la.result.result === 'PASS' ? 'passed' : W.verdict(la.result.result).toLowerCase()) + '</b><span>' + esc(W.when(la.endedUtc)) + '</span></div>' + link(la.result.page, 'Open the report');
      return h;
    }
    // the form
    const fs = h.length;
    const evs = d.events.filter(x => !x.notTested), sel = (path, val, opts) => '<select data-cf="' + path + '">' + opts.map(o => '<option value="' + esc(o[0]) + '"' + (o[0] === val ? ' selected' : '') + '>' + esc(o[1]) + '</option>').join('') + '</select>';
    const box = (path, val, ph, w) => '<input type="text" data-cf="' + path + '" id="cf_' + path.replace(/\./g, '_') + '" value="' + esc(val) + '" placeholder="' + esc(ph || '') + '" style="width:' + (w || 220) + 'px">';
    h += '<div class="card"><span class="t">' + (e.original ? 'Change ' + esc(e.original) : 'New test case') + '</span>' +
      '<label class="field">Name, as the reports show it<input type="text" data-cf="title" id="cf_title" value="' + esc(e.title) + '" placeholder="e.g. Use the magnifier"></label>' +
      '<label class="field">Id (letters, digits, - or _)<input type="text" data-cf="id" id="cf_id" value="' + esc(e.id) + '" placeholder="e.g. S6-magnifier"></label>' +
      '<label class="field">Start from' + sel('fixture', e.fixture, START_WORDS) + '</label></div>' + guideTracking();
    e.steps.forEach((s, i) => {
      const sw = W.stepWords.find(x => x[0] === s.verb) || [s.verb, s.verb, ''];
      h += '<div class="card"><div class="okline" style="align-items:center"><b>Step ' + (i + 1) + '</b><span style="display:flex;gap:6px">' +
        (i ? '<button class="tog" data-stepmove="' + i + ':-1">Up</button>' : '') + (i < e.steps.length - 1 ? '<button class="tog" data-stepmove="' + i + ':1">Down</button>' : '') +
        '<button class="tog" data-stepdel="' + i + '">Remove</button></span></div>' +
        '<div class="row2" style="gap:10px;align-items:center;flex-wrap:wrap">' + sel('s.' + i + '.verb', s.verb, W.stepWords.map(x => [x[0], x[1]])) +
        (sw[2] === 'booster' ? sel('s.' + i + '.arg', s.arg, [['', 'the first one']].concat(d.boosters.map(b => [b, b]))) : sw[2] ? box('s.' + i + '.arg', s.arg, sw[2], 260) : '') + '</div>' + hint(W.stepHelp[s.verb], 0);
      s.expects.forEach((x, j) => {
        const ev = d.events.find(v => v.name === x.event), p = 's.' + i + '.e.' + j + '.';
        const kind = W.ruleKinds.find(k => k[0] === x.kind) || W.ruleKinds[0];
        h += '<div class="row2" style="gap:8px;align-items:center;flex-wrap:wrap;margin:6px 0 0 18px"><span class="cap">sends</span>' +
          sel(p + 'event', x.event, [['', 'pick an event']].concat(evs.map(v => [v.name, v.name]))) +
          sel(p + 'param', x.param, [['', 'the event itself']].concat((ev ? ev.params : []).map(q => [q.name, q.name]))) +
          sel(p + 'kind', x.kind, W.ruleKinds.map(k => [k[0], k[1]])) +
          kind[2].map((label, bi) => box(p + ['a', 'b', 'c'][bi], x[['a', 'b', 'c'][bi]], label, 170)).join('') +
          box(p + 'note', x.note, 'note (optional)', 160) + '<button class="tog" data-expdel="' + i + ':' + j + '">Remove</button></div>' + kindHint(x.kind, 18);
      });
      h += '<button class="tog" data-expadd="' + i + '" style="margin:8px 0 0 18px">+ Expected event</button></div>';
    });
    h += '<button class="tog" data-stepadd="1">+ Step</button>';
    const probs = caseProblems(e);
    h += '<div id="casechecks">' + checksHtml(probs) + '</div>';
    if (cur && cur.name === 'testcase') h += '<div class="card blue">' + stepsBox(cur) + '</div>';
    else h += '<div class="row2" style="gap:10px"><button class="big go" data-casesave="1"' + (probs.length ? ' disabled' : '') + '>Save the test case</button><button class="big" data-casecancel="1">Cancel</button></div>';
    h += '<span class="cap">Saving keeps a backup of the main copy (Builds\\QA\\qatool\\backup), writes the case into your Tracking events, then syncs the sheet and the phone. Only the steps the phone can do by itself are offered; watching an ad or buying needs a Live Check.</span>';
    if (lc && lc.result && lc.state !== 'done') h += resultBox(lc);
    h = h.slice(0, fs) + withPanel(h.slice(fs));   // owner 2026-10-20: help for the box you are on
    return h;
  }
  function checksHtml(p) { return p.length ? '<div class="say warn"><b class="h">To fix before saving</b>' + p.map(x => '<span>' + esc(x) + '</span>').join('') + '</div>' : '<div class="say ok"><span>' + (S.caseKind === 'tracking' ? 'Ready to save: every step and expected event checks out.' : 'Ready to save: every value checks out.') + '</span></div>'; }
  // a form edit: data-cf = "title", "s.0.verb", "s.1.e.0.kind", ...
  function caseSet(path, v) {
    const e = S.caseEdit, k = path.split('.');
    if (k[0] === 's') { const s = e.steps[+k[1]]; if (k[2] === 'e') { const x = s.expects[+k[3]]; x[k[4]] = v; if (k[4] === 'event') x.param = ''; if (k[4] === 'kind') { x.a = ''; x.b = ''; x.c = ''; } } else { s[k[2]] = v; if (k[2] === 'verb') s.arg = v === 'level.load' ? 'N' : v === 'wait' ? '5' : ''; } }
    else { e[k[0]] = v; if (k[0] === 'id') e.idTouched = true; if (k[0] === 'title' && !e.idTouched && !e.original) e.id = 'S' + ((S.cases.cases.length || 0) + 1) + '-' + v.trim().toLowerCase().replace(/[^a-z0-9]+/g, '-').replace(/^-|-$/g, '').slice(0, 30); }
  }
  async function loadCases() { try { S.cases = await api('/api/testcases'); } catch (e) { showClosed(); } }

  // ---------------------------------------------------------------- Saved progress cases and Level cases (WP-AUTO step 4b-c, SIGNATURE_INDEX 20)
  // S.caseKind: tracking | progress | level. The form mirrors the sheet's row (Saved_progress_cases) or rows (Level_cases);
  // the checks as typed are the ones the save job makes on the PC (SpecLib Test-ResumeCase, Test-LevelCaseCheck).
  const CASE_KINDS = [['tracking', 'Tracking'], ['progress', 'Saved progress'], ['level', 'Level'], ['rule', 'Game rules']];
  const KIND = {
    progress: { key: 'resumeCases', suite: 'REG', prefix: 'REG-RC-', run: 'Saved progress', tab: 'Saved_progress_cases', word: 'saved progress case',
      intro: 'Saved progress cases: play part of a level, leave it (Back to Home, leave the app, or close the game), and check what comes back. An empty “after” value means: the same as just before leaving. Saved in your Levels expected results like the sheet’s Saved_progress_cases tab; Run: Saved progress plays every case.' },
    level: { key: 'levelCases', suite: 'LVL', prefix: 'LVL-TC-', run: 'Every level', tab: 'Level_cases', word: 'level case',
      intro: 'Level cases: a level’s own facts (its board size, the chapter reward after it, …), each checked at its moment. Saved in your Levels expected results like the sheet’s Level_cases tab; Run: Every level plays every case.' },
    // step 4b-e (SIGNATURE_INDEX 22): a game rule is judged in a Live Check watching Game rules, not in an automatic run
    rule: { key: 'gameRules', suite: null, tab: 'Game_rules', word: 'game rule',
      intro: 'Game rules: when something happens in the game (a hint used, a wrong tap, a level won…), how a value must change, and which readings must agree: the number on screen, the save, the copy stored on the phone, the tracking event. Saved in your Levels expected results like the sheet’s Game_rules tab. They are judged while you play: start Check while I play and tick Game rules.' },
  };
  const LEAVE_WORDS = [['home', 'Back to Home (the phone does it alone)'], ['app', 'Leave the app and come back (the PC or a person)'], ['close', 'Close the game and open it again (the PC or a person)']];
  const WHEN_WORDS = [['opened', 'when the level has opened'], ['won', 'when it is won (the win popup)'], ['home after win', 'on Home after the win'], ['reward claimed', 'after the reward is claimed']];
  const NUM_KINDS = [['Exactly', 'Exactly'], ['OneOf', 'One of'], ['Between', 'Between'], ['More', 'More than at the start by'], ['Less', 'Less than at the start by'], ['Not', 'Anything except']];
  function kindCount(k) { const d = S.cases || {}; return k === 'tracking' ? (d.cases || []).length : (d[KIND[k].key] || []).length; }
  const isPopup = w => ((S.cases && S.cases.levelFacts) || []).some(f => f.word === w && f.popup);
  function lcBuild(x) {
    if (isPopup(x.check)) return x.kind === 'NotShown' ? 'not shown' : 'shows';
    const a = String(x.a).trim(), b = String(x.b).trim();
    switch (x.kind) {
      case 'OneOf': return 'in:' + a.split(',').map(s => s.trim()).filter(s => s).join('|');
      case 'Between': return 'range:' + a + '..' + b;
      case 'More': return '+' + a;
      case 'Less': return '-' + a;
      case 'Not': return '!=' + a;
      default: return '=' + a;
    }
  }
  function lcParse(exp) {
    const e = String(exp || '').trim(); let m;
    if (e === 'shows') return { kind: 'Shows', a: '', b: '' };
    if (e === 'not shown') return { kind: 'NotShown', a: '', b: '' };
    if ((m = /^\+(\d+)$/.exec(e))) return { kind: 'More', a: m[1], b: '' };
    if ((m = /^-(\d+)$/.exec(e))) return { kind: 'Less', a: m[1], b: '' };
    if (e.startsWith('in:')) return { kind: 'OneOf', a: e.slice(3).split('|').join(', '), b: '' };
    if ((m = /^range:(-?[\d.]*)\.\.(-?[\d.]*)$/.exec(e))) return { kind: 'Between', a: m[1], b: m[2] };
    if (e.startsWith('!=')) return { kind: 'Not', a: e.slice(2), b: '' };
    return { kind: 'Exactly', a: e.replace(/^=/, ''), b: '' };
  }
  const blankNum = v => v === null || v === undefined ? '' : String(v);
  function kindToEdit(c) {
    if (S.caseKind === 'rule') return ruleToEdit(c);
    if (S.caseKind === 'progress') return { original: c ? c.id : '', id: c ? c.id : '', title: c ? c.title || '' : '', idTouched: !!c, level: c ? String(c.level || 'N') : 'N',
      fossils: c ? blankNum(c.fossils) : '1', marks: c ? blankNum(c.marks) : '1', hearts: c ? blankNum(c.hearts) : '1', leave: c ? c.leave || 'home' : 'home', awaySec: c ? blankNum(c.awaySec) : '',
      levelAfter: c ? blankNum(c.levelAfter) : '', heartsAfter: c ? blankNum(c.heartsAfter) : '', fossilsAfter: c ? blankNum(c.fossilsAfter) : '', board: c ? c.board || 'as before' : 'as before', gameStart: c ? c.gameStart || 'not sent' : 'not sent', note: c ? c.note || '' : '' };
    return { original: c ? c.id : '', id: c ? c.id : '', title: c ? c.title || '' : '', idTouched: !!c, level: c ? String(c.level || '') : '',
      checks: c ? (c.checks || []).map(k => Object.assign({ when: k.when || 'opened', check: k.check || '', note: k.note || '' }, lcParse(k.expected))) : [{ when: 'opened', check: '', kind: 'Exactly', a: '', b: '', note: '' }] };
  }
  function kindFromEdit(e) {
    if (S.caseKind === 'rule') return ruleFromEdit(e);
    if (S.caseKind === 'progress') { const o = {}; ['id', 'title', 'level', 'fossils', 'marks', 'hearts', 'leave', 'awaySec', 'levelAfter', 'heartsAfter', 'fossilsAfter', 'board', 'gameStart', 'note'].forEach(k => o[k] = String(e[k]).trim()); return o; }
    return { id: e.id.trim(), title: e.title.trim(), level: e.level.trim(), checks: e.checks.map(x => ({ when: x.when, check: x.check, expected: lcBuild(x), note: x.note })) };
  }
  function kindProblems(e) {
    if (S.caseKind === 'rule') return ruleProblems(e);
    const d = S.cases || {}, list = d[KIND[S.caseKind].key] || [], out = [], whole = v => /^\d+$/.test(String(v).trim());
    if (!/^[A-Za-z][A-Za-z0-9_-]{0,39}$/.test(e.id.trim())) out.push('Id: starts with a letter; letters, digits, - or _, up to 40 (e.g. ' + (S.caseKind === 'progress' ? 'R1-close' : 'L12-size') + ').');
    else if (e.id.trim() !== e.original && list.some(c => c.id === e.id.trim())) out.push('There is already a case ' + e.id.trim() + ': choose another id.');
    if (!e.title.trim()) out.push('Give the case a name.');
    if (S.caseKind === 'progress') {
      if (!/^(N|[1-9]\d*)$/.test(e.level.trim())) out.push('Level: N (level 1, never played) or a level number.');
      [['fossils', 'Find fossils'], ['marks', 'Mark X'], ['hearts', 'Lose hearts']].forEach(k => { if (!whole(e[k[0]])) out.push(k[1] + ': a whole number, 0 or more.'); });
      if (String(e.awaySec).trim() && !(whole(e.awaySec) && +e.awaySec >= 1 && +e.awaySec <= 120)) out.push('Away seconds: 1 to 120, or empty.');
      [['levelAfter', 'Level after'], ['heartsAfter', 'Hearts after'], ['fossilsAfter', 'Fossils after']].forEach(k => { if (String(e[k[0]]).trim() && !whole(e[k[0]])) out.push(k[1] + ': a whole number, or empty (= as before leaving).'); });
      return out;
    }
    if (!/^[1-9]\d*$/.test(e.level.trim())) out.push('Level: a level number.');
    if (!e.checks.length) out.push('Add at least one fact to check.');
    const words = (d.levelFacts || []).map(f => f.word);
    e.checks.forEach((x, i) => {
      const n = 'Fact ' + (i + 1) + ': ';
      if (words.indexOf(x.check) < 0) out.push(n + 'pick what to check.');
      else if (!isPopup(x.check)) {
        if (x.kind === 'Between' ? !(String(x.a).trim() || String(x.b).trim()) : !String(x.a).trim()) out.push(n + 'type the expected value.');
        if ((x.kind === 'More' || x.kind === 'Less') && !whole(x.a)) out.push(n + 'more or less by a whole number.');
      }
      if (x.when === 'reward claimed' && !(d.levelFacts || []).some(f => f.claim)) out.push(n + 'this game has no reward popup to claim.');
    });
    return out;
  }
  function kindLine(c) {
    if (S.caseKind === 'rule') return [c.feature, c.when, c.change, c.readings || 'every reading it has', c.waitSec ? 'wait ' + c.waitSec + ' s' : '', c.topic ? 'topic ' + c.topic : 'no topic (Other events)'].filter(Boolean).join(' · ');
    if (S.caseKind === 'progress') {
      const after = [['levelAfter', 'level'], ['heartsAfter', 'hearts'], ['fossilsAfter', 'fossils found']].filter(k => c[k[0]] !== null && c[k[0]] !== undefined).map(k => k[1] + ' ' + c[k[0]]);
      return 'Level ' + c.level + ' · ' + c.fossils + ' fossil(s), ' + c.marks + ' X, ' + c.hearts + ' heart(s) lost · ' + (LEAVE_WORDS.find(l => l[0] === c.leave) || [0, c.leave])[1].replace(/ \(.*\)$/, '') +
        (c.awaySec ? ', ' + c.awaySec + ' s away' : '') + ' · then ' + (after.length ? after.join(', ') : 'as before') + (c.board === 'any' ? ', any board' : '') + (c.gameStart === 'sent' ? ', game_start sent' : '');
    }
    return 'Level ' + c.level + ' · ' + (c.checks || []).map(k => k.when + ': ' + k.check + ' ' + k.expected).join(' · ');
  }
  function kindView(d) {
    const K = KIND[S.caseKind], cur = busy(), la = last('autotest'), list = d[K.key] || [], e = S.caseEdit;
    const lc0 = last('testcase'), lc = lc0 && lc0.result && lc0.result.kind === S.caseKind ? lc0 : null;   // this kind's last save only
    let h = '<span class="sub" style="color:var(--text3)">' + esc(K.intro) + '</span>';
    if (!e) {
      h += '<div class="card">';
      list.forEach(c => {
        h += '<div class="okline" style="align-items:flex-start;gap:12px"><span><b>' + esc(c.title || c.id) + '</b>' + (c.title ? ' <span class="cap">' + esc(c.id) + '</span>' : '') + '<br><span class="cap">' + esc(kindLine(c)) + '</span></span>' +
          '<span class="rowacts"><button class="big plain" data-caseedit="' + esc(c.id) + '">Change</button>' +
          (!K.suite || (cur && cur.name === 'autotest') ? '' : jobButton('autotest', 'Run it now', 'blue', { suite: K.suite, testIds: [K.prefix + c.id] })) +
          '<button class="big danger" data-casedel="' + esc(c.id) + '">Delete</button></span></div>';
      });
      if (!list.length) h += '<span class="sub">No ' + K.word + ' yet.</span>';
      h += '<button class="big go" data-casenew="1">New ' + K.word + '</button>' + examplesRow() + '</div>';
      if (cur && (cur.name === 'testcase' || cur.name === 'autotest')) h += '<div class="card blue">' + stepsBox(cur) + '</div>';
      if (lc && lc.result) h += resultBox(lc, lc.result.mode === 'delete' ? 'Deleted' : 'Saved');
      if (K.suite && la && la.result && la.state === 'done' && la.result.suite === K.suite) h += '<div class="say ' + (la.result.result === 'PASS' ? 'ok' : 'bad') + '"><b class="h">' + esc(K.run) + ': ' + (la.result.result === 'PASS' ? 'passed' : W.verdict(la.result.result).toLowerCase()) + '</b><span>' + esc(W.when(la.endedUtc)) + '</span></div>' + link(la.result.page, 'Open the report');
      return h;
    }
    const fs = h.length;
    const sel = (path, val, opts) => '<select data-cf="' + path + '">' + opts.map(o => '<option value="' + esc(o[0]) + '"' + (o[0] === val ? ' selected' : '') + '>' + esc(o[1]) + '</option>').join('') + '</select>';
    const box = (path, val, ph, w) => '<input type="text" data-cf="' + path + '" id="cf_' + path.replace(/\./g, '_') + '" value="' + esc(val) + '" placeholder="' + esc(ph || '') + '" style="width:' + (w || 220) + 'px">';
    const field = (label, inner) => '<label class="field">' + esc(label) + inner + '</label>';
    if (S.caseKind === 'rule') h += ruleForm(d, e, sel, box, field);
    else h += '<div class="card"><span class="t">' + (e.original ? 'Change ' + esc(e.original) : 'New ' + K.word) + '</span>' +
      field('Name, as the reports show it', box('title', e.title, S.caseKind === 'progress' ? 'e.g. Close the game after finding 2 fossils' : 'e.g. Level 12 has a 6×6 board', 420)) +
      field('Id (starts with a letter; letters, digits, - or _)', box('id', e.id, S.caseKind === 'progress' ? 'e.g. R1-close' : 'e.g. L12-size')) +
      field(S.caseKind === 'progress' ? 'Level (N = level 1, never played; or a number)' : 'Level', box('level', e.level, S.caseKind === 'progress' ? 'N' : 'e.g. 12', 120)) + '</div>' + (S.caseKind === 'progress' ? guideProgress() : guideLevel());
    if (S.caseKind === 'rule') { }
    else if (S.caseKind === 'progress') {
      h += '<div class="card"><span class="t">Before leaving, the phone plays</span><div class="row2" style="gap:12px;flex-wrap:wrap">' +
        field('Find fossils', box('fossils', e.fossils, '0', 90)) + field('Mark X', box('marks', e.marks, '0', 90)) + field('Lose hearts', box('hearts', e.hearts, '0', 90)) + '</div>' +
        field('Then it leaves by', sel('leave', e.leave, LEAVE_WORDS)) + field('Away seconds (empty = Test settings)', box('awaySec', e.awaySec, '', 120)) + '</div>';
      h += '<div class="card"><span class="t">What must come back (empty = as just before leaving)</span><div class="row2" style="gap:12px;flex-wrap:wrap">' +
        field('Level after', box('levelAfter', e.levelAfter, 'as before', 110)) + field('Hearts after', box('heartsAfter', e.heartsAfter, 'as before', 110)) + field('Fossils found after', box('fossilsAfter', e.fossilsAfter, 'as before', 110)) + '</div>' +
        field('Board', sel('board', e.board, [['as before', 'every cell as before'], ['any', 'not compared']])) +
        field('game_start when it comes back', sel('gameStart', e.gameStart, [['not sent', 'not sent (the level goes on)'], ['sent', 'sent (the level starts again)']])) +
        field('Note (optional)', box('note', e.note, '', 420)) + '</div>';
    } else {
      const facts = (d.levelFacts || []).map(f => [f.word, f.word + (f.popup ? ' (popup)' : '')]);
      e.checks.forEach((x, i) => {
        const p = 'k.' + i + '.';
        h += '<div class="card"><div class="okline" style="align-items:center"><b>Fact ' + (i + 1) + '</b><button class="tog" data-lcdel="' + i + '">Remove</button></div>' +
          '<div class="row2" style="gap:8px;align-items:center;flex-wrap:wrap">' + sel(p + 'when', x.when, WHEN_WORDS) + sel(p + 'check', x.check, [['', 'pick what to check']].concat(facts)) +
          (isPopup(x.check) ? sel(p + 'kind', x.kind === 'NotShown' ? 'NotShown' : 'Shows', [['Shows', 'shows'], ['NotShown', 'does not show']])
            : sel(p + 'kind', x.kind, NUM_KINDS) + box(p + 'a', x.a, x.kind === 'OneOf' ? 'values, separated by commas' : x.kind === 'Between' ? 'from' : 'value', 150) + (x.kind === 'Between' ? box(p + 'b', x.b, 'to', 110) : '')) +
          box(p + 'note', x.note, 'note (optional)', 180) + '</div>' + hint(LC_WHEN_HELP[x.when] ? 'When: ' + LC_WHEN_HELP[x.when] + '.' : '', 0) + hint(LC_KIND_LINE[isPopup(x.check) ? (x.kind === 'NotShown' ? 'NotShown' : 'Shows') : x.kind], 0) + '</div>';
      });
      h += '<button class="tog" data-lcadd="1">+ Fact</button>';
    }
    const probs = kindProblems(e);
    h += '<div id="casechecks">' + checksHtml(probs) + '</div>';
    if (cur && cur.name === 'testcase') h += '<div class="card blue">' + stepsBox(cur) + '</div>';
    else h += '<div class="row2" style="gap:10px"><button class="big go" data-casesave="1"' + (probs.length ? ' disabled' : '') + '>Save the ' + K.word + '</button><button class="big" data-casecancel="1">Cancel</button></div>';
    h += '<span class="cap">Saving keeps a backup of the main copy (Builds\\QA\\qatool\\backup), writes the case into your Levels expected results, then syncs the sheet (' + K.tab + ') and the phone.</span>';
    if (lc && lc.result && lc.state !== 'done') h += resultBox(lc);
    h = h.slice(0, fs) + withPanel(h.slice(fs));   // owner 2026-10-20: help for the box you are on
    return h;
  }
  // a form edit for these kinds: "title", "fossils", "k.0.when", "k.1.a", ...
  function kindSet(path, v) {
    const e = S.caseEdit, k = path.split('.');
    if (k[0] === 'k') { const x = e.checks[+k[1]]; x[k[2]] = v; if (k[2] === 'check') { x.kind = isPopup(v) ? 'Shows' : 'Exactly'; x.a = ''; x.b = ''; } if (k[2] === 'kind') { x.a = ''; x.b = ''; } return; }
    e[k[0]] = v;
    if (k[0] === 'id') e.idTouched = true;
    if (S.caseKind === 'rule') { if (k[0] === 'ck') e.a = v === 'Less' || v === 'More' ? '1' : ''; return; }
    if (k[0] === 'title' && !e.idTouched && !e.original) e.id = (S.caseKind === 'progress' ? 'R' : 'L') + (kindCount(S.caseKind) + 1) + '-' + v.trim().toLowerCase().replace(/[^a-z0-9]+/g, '-').replace(/^-|-$/g, '').slice(0, 30);
  }

  // ---------------------------------------------------------------- Game rules (WP-AUTO step 4b-e, SIGNATURE_INDEX 22)
  // The form mirrors the sheet's Game_rules row; the checks as typed are the save job's (SpecLib Test-GameRule).
  // Features and readings are toggles (data-rf, data-rr); the words come from the game map (S.cases.ruleFeatures, ruleWhens).
  const RULE_CHANGES = [['Less', 'goes down by'], ['More', 'goes up by'], ['Exactly', 'becomes'], ['Same', 'stays the same'], ['Flips', 'switches (on ↔ off)'], ['Shown', 'goes up by the number shown on'], ['Raw', 'other (a rule like range:0..3)']];
  const RULE_READ_WORDS = { screen: 'on screen', save: 'in the save', stored: 'stored on the phone', event: 'in the tracking event' };
  const ruleFeats = () => (S.cases && S.cases.ruleFeatures) || [];
  const featOf = w => ruleFeats().find(f => f.id === String(w).trim().toLowerCase() || String(f.name).toLowerCase() === String(w).trim().toLowerCase());
  function ruleChangeParse(c) {
    c = String(c || '').trim(); let m;
    if (c === 'same') return { ck: 'Same', a: '' };
    if (c === 'flips') return { ck: 'Flips', a: '' };
    if ((m = /^-\s*(\d+)$/.exec(c))) return { ck: 'Less', a: m[1] };
    if ((m = /^\+\s*(\d+)$/.exec(c))) return { ck: 'More', a: m[1] };
    if ((m = /^=\s*(-?\d+)$/.exec(c))) return { ck: 'Exactly', a: m[1] };
    if ((m = /^\+\s*(\D.*)$/.exec(c))) return { ck: 'Shown', a: m[1].trim() };
    return { ck: 'Raw', a: c };
  }
  function ruleChangeBuild(e) {
    const a = String(e.a).trim();
    return { Less: '-' + a, More: '+' + a, Exactly: '=' + a, Same: 'same', Flips: 'flips', Shown: '+' + a, Raw: a }[e.ck] || a;
  }
  function ruleToEdit(c) {
    const feats = c ? String(c.feature || '').split(/[;,]/).map(s => s.trim()).filter(Boolean).map(w => (featOf(w) || { name: w }).name) : [];
    return Object.assign({ original: c ? c.id : '', id: c && c.id ? c.id : 'GR-' + String(kindCount('rule') + 1).padStart(2, '0'), idTouched: !!c, title: '', feats: feats, when: c ? c.when || '' : '',
      reads: c && c.readings ? String(c.readings).split(/[;,]/).map(s => s.trim()).filter(Boolean) : null, wait: c && c.waitSec != null ? String(c.waitSec) : '', topic: c ? c.topic || '' : '', note: c ? c.note || '' : '' }, ruleChangeParse(c ? c.change : '-1'));
  }
  // the readings every chosen feature has; null reads = all of them
  function ruleCanRead(e) { const fs = e.feats.map(featOf).filter(Boolean); return (S.cases.ruleReadings || ['screen', 'save', 'stored', 'event']).filter(r => fs.length && fs.every(f => f[r])); }
  function ruleReads(e) { const can = ruleCanRead(e); return e.reads === null ? can : e.reads; }
  function ruleFromEdit(e) {
    const can = ruleCanRead(e), reads = ruleReads(e);
    return { id: e.id.trim(), feature: e.feats.join('; '), when: e.when, change: ruleChangeBuild(e), readings: e.reads === null || (reads.length === can.length && can.every(r => reads.indexOf(r) >= 0)) ? '' : reads.join(', '), wait: String(e.wait).trim(), topic: String(e.topic).trim(), note: String(e.note).trim() };
  }
  function ruleProblems(e) {
    const d = S.cases || {}, out = [], list = d.gameRules || [];
    if (!/^[A-Za-z][A-Za-z0-9_-]{0,39}$/.test(e.id.trim())) out.push('Id: starts with a letter; letters, digits, - or _, up to 40 (e.g. GR-16).');
    else if (e.id.trim() !== e.original && list.some(c => c.id === e.id.trim())) out.push('There is already a rule ' + e.id.trim() + ': choose another id.');
    if (!e.feats.length) out.push('Pick at least one feature.');
    if (!e.when) out.push('Pick when the rule applies.');
    const a = String(e.a).trim();
    if ((e.ck === 'Less' || e.ck === 'More') && !/^\d+$/.test(a)) out.push('Change: by a whole number.');
    if (e.ck === 'Exactly' && !/^-?\d+$/.test(a)) out.push('Change: becomes a whole number.');
    if (e.ck === 'Shown' && !(featOf(a) && featOf(a).screen)) out.push('Change: pick the feature whose shown number is added.');
    if (e.ck === 'Raw' && !/^(range:-?\d*\.\.-?\d*|in:[-\d|]+|!=-?\d+)$/.test(a)) out.push('Change: write a rule like range:0..3, in:1|2 or !=0.');
    if (!ruleReads(e).length) out.push('Readings: tick at least one reading every chosen feature has.');
    const w = String(e.wait).trim();
    if (w && !(+w >= 0.25 && +w <= 3600)) out.push('Wait: seconds from 0.25 to 3600, or empty (= 1 second).');
    return out;
  }
  function ruleForm(d, e, sel, box, field) {
    const can = ruleCanRead(e), reads = ruleReads(e);
    let h = '<div class="card"><span class="t">' + (e.original ? 'Change ' + esc(e.original) : 'New game rule') + '</span>' + field('Id (starts with a letter; letters, digits, - or _)', box('id', e.id, 'e.g. GR-16')) +
      '<span class="cap">Feature (one or more: the rule applies to each)</span><div class="row2" style="gap:6px;flex-wrap:wrap">' +
      ruleFeats().map(f => '<button class="tog' + (e.feats.indexOf(f.name) >= 0 ? ' on' : '') + '" data-rf="' + esc(f.name) + '">' + esc(f.name) + '</button>').join('') + '</div>' +
      field('When', sel('when', e.when, [['', 'pick when']].concat((d.ruleWhens || []).map(w => [w, w])))) + '</div>' + guideRule();
    h += '<div class="card"><span class="t">Then the value</span><div class="row2" style="gap:8px;align-items:center;flex-wrap:wrap">' + sel('ck', e.ck, RULE_CHANGES) +
      (e.ck === 'Shown' ? sel('a', e.a, [['', 'pick a feature']].concat(ruleFeats().filter(f => f.screen).map(f => [f.name, f.name]))) : e.ck === 'Same' || e.ck === 'Flips' ? '' : box('a', e.a, e.ck === 'Raw' ? 'e.g. range:0..3' : 'e.g. 1', 150)) + '</div>' +
      '<span class="cap">and these must agree with it (only what every chosen feature has):</span><div class="row2" style="gap:6px;flex-wrap:wrap">' +
      ['screen', 'save', 'stored', 'event'].map(r => can.indexOf(r) < 0 ? '<button class="tog" disabled>' + esc(RULE_READ_WORDS[r]) + '</button>' : '<button class="tog' + (reads.indexOf(r) >= 0 ? ' on' : '') + '" data-rr="' + r + '">' + esc(RULE_READ_WORDS[r]) + '</button>').join('') + '</div>' +
      '<div class="row2" style="gap:12px;flex-wrap:wrap">' + field('Wait, seconds (empty = 1)', box('wait', e.wait, '1', 110)) + field('Topic (what to watch; ; between two)', box('topic', e.topic, 'e.g. Boosters', 260)) + field('Note (optional)', box('note', e.note, 'where the rule comes from', 420)) + '</div></div>';
    return h;
  }
  function guideRule() {
    return guideBox('How to fill in a game rule (open me)',
      '<span>A game rule says what the game must <b>do</b>: when something happens, how a value changes, and which readings must agree. Every value is yours (game design, your sheet), never the running game.</span>' +
      rows2(['Box', 'What to choose'], [
        ['Feature', 'What changes: Hint, Hearts, Fossils found, Level… Pick several when the same change applies to each (Back to Home then Play: all stay the same).'],
        ['When', 'What happens, as the phone notices it: a hint used, a wrong reveal, a level won, chapter reward claimed…'],
        ['Then the value', 'goes down by 1 · goes up by 1 · becomes 2 · stays the same · switches (music on/off) · goes up by the number shown on the reward popup.'],
        ['Readings', 'On screen (the number or the icons drawn), in the save (the game’s data now), stored on the phone (what is written to storage: some values are written only when you leave the app or end the level), in the tracking event (e.g. bi_resource_event balance).'],
        ['Wait', 'How long the screen may still move. Keep 1; use 600 when the value is shown later on another screen (the level on Home after a win).'],
      ]));
  }

  // ---------------------------------------------------------------- Test settings (WP-AUTO step 4b-a, D-076)
  // S.setVals: the values typed (strings, '' = the default); S.setRun: {id: true/false} the switches changed; S.setSets: the
  // sets switched on or off for Run all. Nothing is written until Save.
  const SET_ORDER = ['levelsFrom', 'levelsTo', 'awaySec', 'levelOpenSec', 'winPopupSec', 'stepEventSec'];
  function setIsOff(id) { const was = !!((S.settings || {}).off || []).find(o => o.test === id); return S.setRun[id] !== undefined ? !S.setRun[id] : was; }
  function settingsView() {
    const d = S.settings, cur = busy(), ls = last('settings');
    let h = '<div class="phead"><button class="tog back" data-go="#">‹ QA Tool</button><span style="font-size:26px;font-weight:700">Test settings</span>' +
      '<span class="sub" style="color:var(--text3)">How the automatic tests run: which levels, how long to wait, which tests. Saved like your expected results: the sheet (tabs Test_settings and Tests_off) and the phone get them with Sync; no new build. The game is never asked for these values.</span></div>';
    if (!d) return h + '<div class="say grey"><span>Reading the settings…</span></div>';
    if (!d.found) return h + '<div class="say bad"><b class="h">No Test settings in this project yet</b><span>A developer adds Assets\\_Automation\\&lt;game&gt;\\Configs\\Specs\\test_settings.json (Sync-Specs.ps1).</span></div>';
    h += '<div class="card"><span class="t">Values</span><span class="cap">Leave a box empty to use the default.</span>';
    SET_ORDER.forEach(k => {
      const lim = d.limits[k] || {}, saved = d.settings[k] == null ? '' : String(d.settings[k]);
      const v = S.setVals[k] !== undefined ? S.setVals[k] : saved;
      h += '<label class="field"><span>' + esc(lim.what || k) + ' <span class="cap">(' + lim.min + ' to ' + lim.max + ')</span></span><input type="text" inputmode="numeric" id="set_' + k + '" value="' + esc(v) + '" placeholder="default"></label>';
    });
    h += '</div>';
    h += '<div class="card"><span class="t">Which tests run</span><span class="cap">Untick a test to switch it off: it shows as <b>Skipped: turned off in Test settings</b>. The self-checks always run. The list comes from each set’s newest report on this PC.</span>';
    (d.sets || []).forEach(s => {
      const setOn = S.setSets[s.suite] !== undefined ? S.setSets[s.suite] : !setIsOff(s.suite);
      h += '<div class="okline" style="margin-top:10px"><b>' + esc(s.name) + '</b><label style="cursor:pointer"><input type="checkbox" data-setall="' + esc(s.suite) + '"' + (setOn ? ' checked' : '') + ' style="width:20px;height:20px;vertical-align:middle;margin-right:8px">in Run all</label></div>';
      if (!s.tests.length) h += '<span class="cap">No report of this set on this PC yet: run it once to list its tests.</span>';
      s.tests.forEach(t => {
        const on = !setIsOff(t.id);
        h += '<label class="okline" style="cursor:pointer;align-items:center"><span><input type="checkbox" data-run="' + esc(t.id) + '"' + (on ? ' checked' : '') + ' style="width:20px;height:20px;vertical-align:middle;margin-right:10px">' + esc(t.title || t.id) + '</span><span class="cap">' + esc(t.id) + (on ? '' : ' · off') + '</span></label>';
      });
    });
    const listed = new Set([].concat(...(d.sets || []).map(s => s.tests.map(t => t.id)), (d.sets || []).map(s => s.suite)));
    const others = (d.off || []).filter(o => !listed.has(o.test));
    if (others.length) h += '<span class="cap">Also switched off (not in the newest reports): ' + esc(others.map(o => o.test).join(', ')) + '. Change them in the sheet (Tests_off) or on the phone.</span>';
    h += '</div>';
    const changed = Object.keys(S.setVals).length + Object.keys(S.setRun).length + Object.keys(S.setSets).length;
    if (cur && cur.name === 'settings') h += '<div class="card blue">' + stepsBox(cur) + '</div>';
    else h += changed ? '<button class="big go" data-savesettings="1">Save the Test settings</button>' : '<button class="big" disabled>No changes yet</button>';
    h += '<span class="cap">Saving writes the main copy on this PC (a backup is kept in Builds\\QA\\qatool\\backup), then syncs the sheet and the phone (v' + d.revision + ' now).</span>';
    if (ls && ls.result) h += resultBox(ls, 'Saved');
    return h;
  }
  function settingsArgs() {
    const d = S.settings, vals = {};
    SET_ORDER.forEach(k => { const v = S.setVals[k] !== undefined ? S.setVals[k] : (d.settings[k] == null ? '' : String(d.settings[k])); vals[k] = String(v).trim() === '' ? null : String(v).trim(); });
    const off = {};
    (d.off || []).forEach(o => { off[o.test] = { test: o.test, title: o.title, note: o.note }; });
    const titleOf = {}; (d.sets || []).forEach(s => s.tests.forEach(t => { titleOf[t.id] = t.title; }));
    Object.keys(S.setRun).forEach(id => { if (S.setRun[id]) delete off[id]; else off[id] = off[id] || { test: id, title: titleOf[id] || '', note: '' }; });
    Object.keys(S.setSets).forEach(id => { if (S.setSets[id]) delete off[id]; else off[id] = off[id] || { test: id, title: 'not in Run all', note: '' }; });
    return { settings: vals, off: Object.values(off) };
  }
  async function loadSettings() { try { S.settings = await api('/api/settings'); } catch (e) { showClosed(); } }
  // the Automatic tests card's line: what differs from the defaults
  function settingsLine() {
    const d = S.settings; if (!d || !d.found) return '';
    const v = d.settings, parts = [];
    if (v.levelsFrom != null || v.levelsTo != null) parts.push('levels ' + (v.levelsFrom != null ? v.levelsFrom : 'first') + '–' + (v.levelsTo != null ? v.levelsTo : 'last'));
    if (v.awaySec != null) parts.push(v.awaySec + ' s away');
    ['levelOpenSec', 'winPopupSec', 'stepEventSec'].forEach(k => { if (v[k] != null) parts.push((k === 'levelOpenSec' ? 'level opens' : k === 'winPopupSec' ? 'win popup' : 'step event') + ' within ' + v[k] + ' s'); });
    if ((d.off || []).length) parts.push(W.plural(d.off.length, 'test') + ' switched off');
    return parts.length ? parts.join(' · ') : 'the defaults';
  }

  // ---------------------------------------------------------------- Projects (WP-AUTO step 5 phase 3): pick a game, add one, update its automation
  function projectsView() {
    const P = S.projects;
    let h = '<div style="display:flex;flex-direction:column;gap:4px">' + (S.noProject ? '' : '<button class="tog back" data-go="#">‹ QA Tool</button>') + '<span style="font-size:26px;font-weight:700">Projects</span>' +
      '<span class="sub" style="color:var(--text3)">The games this PC tests with the kit' + (P && P.kit ? ' (kit ' + esc(P.kit.version) + ', ' + esc(P.kit.root) + ')' : '') + '</span></div>';
    if (!P) return h + '<div class="say grey"><span>Reading the projects…</span></div>';
    if (S.projMsg) h += '<div class="say ' + (S.projMsg.bad ? 'bad' : 'ok') + '"><b class="h">' + esc(S.projMsg.head) + '</b>' + S.projMsg.lines.map(l => '<span>' + esc(l) + '</span>').join('') + '</div>';
    if (!P.inKit) h += '<div class="say info"><b class="h">These tools are inside the game</b><span>Only this game can be opened here. To test other games, use the QA Tool in the kit folder (QA Tool.cmd).</span></div>';
    // the list
    h += '<div class="card"><span class="t">Games</span>';
    if (!P.projects.length) h += '<span class="sub">No game yet: add one below.</span>';
    for (const p of P.projects) {
      const kitWord = !p.found ? 'folder not found' : p.kitVersion ? 'automation ' + p.kitVersion : 'no automation yet';
      h += '<div class="okline" style="align-items:center"><span><b>' + esc(p.title || p.root) + '</b>' + (p.current ? ' <span class="b-ok">· open now</span>' : '') +
        '<br><span class="cap">' + esc(p.root) + ' · ' + (p.unity ? 'Unity ' + esc(p.unity) + ' · ' : '') + esc(kitWord) + '</span></span>' +
        (p.current || !p.found || !P.inKit ? '' : '<span class="rowacts"><button class="big plain" data-proj="pick" data-root="' + esc(p.root) + '">Open</button></span>') + '</div>';
    }
    h += '</div>';
    // the current game's automation against the kit's
    const d = P.kitDiff;
    if (d) {
      h += '<div class="card"><span class="t">Automation in ' + esc(P.title || 'this game') + '</span>';
      if (d.same) h += '<div class="say ok"><b class="h">Up to date: kit ' + esc(d.kitVersion) + '</b><span>The automation in Assets\\_Automation\\Kit is the same as the kit’s.</span></div>';
      else {
        h += '<div class="say warn"><b class="h">The kit has a different version: ' + esc(d.gameVersion || 'none') + ' in the game, ' + esc(d.kitVersion) + ' in the kit</b><span>' +
          d.added + ' new, ' + d.changed + ' changed, ' + d.removed + ' removed file(s). Updating copies the kit into Assets\\_Automation\\Kit only; the old copy is kept in the kit’s .state\\backups. Nothing else in the game changes.</span></div>';
        h += '<details><summary class="cap">Which files</summary><pre class="cap" style="white-space:pre-wrap">' + esc(d.files.join('\n')) + '</pre></details>';
        h += busy() ? '<button class="big" disabled title="Waits for ' + esc(JOB_WORD[busy().name] || busy().name) + '">Update the automation</button>' : '<button class="big blue" data-proj="updatekit">Update the automation</button>';
      }
      h += '</div>';
    }
    // 6d (owner 2026-10-23): this game's own automation, kept in the kit (games\<Game>) to share and to move between PCs
    const gs = P.gameStore;
    if (gs) {
      h += '<div class="card"><span class="t">' + esc(P.title || 'This game') + '’s automation in the kit</span>';
      if (!gs.inKit) h += '<div class="say info"><b class="h">Not in the kit yet</b><span>Save it to keep the adapter, expected results, game map and sheets in the kit (games\\' + esc(gs.id) + '), so another PC or tester can get it.</span></div>';
      else if (gs.same) h += '<div class="say ok"><b class="h">Saved: the kit has it as it is here</b><span>games\\' + esc(gs.id) + ' in the kit is the same as this game’s Assets\\_Automation\\' + esc(gs.id) + ' and Automation folders.</span></div>';
      else h += '<div class="say warn"><b class="h">' + (gs.kitNewer ? 'The kit has a newer copy' : 'This game has changes not saved to the kit') + '</b><span>' + gs.onlyGame + ' only in the game, ' + gs.changed + ' different, ' + gs.onlyKit + ' only in the kit. ' +
        (gs.kitNewer ? 'Get the kit’s copy to bring this game up to date (this game’s copy is kept as a backup).' : 'Save to the kit, then commit the kit repo to share it.') + '</span></div>' +
        '<details><summary class="cap">Which files</summary><pre class="cap" style="white-space:pre-wrap">' + esc((gs.files || []).join('\n')) + '</pre></details>';
      if (!gs.same) {
        const dis = busy() ? ' disabled' : '';
        h += '<div class="acts"><button class="big ' + (gs.kitNewer ? 'plain' : 'blue') + '" data-proj="savegame"' + dis + '>Save to the kit</button>' + (gs.inKit ? '<button class="big ' + (gs.kitNewer ? 'blue' : 'plain') + '" data-proj="getgame"' + dis + '>Get the kit’s copy</button>' : '') + '</div>';
      }
      h += '<span class="cap">Only Assets\\_Automation\\' + esc(gs.id) + ' and Automation are copied, never the reports or this PC’s settings. The copy that is replaced is kept in the kit’s .state\\backups.</span></div>';
    }
    // add a game
    if (P.inKit) {
      const c = S.projCheck;
      h += '<div class="card"><span class="t">Add a game</span><span class="sub">Paste the game’s folder (the one with Assets and ProjectSettings). A game that already has QA files is only added to the list. A new game gets its own QA folders and the automation: only Assets\\_Automation and Automation are written, never the game’s own files.</span>' +
        '<label class="field">Game folder<input type="text" id="projRoot" placeholder="D:\\Games\\MyGame" value="' + esc(S.projRoot || '') + '"></label>' +
        '<label class="field">Name shown in the QA Tool (new games only)<input type="text" id="projTitle" placeholder="My Game" value="' + esc(S.projTitle || '') + '"></label>' +
        '<div class="acts"><button class="big plain" data-proj="check">Check the folder</button>' + (c && c.ok ? '<button class="big go" data-proj="add">' + (c.hasProfile ? 'Add to the list' : c.stored ? 'Add with the kit’s copy' : 'Add and set up') + '</button>' : '') + '</div>';
      // rehearsal 2026-10-26: say what Add will do when the kit already has this game
      if (c && c.ok && c.stored) h += '<div class="say info"><b class="h">The kit already has this game’s automation (' + esc(c.stored) + ')</b><span>Add copies it into this folder (adapter, expected results, game map, sheets), with the kit’s automation code. Nothing to set up by hand: run the code checks next.</span></div>';
      if (c) h += c.rows.map(r => '<div class="okline"><span>' + esc(r.check) + '<br><span class="cap">' + esc(r.detail || '') + '</span></span><span class="' + (r.ok ? 'b-ok' : r.required ? 'b-bad' : 'cap') + '">' + (r.ok ? '✓' : r.required ? '✗' : 'no') + '</span></div>').join('');
      h += '</div>';
    }
    // this PC
    h += '<div class="card"><span class="t">This PC</span>' + P.pc.map(r => '<div class="okline"><span>' + esc(r.check) + '<br><span class="cap">' + esc(r.ok ? r.detail : r.fix) + '</span></span><span class="' + (r.ok ? 'b-ok' : 'b-bad') + '">' + (r.ok ? '✓' : 'missing') + '</span></div>').join('') + '</div>';
    return h;
  }
  async function loadProjects() { try { S.projects = await api('/api/projects'); } catch (e) { showClosed(); } }
  async function projAction(act, root) {
    const v = id => ((document.getElementById(id) || {}).value || '').trim();
    if (act === 'check' || act === 'add') { S.projRoot = v('projRoot'); S.projTitle = v('projTitle'); root = S.projRoot; }
    if (act === 'updatekit' && !confirm('Copy the kit into this game’s Assets\\_Automation\\Kit? The old copy is kept as a backup.')) return;
    if (act === 'savegame' && !confirm('Save this game’s automation into the kit (games folder)? The kit’s old copy is kept as a backup.')) return;
    if (act === 'getgame' && !confirm('Replace this game’s Assets\\_Automation and Automation folders with the kit’s copy? This game’s copy is kept as a backup.')) return;
    let r;
    try { r = await api('/api/projects/' + act, { root: root || '', title: S.projTitle || '' }); } catch (e) { return showClosed(); }
    if (r.error) { S.projMsg = { bad: true, head: r.error === 'busy' ? 'Wait for ' + (JOB_WORD[r.running] || r.running) + ' to finish.' : r.error, lines: [] }; S.lastKey = ''; return render(); }
    if (act === 'check') { S.projCheck = { rows: r.rows, hasProfile: r.hasProfile, stored: r.stored || '', ok: r.rows.every(x => x.ok || !x.required) }; S.projMsg = null; S.lastKey = ''; return render(); }
    S.projMsg = { head: act === 'pick' ? 'Opening the game…' : act === 'add' ? 'Added' : act === 'savegame' ? 'Saved to the kit' : act === 'getgame' ? 'Got the kit’s copy' : 'Updated', lines: r.lines || [] };
    S.projCheck = null; S.lastKey = ''; render();
    if (!r.restart) { await loadProjects(); S.lastKey = ''; return render(); }
    // the tool restarts on the same address with the new game: wait for it, then reload
    for (let i = 0; i < 60; i++) {
      await new Promise(res => setTimeout(res, 500));
      try { const p = await fetch('/api/ping'); if (p.ok && (await p.text()) === 'qatool') { location.hash = act === 'add' ? '#projects' : '#'; location.reload(); return; } } catch (e) { }
    }
    showClosed();
  }

  // ---------------------------------------------------------------- Project (WP-AUTO step 1, D-066): settings and what the project knows
  function projectView() {
    const p = S.project;
    let h = '<div class="phead"><button class="tog back" data-go="#">‹ QA Tool</button><span style="font-size:26px;font-weight:700">Project: ' + esc((p && p.title) || '…') + '</span>' +
      '<span class="sub" style="color:var(--text3)">Everything the tools know about this game, in one place. The game’s settings are shared by everyone; “This PC” is yours only.</span></div>';
    if (!p) return h + '<div class="say grey"><span>Reading the project…</span></div>';
    const bad = p.checks.filter(c => !c.ok && c.level === 'error'), warn = p.checks.filter(c => !c.ok && c.level !== 'error');
    h += '<div class="say ' + (bad.length ? 'bad' : warn.length ? 'warn' : 'ok') + '"><b class="h">' + (bad.length ? W.plural(bad.length, 'setting') + ' do not match the project' : warn.length ? 'This PC needs a setting' : 'The settings match the project') + '</b>' +
      (bad.concat(warn).map(c => '<span>' + esc(c.check + ': ' + c.detail) + '</span>').join('') || '<span>' + esc(W.plural(p.checks.length, 'check')) + ' passed: Unity version, Android package, every folder and file the tools use.</span>') + '</div>';
    h += '<div class="grid">';
    // the game (shared, from project.json)
    h += '<div class="card"><span class="t">The game</span>' + [['Game', p.title], ['Android package', p.package], ['Unity version', p.unityVersion], ['Game code frozen at', p.frozenAt], ['Automation version', p.automationVersion]]
      .map(r => '<div class="okline"><span>' + esc(r[0]) + '</span><span>' + esc(r[1] || '') + '</span></div>').join('') +
      '<span class="cap">Shared by everyone, kept in ' + esc(p.profile) + '. Changes to it go through git.</span></div>';
    // this PC (local.json)
    const L = S.local || p.local, cur = busy();
    const field = (id, label, val, hint) => '<label class="field">' + esc(label) + '<input type="text" id="' + id + '" value="' + esc(S.draft[id] !== undefined ? S.draft[id] : val || '') + '">' + (hint ? '<span class="cap">' + esc(hint) + '</span>' : '') + '</label>';
    const phone = (L.phones || [])[0] || {};
    h += '<div class="card"><span class="t">This PC</span>' + field('pcUnity', 'Unity editor', L.unityEditor, 'Unity.exe of version ' + p.unityVersion) + field('pcAdb', 'adb', L.adb, 'Android platform-tools') +
      field('pcPhone', 'Test phone (serial)', phone.serial, 'For BlueStacks: 127.0.0.1:5555') + field('pcPhoneName', 'Its name', phone.name);
    h += cur ? '<button class="big" disabled title="Waits for ' + esc(JOB_WORD[cur.name] || cur.name) + '">Save this PC’s settings</button>' : '<button class="big blue" data-local="save">Save this PC’s settings</button>';
    if (S.localSaved) h += '<span class="cap c-ok">' + esc(S.localSaved) + '</span>';
    h += '</div>';
    // what the project knows
    h += '<div class="card"><span class="t">Expected results</span>' + p.specs.map(s => '<div class="okline"><span>' + esc(W.specTitle(s.name)) + '</span><span class="cap">' +
      esc(Object.keys(s.items || {}).map(k => { const w = { events: ['event'], scenarios: ['test case'], unlocks: ['feature'], products: ['product'], entryPoints: ['entry point'], rules: ['rule'], levels: ['level'], resumeCases: ['saved progress case'], levelCases: ['level case'], gameRules: ['game rule'], testsOff: ['test switched off'] }[k] || [k.replace(/([A-Z])/g, ' $1').toLowerCase().replace(/s$/, '')]; return W.plural(s.items[k], w[0]); }).join(' · ') + (s.revision ? ' · version ' + s.revision : '')) + '</span></div>').join('') +
      (p.catalog ? '<button class="big plain" data-go="#events">Events in the game code (' + p.catalog.tested + ' of ' + p.catalog.events + ')</button>' : '') + '</div>';
    const open = p.bugs.filter(b => !/^(fixed|closed|rejected)/i.test(b.status));
    h += '<div class="card"><span class="t">Known bugs</span><span class="sub">' + esc(open.length + ' open of ' + p.bugs.length) + '</span>' +
      '<details><summary style="cursor:pointer">See them</summary>' + p.bugs.map(b => '<div class="okline" style="flex-direction:column;align-items:flex-start;gap:2px"><span><b>' + esc(b.id) + '</b> · ' + esc(b.severity) + ' · ' + esc(b.status) + '</span><span class="cap">' + esc(b.summary.replace(/`/g, '')) + '</span></div>').join('') + '</details>' +
      '<span class="cap">From the knowledge base (findings).</span></div>';
    h += '<div class="card"><span class="t">Reports</span><div class="okline"><span>Live Checks</span><span>' + p.reports.liveChecks + '</span></div><div class="okline"><span>Code checks</span><span>' + p.reports.codeChecks + '</span></div><button class="big plain" data-go="#reports">All reports</button></div>';
    h += '</div>' + gameMapCard(p.gameMap);
    return h;
  }
  // WP-AUTO step 2 (D-067): what the game is made of, for the automation; and how much of it the code alone gives
  function gameMapCard(g) {
    const SEC = { screens: 'Screens and popups', actions: 'Buttons', state: 'Save data it reads', prefs: 'Saved keys', unlocks: 'Unlocks', ads: 'Ads', cheatPanel: 'Cheat Panel', save: 'Levels' };
    let h = '<div class="card"><span class="t">Game map</span><span class="cap">What the game is made of, for the automation: its screens, buttons, save data, unlocks, ads and Cheat Panel. The test build turns it into code.</span>';
    if (!g || !g.present) return h + '<div class="say grey"><span>No game map yet.</span></div></div>';
    h += g.sections.map(s => '<div class="okline"><span>' + esc(SEC[s.name] || s.name) + '</span><span>' + s.entries + (s.draft ? ' <span class="c-warn">(' + s.draft + ' to check)</span>' : '') + '</span></div>').join('');
    h += '<div class="okline"><span>Cheat Panel</span><span>' + esc(g.cheatPanel ? 'found' : 'not set') + '</span></div>';
    const c = g.check;
    if (!c) h += '<div class="say grey"><span>Not measured yet: tap Run code checks on the main screen.</span></div>';
    else {
      h += '<div class="say ' + (c.unresolved.length ? 'bad' : 'ok') + '"><b class="h">' + (c.unresolved.length ? esc(W.plural(c.unresolved.length, 'entry')) + ' no longer in the game code' : 'Every entry is in the game code') + '</b>' +
        (c.unresolved.map(u => '<span>' + esc(u) + '</span>').join('') || '<span>Checked by the last code checks (' + esc(W.when(c.when)) + ').</span>') + '</div>';
      h += '<div class="say info"><b class="h">From the code alone: ' + c.found + ' of ' + c.total + ' (' + c.percent + ' %)</b><span>A map drafted by the scanner, without this one, found that much of it. That is what a new project would start with; a QA adds the rest.</span></div>';
      h += '<details><summary style="cursor:pointer">By part, and what the code alone did not find (' + c.notFound.length + ')</summary>' +
        c.bySection.map(s => '<div class="okline"><span>' + esc(SEC[s.name] || s.name) + '</span><span class="cap">' + s.found + ' of ' + (s.found + s.different + s.missed) + (s.extra ? ' · ' + s.extra + ' more proposed' : '') + '</span></div>').join('') +
        c.notFound.map(x => '<div class="okline" style="flex-direction:column;align-items:flex-start;gap:2px"><span><b>' + esc(x.id) + '</b> · ' + (x.verdict === 'missed' ? 'not found' : 'found something else') + '</span><span class="cap">map: ' + esc(x.map || '') + (x.draft ? ' · code alone: ' + esc(x.draft) : '') + '</span></div>').join('') + '</details>';
    }
    h += '<details><summary style="cursor:pointer">Still written by hand (' + g.hooks.length + ')</summary>' + g.hooks.map(k => '<div class="okline" style="flex-direction:column;align-items:flex-start;gap:2px"><span>' + esc(k.what) + '</span><span class="cap">' + esc(k.id) + '</span></div>').join('') + '</details>';
    return h + '<span class="cap">Kept in ' + esc(g.file) + (c ? ' · ' + inLink(c.report, 'the full measure') : '') + '</span></div>';
  }
  // ---------------------------------------------------------------- Help (WP-TRUST T5, D-072): the tester manual
  async function loadGuide() { if (S.guide != null) return; try { const r = await api('/api/guide'); S.guide = r.text || ''; } catch (e) { showClosed(); } }
  function guideView() {
    const heads = String(S.guide || '').split('\n').filter(l => /^## /.test(l)).map(l => l.slice(3));
    return '<div class="phead"><button class="tog back" data-go="#cases">‹ Test cases</button></div>' +
      (heads.length ? '<div class="card"><span class="t">Contents</span>' + heads.map(x => '<a href="#guide/' + slug(x) + '">' + esc(x) + '</a>').join('') + '</div>' : '') +
      '<div class="card manual">' + (S.guide == null ? '<span class="cap">Loading…</span>' : md(S.guide)) + '</div>';
  }
  async function loadManual() { try { const r = await api('/api/manual'); S.manual = r.text || ''; } catch (e) { showClosed(); } }
  // A small Markdown reader for that one file: headings, paragraphs, lists, tables, **bold**, `code`.
  function md(text) {
    const inline = s => esc(s).replace(/\*\*(.+?)\*\*/g, '<b>$1</b>').replace(/\*(.+?)\*/g, '<i>$1</i>').replace(/`([^`]+)`/g, '<code>$1</code>');
    const cells = l => l.trim().replace(/^\||\|$/g, '').split(/(?<!\\)\|/).map(c => c.trim().replace(/\\\|/g, '|'));
    const lines = String(text || '').replace(/\r/g, '').split('\n'), out = [];
    for (let i = 0; i < lines.length; i++) {
      const l = lines[i];
      let m;
      if (!l.trim()) continue;
      if ((m = /^(#{1,3}) (.*)$/.exec(l))) { const n = m[1].length; out.push('<span class="' + (n === 1 ? 'mt' : n === 2 ? 'h2' : 'h3') + '" id="g-' + slug(m[2]) + '">' + inline(m[2]) + '</span>'); continue; }
      if (/^\|/.test(l)) {
        const rows = []; while (i < lines.length && /^\|/.test(lines[i])) rows.push(lines[i++]); i--;
        const head = cells(rows[0]), body = rows.slice(2).map(cells);
        out.push('<div class="tbox"><table><thead><tr>' + head.map(c => '<th>' + inline(c) + '</th>').join('') + '</tr></thead><tbody>' + body.map(r => '<tr>' + r.map(c => '<td>' + inline(c) + '</td>').join('') + '</tr>').join('') + '</tbody></table></div>');
        continue;
      }
      if (/^(- |\d+\. )/.test(l)) {
        const ordered = /^\d+\. /.test(l), items = [];
        while (i < lines.length && /^(- |\d+\. |  \S)/.test(lines[i])) { if (/^  \S/.test(lines[i]) && items.length) items[items.length - 1] += ' ' + lines[i].trim(); else items.push(lines[i].replace(/^(- |\d+\. )/, '')); i++; }
        i--;
        out.push('<' + (ordered ? 'ol' : 'ul') + ' class="man">' + items.map(x => '<li>' + inline(x) + '</li>').join('') + '</' + (ordered ? 'ol' : 'ul') + '>');
        continue;
      }
      const para = [l]; while (i + 1 < lines.length && lines[i + 1].trim() && !/^(#|\||- |\d+\. )/.test(lines[i + 1])) para.push(lines[++i]);
      out.push('<p class="man">' + inline(para.join(' ')) + '</p>');
    }
    return out.join('');
  }
  const slug = s => String(s).toLowerCase().replace(/[^a-z0-9]+/g, '-').replace(/^-|-$/g, '');
  function helpView() {
    return '<div class="phead"><button class="tog back" data-go="#">‹ QA Tool</button></div><div class="card manual">' + (S.manual == null ? '<span class="cap">Loading…</span>' : md(S.manual)) + '</div>';
  }
  async function loadProject() { try { S.project = await api('/api/project'); S.local = null; S.draft = {}; } catch (e) { showClosed(); } }
  async function saveLocal() {
    const v = id => (document.getElementById(id) || {}).value || '';
    const serial = v('pcPhone').trim(), body = { unityEditor: v('pcUnity'), adb: v('pcAdb'), preferredPhone: serial, phones: serial ? [{ serial: serial, name: v('pcPhoneName') }] : [] };
    try { const r = await api('/api/project/local', body); if (r.error) { alert(r.error === 'busy' ? 'Wait for the running job to finish.' : r.error); return; } S.project = r; S.local = null; S.draft = {}; S.localSaved = 'Saved at ' + W.time(new Date()) + '.'; S.lastKey = ''; render(); } catch (e) { showClosed(); }
  }

  // ---------------------------------------------------------------- render loop
  function render() {
    const app = document.getElementById('app');
    const focused = document.activeElement && document.activeElement.id;
    const v = S.view.split('/')[0];
    const html = v === '#guide' ? guideView() : v === '#help' ? helpView() : v === '#reports' ? reportsView() : v === '#advanced' ? advancedView() : v === '#coverage' ? coverageView() : v === '#events' ? eventsView() : v === '#projects' || (S.noProject && v !== '#help') ? projectsView() : v === '#project' ? projectView() : v === '#settings' ? settingsView() : v === '#cases' ? casesView() : mainView();
    // Speed: the page is rewritten only when it changed, and never while the mouse is pressed (a rewrite under a press
    // swallowed the click, which felt like a slow button)
    if (html === S.lastHtml) return;
    if (S.pointerDown) { clearTimeout(S.renderLater); S.renderLater = setTimeout(render, 120); return; }
    S.lastHtml = html; app.innerHTML = html;
    if (v === '#guide' && S.view.split('/')[1] && S.guideAt !== S.view) { const at = document.getElementById('g-' + S.view.split('/')[1]); if (at) { S.guideAt = S.view; at.scrollIntoView(); } }
    if (focused) { const el = document.getElementById(focused); if (el) { el.focus(); if (el.setSelectionRange) el.setSelectionRange(el.value.length, el.value.length); } }
  }
  function showClosed() {
    document.getElementById('app').innerHTML = '<div class="say grey"><b class="h">The QA Tool has stopped</b><span>Double-click QA Tool.cmd (in the kit folder) to open it again.</span></div>';
    S.closed = true;
  }
  async function loadOverview() {
    try { S.overview = await api('/api/overview'); } catch (e) { return showClosed(); }
    if (S.overview.noProject) { S.noProject = true; S.overview = null; if (!S.view.startsWith('#projects') && !S.view.startsWith('#help')) S.view = '#projects'; return loadProjects(); }   // step 5: no game picked yet
    W.names = (S.overview.game && S.overview.game.names) || {};
    const cc = S.overview.codeChecks;
    if (cc && cc.data && S.codeDataFor !== cc.data) {
      try { const r = await fetch(fileUrl(cc.data)); if (r.ok) { S.codeData = await r.json(); S.codeDataFor = cc.data; } } catch (e) { }
    }
  }
  let timer = null;
  async function poll() {
    clearTimeout(timer);
    if (S.closed) return;
    let st;
    try { st = await api('/api/state'); } catch (e) { return showClosed(); }
    const wasBusy = S.state && S.state.busy, prevName = wasBusy ? S.state.current.name : '';
    S.state = st;
    if (wasBusy && !st.busy) {
      await loadOverview();
      if (prevName === 'storage' && S.view.startsWith('#reports')) await loadStorage();   // 6c
      if (prevName === 'build') { S.state = st; render(); setTimeout(() => run('look'), 500); }
      if (prevName === 'sync') S.choices = {};
      if (prevName === 'settings' && (last('settings') || {}).state === 'done') { S.setVals = {}; S.setRun = {}; S.setSets = {}; }
      if (prevName === 'settings' || prevName === 'sync' || prevName === 'autotest' || prevName === 'look') await loadSettings();
      if (prevName === 'testcase' && (last('testcase') || {}).state === 'done') S.caseEdit = null;
      if (prevName === 'testcase' || prevName === 'sync' || prevName === 'pick' || prevName === 'look') await loadCases();
      if (prevName === 'pick' || prevName === 'codechecks' || prevName === 'sync') { const lp = last('pick'); if (prevName !== 'pick' || (lp && lp.state === 'done')) { S.picks = {}; S.confirms = {}; } await loadCatalog(); }
    }
    const key = JSON.stringify(Object.assign({}, st, { now: 0 })) + S.view + JSON.stringify(S.choices) + JSON.stringify(S.picks) + JSON.stringify(S.confirms) + S.evFilter + (S.catalog ? S.catalog.rows.length + '/' + S.catalog.toCheck.length : '') + S.dismissed + (st.busy ? Math.floor(Date.now() / 1000) : '');
    if (key !== S.lastKey) { S.lastKey = key; render(); }
    if (!S.startedLook) { S.startedLook = true; if (!st.busy) run('look'); }
    timer = setTimeout(poll, st.busy ? 1200 : 4000);
  }

  // ---------------------------------------------------------------- clicks
  document.addEventListener('pointerdown', () => { S.pointerDown = true; }, true);
  ['pointerup', 'pointercancel'].forEach(t => document.addEventListener(t, () => { setTimeout(() => { S.pointerDown = false; }, 0); }, true));
  document.addEventListener('click', ev => {
    const b = ev.target.closest('button, input[type=checkbox]');
    if (!b) return;
    if (b.dataset.pick !== undefined) { S.picked[b.dataset.pick] = b.checked; S.lastKey = ''; render(); return; }
    if (b.dataset.ev !== undefined) { S.picks[b.dataset.ev] = b.checked; S.lastKey = ''; render(); return; }        // WP-PICK
    if (b.dataset.ok !== undefined) { S.confirms[b.dataset.ok] = b.checked; S.lastKey = ''; render(); return; }
    if (b.dataset.evf) { S.evFilter = b.dataset.evf; S.lastKey = ''; render(); return; }
    if (b.dataset.run !== undefined) { S.setRun[b.dataset.run] = b.checked; S.lastKey = ''; render(); return; }         // step 4b-a: Test settings
    if (b.dataset.setall !== undefined) { S.setSets[b.dataset.setall] = b.checked; S.lastKey = ''; render(); return; }
    if (b.dataset.savesettings) return run('settings', settingsArgs());
    if (b.dataset.proj) { projAction(b.dataset.proj, b.dataset.root); return; }                                // step 5: Projects page
    if (b.dataset.store) { storeAction(b.dataset.store); return; }                                             // 6c: storage
    if (b.dataset.selrun !== undefined) { S.sel[b.dataset.selrun] = b.checked; S.lastKey = ''; render(); return; }
    if (b.dataset.selbuild !== undefined) { S.selB[b.dataset.selbuild] = b.checked; S.lastKey = ''; render(); return; }
    if (b.dataset.selallb) { const on = b.dataset.selallb === '1'; S.selB = {}; if (on) ((S.storage || {}).builds || []).filter(x => !x.keep).forEach(x => { S.selB[x.stem] = true; }); S.lastKey = ''; render(); return; }
    if (b.dataset.pin) { api('/api/storage/pin', { name: b.dataset.pin, on: b.dataset.on === '1' }).then(loadStorage).then(() => { S.lastKey = ''; render(); }); return; }
    if (b.dataset.go) { location.hash = b.dataset.go; return; }
    if (b.dataset.use) { useExample(b.dataset.use); S.lastKey = ''; render(); return; }                        // the side panel's examples
    if (b.dataset.example !== undefined) { startFromExample(+b.dataset.example); S.lastKey = ''; render(); return; }
    if (b.dataset.casekind) { S.caseKind = b.dataset.casekind; S.caseEdit = null; S.lastKey = ''; render(); return; }   // step 4b-c: the kind of test case
    if (b.dataset.rf) { const f = S.caseEdit.feats, i = f.indexOf(b.dataset.rf); if (i >= 0) f.splice(i, 1); else f.push(b.dataset.rf); S.caseEdit.reads = null; S.lastKey = ''; render(); return; }   // step 4b-e: a game rule's features
    if (b.dataset.rr) { const r = ruleReads(S.caseEdit).slice(), i = r.indexOf(b.dataset.rr); if (i >= 0) r.splice(i, 1); else r.push(b.dataset.rr); S.caseEdit.reads = r; S.lastKey = ''; render(); return; }
    if (b.dataset.lcadd) { S.caseEdit.checks.push({ when: 'opened', check: '', kind: 'Exactly', a: '', b: '', note: '' }); S.lastKey = ''; render(); return; }
    if (b.dataset.lcdel !== undefined) { S.caseEdit.checks.splice(+b.dataset.lcdel, 1); S.lastKey = ''; render(); return; }
    const other = S.caseKind !== 'tracking', listOf = () => other ? S.cases[KIND[S.caseKind].key] || [] : S.cases.cases;
    if (b.dataset.casenew) { S.caseEdit = other ? kindToEdit(null) : toEdit(null); S.lastKey = ''; render(); return; }                       // step 4b-b: Test cases
    if (b.dataset.caseedit) { const c = listOf().find(x => x.id === b.dataset.caseedit); S.caseEdit = other ? kindToEdit(c) : toEdit(c); S.lastKey = ''; render(); return; }
    if (b.dataset.casedel) { if (confirm('Delete the ' + (other ? KIND[S.caseKind].word : 'test case') + ' ' + b.dataset.casedel + '? A backup of the main copy is kept.')) run('testcase', { kind: S.caseKind, mode: 'delete', original: b.dataset.casedel }); return; }
    if (b.dataset.casecancel) { S.caseEdit = null; S.lastKey = ''; render(); return; }
    if (b.dataset.casesave) {
      if (other) { if (!kindProblems(S.caseEdit).length) run('testcase', { kind: S.caseKind, mode: 'save', original: S.caseEdit.original, case: kindFromEdit(S.caseEdit) }); return; }
      if (!caseProblems(S.caseEdit).length) run('testcase', { mode: 'save', original: S.caseEdit.original, case: fromEdit(S.caseEdit) }); return;
    }
    if (b.dataset.stepadd) { S.caseEdit.steps.push({ verb: 'level.win', arg: '', expects: [] }); S.lastKey = ''; render(); return; }
    if (b.dataset.stepdel !== undefined) { S.caseEdit.steps.splice(+b.dataset.stepdel, 1); S.lastKey = ''; render(); return; }
    if (b.dataset.stepmove) { const [i, d] = b.dataset.stepmove.split(':').map(Number), st = S.caseEdit.steps; [st[i], st[i + d]] = [st[i + d], st[i]]; S.lastKey = ''; render(); return; }
    if (b.dataset.expadd !== undefined) { S.caseEdit.steps[+b.dataset.expadd].expects.push({ event: '', param: '', kind: 'Exactly', a: '', b: '', c: '', note: '' }); S.lastKey = ''; render(); return; }
    if (b.dataset.expdel) { const [i, j] = b.dataset.expdel.split(':').map(Number); S.caseEdit.steps[i].expects.splice(j, 1); S.lastKey = ''; render(); return; }
    if (b.dataset.local) return saveLocal();                                                                  // WP-AUTO: this PC's settings
    if (b.dataset.keep) {
      S.choices[b.dataset.keep] = b.dataset.place;
      const sl = last('sync'), conflicts = (sl && sl.result && sl.result.conflicts) || [];
      if (conflicts.length <= 1) return run('sync', { choices: S.choices, source: (sl.result && sl.result.source) || '' });
      S.lastKey = ''; render(); return;
    }
    if (b.dataset.later) { S.dismissed = b.dataset.later; S.lastKey = ''; render(); return; }
    if (b.dataset.sheet) { const u = (document.getElementById('sheetUrl') || {}).value || ''; S.sheetUrl = u; return run('sheet', { url: u.trim() }); }
    if (b.dataset.job) {
      if (b.dataset.confirm && !confirm(b.dataset.confirm)) return;
      run(b.dataset.job, b.dataset.args ? JSON.parse(b.dataset.args) : {});
    }
  });
  document.addEventListener('input', ev => { if (ev.target.id === 'sheetUrl') S.sheetUrl = ev.target.value; if (/^pc/.test(ev.target.id)) S.draft[ev.target.id] = ev.target.value; if (/^set_/.test(ev.target.id)) { const k = ev.target.id.slice(4); const was = S.setVals[k] === undefined; S.setVals[k] = ev.target.value; if (was) { S.lastKey = ''; render(); } } });
  document.addEventListener('input', ev => { if (ev.target.id === 'projRoot') { S.projRoot = ev.target.value; S.projCheck = null; } if (ev.target.id === 'projTitle') S.projTitle = ev.target.value; });   // step 5: Add a game
  // step 4b-b: the Test cases form. Typing updates the checks in place (the box keeps its focus); a pick redraws the form
  document.addEventListener('input', ev => {
    const p = ev.target.dataset && ev.target.dataset.cf; if (!p || !S.caseEdit || ev.target.tagName === 'SELECT') return;
    const other = S.caseKind !== 'tracking';
    (other ? kindSet : caseSet)(p, ev.target.value);
    if (p === 'title') { const idBox = document.getElementById('cf_id'); if (idBox && idBox !== ev.target) idBox.value = S.caseEdit.id; }
    const probs = (other ? kindProblems : caseProblems)(S.caseEdit), c = document.getElementById('casechecks'), sv = document.querySelector('button[data-casesave]');
    if (c) c.innerHTML = checksHtml(probs);
    if (sv) sv.disabled = probs.length > 0;
  });
  // the side panel follows the box you are on; its Try it box tests the pattern being typed
  document.addEventListener('focusin', ev => {
    const p = ev.target.dataset && ev.target.dataset.cf; if (!p || !S.caseEdit || S.helpPath === p) return;
    S.helpPath = p; const hp = document.getElementById('helppanel'); if (hp) hp.innerHTML = panelFor();
  });
  document.addEventListener('input', ev => {
    if (ev.target.id !== 'tryre' || !S.caseEdit) return;
    const p = String(S.helpPath || '').split('.'), x = p[0] === 's' ? ((S.caseEdit.steps[+p[1]] || { expects: [] }).expects[+p[3]] || {}) : {}, out = document.getElementById('tryres');
    const pat = String(x.a || '').trim();
    if (!pat) { out.textContent = 'Type a pattern in the box first.'; return; }
    let re; try { re = new RegExp(pat); } catch (e) { out.textContent = 'The pattern can’t be read: ' + e.message; return; }
    out.textContent = !ev.target.value ? 'Type a value: it says whether your pattern matches it.' : re.test(ev.target.value) ? '✓ matches: “' + ev.target.value + '” has that shape' : '✗ doesn’t match: “' + ev.target.value + '” would fail';
  });
  // the guide stays open while the form is redrawn
  document.addEventListener('toggle', ev => { if (ev.target.dataset && ev.target.dataset.guide) S.guideOpen = ev.target.open; }, true);
  document.addEventListener('change', ev => { const p = ev.target.dataset && ev.target.dataset.cf; if (p && S.caseEdit && ev.target.tagName === 'SELECT') { (S.caseKind !== 'tracking' ? kindSet : caseSet)(p, ev.target.value); S.lastKey = ''; render(); } });
  // Speed (owner 2026-10-23): a page shows at once with what is already loaded, then only that page's data is fetched
  // and the page redrawn. Home data, settings and test cases were fetched before every page switch (1.5-2.5 s).
  function loadFor(v) {
    return v.startsWith('#events') ? loadCatalog() : v.startsWith('#reports') ? loadStorage() : v.startsWith('#projects') ? loadProjects() : v.startsWith('#project') ? loadProject() :
      v.startsWith('#help') ? loadManual() : v.startsWith('#guide') ? loadGuide() : v.startsWith('#settings') ? loadSettings() : v.startsWith('#cases') ? loadCases() : v.startsWith('#coverage') ? Promise.resolve() : loadOverview();
  }
  window.addEventListener('hashchange', () => {
    S.view = location.hash || '#'; S.lastKey = ''; S.localSaved = ''; if (S.view.startsWith('#coverage')) S.picked = null;
    render(); window.scrollTo(0, 0);
    const v = S.view; loadFor(v).then(() => { if (S.view === v) { S.lastKey = ''; render(); } });
  });
  window.addEventListener('beforeunload', ev => { if (S.state && S.state.busy) { ev.preventDefault(); ev.returnValue = ''; } });
  window.addEventListener('pagehide', () => { try { navigator.sendBeacon('/api/bye', ''); } catch (e) { } });

  // first open: the home data first (the window shows as soon as it arrives), then the page's own data, settings and test
  // cases in the background (home shows their counts)
  loadOverview().then(() => { render(); return S.view === '#' || S.view === '' ? null : loadFor(S.view); }).then(() => { render(); poll(); return loadSettings(); }).then(loadCases).then(() => { S.lastKey = ''; render(); });
})();

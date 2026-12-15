// The QA Tool's words (WP-UX step 7, D-061): the PC side of QAWords + RuleKinds (Assets/_Automation/Core/UI/QAWords.cs,
// Core/Specs/RuleKinds.cs) in the approved QA terms (UX_AUDIT section 3). Used by the app window and the report pages.
// Game names come from the project profile (Automation/Projects/<Game>/project.json) (set QAWords.names before use). Codes stay under "Technical details".
(function (root) {
  'use strict';
  const W = {};
  W.names = {};

  W.esc = function (s) {
    return String(s == null ? '' : s).replace(/[&<>"']/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));
  };

  W.verdict = function (code) {
    switch (String(code || '').toUpperCase()) {
      case 'PASS': return 'Passed';
      case 'FAIL': return 'Failed';
      case 'PENDING': return 'Waiting';
      case 'NOT SEEN': return 'Not checked this time';
      case 'UNEXPECTED': return 'Extra';
      case 'SKIPPED': case 'SKIP': return 'Skipped';
      case 'KNOWN': return 'Known bug';
      case 'INCOMPLETE': return 'Not finished';
      case 'RUNNING': return 'Running';
      case 'ABORTED': return 'Stopped';
      case 'WARN': return 'Warning';
      case 'NOT FOUND': return 'Not in the code';
      default: return code ? String(code).charAt(0).toUpperCase() + String(code).slice(1).toLowerCase() : '';
    }
  };
  W.verdictClass = function (code) {
    const c = String(code || '').toUpperCase();
    if (c === 'PASS') return 'ok';
    if (c === 'FAIL' || c === 'NOT FOUND') return 'bad';
    if (c === 'UNEXPECTED' || c === 'INCOMPLETE' || c === 'ABORTED' || c === 'WARN') return 'warn';
    return '';
  };

  W.specTitle = function (name) {
    return ({ tracking_plan: 'Tracking events', unlock_flow: 'Feature unlocks', iap_spec: 'In-app purchases', level_spec: 'Levels', test_settings: 'Test settings' })[name] || name;
  };
  W.feature = function (id) {
    if (!id) return '';
    if (W.names[id]) return W.names[id];
    if (/\.label$/.test(id)) return W.feature(id.slice(0, -6)) + ' lock label';
    if (/^(popup|screen)\./.test(id)) return W.screen(id);
    const t = /^tut\.(.+)$/.exec(id);
    if (t) { const f = t[1].replace('_', '.'), n = W.names[f] || t[1].replace(/_/g, ' '); return n.charAt(0).toUpperCase() + n.slice(1) + ' tutorial'; }
    return id;
  };
  W.field = id => !id ? '' : (W.names['state.' + id] || String(id).replace(/[._]/g, ' '));

  W.screen = function (id) {
    if (!id) return '';
    if (W.names[id]) return W.names[id];
    const dot = id.indexOf('.');
    const kind = dot > 0 ? id.slice(0, dot) : '';
    let rest = (dot > 0 ? id.slice(dot + 1) : id).replace(/_/g, ' ');
    rest = rest.charAt(0).toUpperCase() + rest.slice(1);
    return kind === 'screen' ? rest + ' screen' : kind === 'popup' ? rest + ' popup' : rest;
  };

  W.startState = function (f) {
    switch ((f || '').trim()) {
      case '': return 'the game as it is';
      case 'level_N_first_play': return 'a level played for the first time';
      case 'fresh_install': return 'a fresh install';
      default: return f.replace(/_/g, ' ');
    }
  };

  // A test case step in a few words (as QAWords.StepShort on the phone)
  W.stepShort = function (action) {
    const a = String(action || '').trim(), head = a.split(' ')[0];
    return ({ 'level.load': 'Start a level', 'level.win': 'Win', 'level.lose': 'Lose', 'level.restart': 'Restart', 'level.resume': 'Resume', 'level.abandon': 'Back to Home',
      'home.back': 'Back to Home', 'app.unfocus': 'Leave the app', 'app.background': 'Leave the app', 'app.focus': 'Come back', 'app.foreground': 'Come back', 'app.relaunch': 'Reopen the app',
      wait: 'Wait ' + a.slice(4).trim() + ' s' })[head] || a;
  };

  W.cap = function (s) { s = String(s || ''); return s.charAt(0).toUpperCase() + s.slice(1); };
  W.clock = function (sec) { sec = Math.max(0, Math.floor(+sec || 0)); return Math.floor(sec / 60) + ':' + String(sec % 60).padStart(2, '0'); };
  W.duration = function (sec) {
    sec = Math.max(0, Math.round(+sec || 0));
    return sec >= 60 ? Math.floor(sec / 60) + ' min ' + (sec % 60) + ' s' : sec + ' s';
  };
  const MON = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'];
  W.when = function (d, withYear) {   // a Date, an ISO text, or a run id (yyyyMMdd-HHmmss...)
    if (!d) return '';
    if (typeof d === 'string') {
      const m = /^(\d{4})(\d{2})(\d{2})-(\d{2})(\d{2})(\d{2})/.exec(d);
      d = m ? new Date(+m[1], +m[2] - 1, +m[3], +m[4], +m[5], +m[6]) : new Date(d);
    }
    if (isNaN(d)) return '';
    return d.getDate() + ' ' + MON[d.getMonth()] + (withYear ? ' ' + d.getFullYear() : '') + ' ' + String(d.getHours()).padStart(2, '0') + ':' + String(d.getMinutes()).padStart(2, '0');
  };
  W.time = function (d) { d = d instanceof Date ? d : new Date(d); return isNaN(d) ? '' : String(d.getHours()).padStart(2, '0') + ':' + String(d.getMinutes()).padStart(2, '0'); };

  W.reportKind = function (suite) {
    return ({ VAL: 'Live Check', LVL: 'Every level', SELF: 'Tool self-test', CONTRACT: 'Game hooks', TRK: 'Tracking events', FLOW: 'Flow test',
      REG: 'Saved progress', IAP: 'Purchase test', UNIT: 'Code checks', COVERAGE: 'What was checked', PROOF: 'Game untouched' })[String(suite || '').toUpperCase()] || suite;
  };
  W.plural = (n, one, many) => n === 1 ? '1 ' + one : n + ' ' + (many || one + 's');
  // WP-UX step 9b: level numbers as ranges, [1,2,3,5] -> "1–3, 5"
  W.levels = function (nums) {
    const a = Array.from(new Set((nums || []).map(Number).filter(n => !isNaN(n)))).sort((x, y) => x - y), out = [];
    for (let i = 0; i < a.length; i++) {
      let j = i; while (j + 1 < a.length && a[j + 1] === a[j] + 1) j++;
      out.push(j > i ? a[i] + '–' + a[j] : String(a[i])); i = j;
    }
    return out.join(', ');
  };
  // Feature unlocks by kind (owner 2026-10-07: "all boosters in the same place, ads in the same place").
  // The base feature a label or a tutorial belongs to: "booster.hint.label" and "tut.booster_hint" -> "booster.hint".
  const GROUPS = [['booster', 'Boosters'], ['ads', 'Ads'], ['guide', 'Guides'], ['tut', 'Tutorials'], ['popup', 'Screens and popups'], ['screen', 'Screens and popups']];
  W.featureBase = function (id) {
    let s = String(id || '');
    if (/\.label$/.test(s)) s = s.slice(0, -6);
    const t = /^tut\.([^_]+)_(.+)$/.exec(s);
    if (t && GROUPS.some(g => g[0] === t[1] && g[0] !== 'tut')) return t[1] + '.' + t[2];
    return s;
  };
  // {key, name, order}: the adapter may name a kind with W.names['group.<prefix>'].
  W.featureGroup = function (id) {
    const prefix = W.featureBase(id).split('.')[0], key = prefix === 'screen' ? 'popup' : prefix, i = GROUPS.findIndex(g => g[0] === key);
    return { key: key, name: W.names['group.' + prefix] || (i >= 0 ? GROUPS[i][1] : prefix.charAt(0).toUpperCase() + prefix.slice(1)), order: i >= 0 ? i : GROUPS.length };
  };
  // One "Not checked this time" line in plain words, with what to play when the report knows it.
  // Returns {event} for an event never sent in free play (the page lists those on one line), else {text}.
  W.notSeenLine = function (what) {
    const s = String(what || '');
    let m = /^event (\S+) \(free play: never sent in this session\)$/.exec(s);
    if (m) return { event: m[1] };
    m = /^tutorial (\S+): level (\d+) was not entered in this session$/.exec(s);
    if (m) return { text: W.feature(m[1]) + ': play level ' + m[2] + ' to check it' };
    m = /^unlock (\S+): no checkpoint judged it in this session(?: \(it unlocks at level (\d+)\))?$/.exec(s);
    if (m) return { feature: m[1], text: W.feature(m[1]) + (m[2] ? ': play level ' + m[2] + ' or later to check it' : ': not reached in this check') };
    m = /^unlock (\S+): no probe reads it in this game$/.exec(s);
    if (m) return { text: W.feature(m[1]) + ': the tool can’t read it in this game' };
    return { text: W.noCode(s) };
  };

  // A reason without its code hints: "... (GameplayUIManager.ShowUI -> ...)" and "(GameConfigs.cs:19)" go.
  W.noCode = function (t) {
    if (!t) return t;
    let s = String(t), prev;
    do { prev = s; s = s.replace(/\s*\([^()]*(->|\.cs|[A-Z][a-z]+[A-Z]\w*\.[A-Z]\w+|![A-Z]+\d+)[^()]*\)/g, ''); } while (s !== prev);
    return s.trim();
  };

  // ---------------------------------------------------------------- rules (RuleKinds.cs)
  W.parseRule = function (rule) {
    const r = String(rule == null ? '' : rule).trim();
    switch (r) {
      case '': case 'any': return { k: 'Any' };
      case 'ignore': return { k: 'NotChecked' };
      case 'absent': return { k: 'NotSent' };
      case 'uuid': return { k: 'UniqueId' };
      case 'json': return { k: 'Json' };
    }
    let m;
    if (r.startsWith('regex:')) return { k: 'Pattern', a: r.slice(6) };
    if (r.startsWith('in:')) return { k: 'OneOf', a: r.slice(3).split('|') };
    if ((m = /^range:(-?[\d.]*)\.\.(-?[\d.]*)$/.exec(r))) return { k: 'Between', a: m[1], b: m[2] };
    if (r.startsWith('=state.')) return { k: 'SameAsGame', a: r.slice(7) };
    if ((m = /^(!?=)event\(([A-Za-z_]\w*)(?:@([^)]*))?\)\.([A-Za-z_]\w*)$/.exec(r))) return { k: m[1] === '=' ? 'SameAsEvent' : 'DifferentFromEvent', a: m[2], b: m[3] || '', c: m[4] };
    if ((m = /^=elapsed\(([^,]+),([^)]+)\)(?:~(.+))?$/.exec(r))) return { k: 'TimeBetween', a: m[1].trim(), b: m[2].trim(), c: (m[3] || '').trim() };
    if (r.startsWith('!=')) return { k: 'Except', a: r.slice(2) };
    if (r.startsWith('=')) return { k: 'Exactly', a: r.slice(1) };
    return { k: 'Raw', a: r };
  };
  // step 4b-b: the inverse of parseRule, for the Test cases form: a kind and its boxes back into the rule text
  W.buildRule = function (k, a, b, c) {
    const t = v => String(v == null ? '' : v).trim();
    switch (k) {
      case 'Any': return 'any';
      case 'NotChecked': return 'ignore';
      case 'NotSent': return 'absent';
      case 'UniqueId': return 'uuid';
      case 'Json': return 'json';
      case 'Exactly': return '=' + t(a);
      case 'Except': return '!=' + t(a);
      case 'OneOf': return 'in:' + (Array.isArray(a) ? a : String(a || '').split(',')).map(t).filter(x => x !== '').join('|');
      case 'Between': return 'range:' + t(a) + '..' + t(b);
      case 'Pattern': return 'regex:' + t(a);
      case 'SameAsGame': return '=state.' + t(a);
      case 'SameAsEvent': return '=event(' + t(a) + (t(b) ? '@' + t(b) : '') + ').' + t(c);
      case 'DifferentFromEvent': return '!=event(' + t(a) + (t(b) ? '@' + t(b) : '') + ').' + t(c);
      case 'TimeBetween': return '=elapsed(' + t(a) + ',' + t(b) + ')' + (t(c) ? '~' + t(c) : '');
      default: return t(a);
    }
  };
  // the kinds the form offers (RuleKinds.cs labels) and the boxes each asks for
  W.ruleKinds = [['Any', 'Any value', []], ['Exactly', 'Exactly', ['Value']], ['OneOf', 'One of', ['Values, separated by commas']], ['Between', 'Between', ['From (empty = no limit)', 'To (empty = no limit)']],
    ['NotSent', 'Not sent', []], ['SameAsGame', 'Same as the game shows', ['What the game shows (level, hearts, booster.hint, …)']], ['SameAsEvent', 'Same as an earlier event', ['Event', 'Step (empty = the last one)', 'Parameter']],
    ['UniqueId', 'A unique ID', []], ['Except', 'Anything except', ['Value']], ['Pattern', 'Matches a pattern', ['Pattern (regular expression)']], ['Raw', 'Rule text (advanced)', ['Rule']]];
  // owner 2026-10-20: what each kind means, when to choose it, and an example (shown under the picked kind and in the guide)
  W.ruleHelp = {
    Any: ['The value must be sent; any value is fine.', 'Choose it when the value changes every time (a time, an id, a count you can’t know) and you only care that it is there.', 'session_time · Any value'],
    Exactly: ['One fixed value.', 'Choose it when you know the one right value for this step. Type it as the game sends it: no quotes; a number as a number.', 'level_id · Exactly 5   ·   virtual_currency_name · Exactly broom'],
    OneOf: ['Any value from a short list.', 'Choose it when several values are right, e.g. the result can be a win or a loss.', 'context · One of 0, 1'],
    Between: ['A number in a range. Leave a box empty for “or more” / “or less”.', 'Choose it for counts and amounts that may vary but must stay in bounds.', 'balance · Between 0 and (empty) = 0 or more'],
    NotSent: ['The parameter (or, with “the event itself”, the whole event) must NOT come in this step.', 'Choose it to check that something does not happen, e.g. no new game_start when a level is resumed.', 'game_start (the event itself) · Not sent'],
    SameAsGame: ['The value the game shows at that moment (the phone reads it from the game).', 'Choose it when the right value depends on where the player is: the level, the hearts, the boosters left.', 'level_id · Same as the game shows: level'],
    SameAsEvent: ['The same value an earlier event sent.', 'Choose it to tie two events together, e.g. the end of a level has the same id as its start.', 'game_over.level_id · Same as game_start (step 1) level_id'],
    UniqueId: ['A unique ID (a long code like 3f2a…-…).', 'Choose it for ids the game makes up itself.', 'session_id · A unique ID'],
    Except: ['Anything but one value.', 'Choose it when one value is wrong and every other is fine.', 'context · Anything except -1'],
    Pattern: ['Text matching a pattern (a regular expression).', 'Advanced: only when no other kind fits. ^[0-9]+$ means digits only.', 'user_id · Matches ^[0-9]+$'],
    Raw: ['Rule text as written in the sheet.', 'For developers: when you copy a rule from the sheet’s Expected column.', '=5   ·   in:0|1   ·   range:0..'],
  };
  // a quick way to pick a kind, top to bottom
  W.rulePick = [['You know the one right value', 'Exactly'], ['Several values are right', 'One of'], ['A number that may vary within limits', 'Between'],
    ['It must be the level / hearts / boosters on screen', 'Same as the game shows'], ['It must match an earlier event', 'Same as an earlier event'],
    ['It must not come at all', 'Not sent'], ['You only care that it is sent', 'Any value']];
  // what each step makes the phone do
  W.stepHelp = {
    'level.load': 'Taps Play on Home and opens the level. N = the level Home is on (level 1 when the case starts from a level played for the first time); a number = that level.',
    'level.win': 'Wins the open level the game’s own way (every fossil revealed), then leaves the win popup.',
    'booster.use': 'Taps a booster button once (the first one, or the one you pick). Usually followed by the event the booster sends.',
    'level.lose': 'Makes wrong taps until the hearts run out and the Out of Lives popup comes.',
    'level.restart': 'Taps Restart on the Out of Lives popup (right after Lose the level).',
    'home.back': 'Taps the level’s back button: the level stays saved, Home shows.',
    'level.resume': 'Taps Play again after Back to Home: the level you left comes back. Usually expects no game_start (Not sent).',
    'app.unfocus': 'Leaves the app with the phone’s Home key. The PC does it (from the QA Tool) or a person (Assisted mode). Must be followed by Come back.',
    'app.focus': 'Opens the game again after Leave the app.',
    'wait': 'Waits that many seconds, e.g. to let a timer run.',
  };
  // step 4b-b: the steps the phone plays by itself (TrackingPlay.Actions), in the testers' words; [action, words, what the box asks]
  W.stepWords = [['level.load', 'Start a level', 'level: N = the level Home is on, or a number'], ['level.win', 'Win the level', ''], ['booster.use', 'Use a booster', 'booster'],
    ['level.lose', 'Lose the level', ''], ['level.restart', 'Restart after losing', ''], ['home.back', 'Back to Home', ''], ['level.resume', 'Play again (the level you left comes back)', ''],
    ['app.unfocus', 'Leave the app (the PC presses Home)', ''], ['app.focus', 'Come back to the app', ''], ['wait', 'Wait', 'seconds']];
  function list(v) { v = v.filter(x => x !== ''); return v.length <= 1 ? (v[0] || '') : v.slice(0, -1).join(', ') + ' or ' + v[v.length - 1]; }
  function range(lo, hi) {
    lo = (lo || '').trim(); hi = (hi || '').trim();
    if (lo && hi) return 'between ' + lo + ' and ' + hi;
    if (lo) return lo + ' or more';
    if (hi) return hi + ' or less';
    return 'any number';
  }
  const digits = p => p === '^[0-9]+$' || p === '^\\d+$';
  // What a rule expects, to follow "expected": "1", "-1, 0 or 1", "1 or more", "not sent".
  W.ruleExpect = function (rule) {
    const c = W.parseRule(rule);
    switch (c.k) {
      case 'Any': return 'any value';
      case 'NotChecked': return 'not checked';
      case 'NotSent': return 'not sent';
      case 'UniqueId': return 'a unique ID';
      case 'Json': return 'JSON text';
      case 'Exactly': return c.a;
      case 'Except': return 'anything except ' + c.a;
      case 'OneOf': return list(c.a);
      case 'Between': return range(c.a, c.b);
      case 'Pattern': return digits(c.a) ? 'digits only' : 'text matching ' + c.a;
      case 'SameAsGame': return 'the ' + W.field(c.a) + ' the game shows';
      case 'SameAsEvent': return 'the same ' + c.c + ' as ' + (c.b ? c.a + ' in step ' + c.b : 'the last ' + c.a);
      case 'DifferentFromEvent': return 'a different ' + c.c + ' from ' + (c.b ? c.a + ' in step ' + c.b : 'the last ' + c.a);
      case 'TimeBetween': return 'the seconds from step ' + c.a + ' to step ' + c.b + (c.c ? ' (give or take ' + c.c + ')' : '');
      default: return 'rule ' + c.a;
    }
  };
  W.ruleShort = function (rule) {
    const c = W.parseRule(rule), e = W.ruleExpect(rule);
    switch (c.k) {
      case 'Exactly': return 'Exactly “' + c.a + '”';
      case 'OneOf': return 'One of ' + c.a.join(', ');
      default: return e.charAt(0).toUpperCase() + e.slice(1);
    }
  };

  // The Code Scanner's "expected" text ("required, long, in:-1|0|1; when level_abandoned = 1 then =-1") in plain words.
  W.plainExpected = function (text) {
    if (!text) return '';
    return String(text).split(/;\s*/).map(part => {
      let m = /^when (\S+) = (\S+) then (.+)$/.exec(part.trim());
      if (m) return W.ruleExpect(m[3]) + ' when ' + m[1] + ' is ' + m[2];
      const bits = part.split(/,\s*/).map(b => b.trim()).filter(Boolean);
      const out = [];
      for (const b of bits) {
        if (b === 'required') out.push('must be sent');
        else if (b === 'optional') out.push('may be left out');
        else if (/^(long|int|integer|double|float|string|bool|boolean)$/.test(b)) continue;
        else if (/^(=|!=|in:|range:|regex:|absent$|uuid$|json$|any$|ignore$)/.test(b)) out.push(W.ruleExpect(b));
        else out.push(b.replace(/'/g, ''));
      }
      return out.join(', ');
    }).filter(Boolean).join('; ');
  };

  // ---------------------------------------------------------------- spec rows (SpecLib Add-SpecFlat keys)
  const FIELDS = {
    unlockLevel: 'unlocks at level', untilLevel: 'last level', before: 'before it unlocks', after: 'after it unlocks', lockedLabel: 'lock label',
    tutorial: 'tutorial', note: 'note', source: 'where this comes from', description: 'what it means', name: 'name', title: 'name',
    rule: 'expected value', then: 'expected value', when: 'when', param: 'parameter', equals: 'is', required: 'must be sent', type: 'value type', conditions: 'special cases', steps: 'steps', fixture: 'start state',
    size: 'board size', banner: 'banner ads', interstitial: 'full-screen ads', knownIssue: 'known bug', payout: 'payout', price: 'price',
    priceRule: 'price', product: 'product', reachableByPlayer: 'a player can reach it', path: 'how to get there', screen: 'screen',
    notice: 'notice', flags: 'flags', events: 'events', feature: 'feature', id: 'id', action: 'action', expect: 'expected'
  };
  W.specKey = function (spec, key) {
    const parts = [];
    const re = /([A-Za-z_]\w*)(?:\[([^\]]+)\])?/g;
    let m;
    while ((m = re.exec(key))) parts.push({ f: m[1], k: m[2] });
    const out = [];
    for (let i = 0; i < parts.length; i++) {
      const p = parts[i], last = i === parts.length - 1;
      if (p.k != null) {
        if (p.f === 'unlocks' || p.f === 'features') out.push(W.feature(p.k));
        else if (p.f === 'levels') out.push('Level ' + p.k);
        else if (p.f === 'scenarios') out.push('Test case ' + p.k);
        else if (p.f === 'steps') out.push('step ' + p.k.replace(/^#/, ''));
        else if (p.f === 'entryPoints') out.push(W.screen(p.k));
        else if (p.f === 'conditions') out.push('special case ' + (+(p.k.replace('#', '')) + 1));
        else out.push(p.k.replace(/^#(\d+)$/, (x, n) => '#' + (+n + 1)));
        if (last) out.push('(whole row)');
      } else if (!(i === 0 && parts.length > 1 && /^(events|unlocks|levels|scenarios|products|outcomes|entryPoints)$/.test(p.f))) {
        out.push(last ? (FIELDS[p.f] || p.f) : (p.f === 'adsWithRemoveAds' ? 'Ads with Remove Ads owned' : (FIELDS[p.f] || p.f)));
      }
    }
    return out.join(' · ');
  };
  W.specValue = function (key, v) {
    if (v == null) return '(none)';
    const f = (/\.?([A-Za-z_]\w*)$/.exec(key) || [])[1];
    if (f === 'rule' || f === 'then') return W.ruleExpect(v);
    if (v === 'True' || v === 'true') return 'Yes';
    if (v === 'False' || v === 'false') return 'No';
    return v === '' ? '(empty)' : v;
  };

  root.QAWords = W;
})(typeof window !== 'undefined' ? window : globalThis);

#!/usr/bin/env node
/**
 * Smoke test for the browser preview (preview/).
 *
 * Loads preview/index.html in jsdom, feeds it the bundled snapshot and drives the app the way a
 * person would: the tabs, the size chips, the picks, a combination card and its jewel card, every
 * settings control, the eleven palettes and the sync button. Fails loudly if a screen renders
 * nothing, a control does nothing, or the console complains.
 *
 *     npm install jsdom          # once, anywhere on the PATH
 *     node tools/preview_smoke_test.js
 *
 * The preview is not the shipped app, but it is drawn with the study's own stylesheet and fed by the
 * same aggregation rules as MetaAnalyzer.cs, so this catches what a compiler would in the C# UI layer:
 * missing nodes, dead handlers, empty lists, broken number formatting.
 */

'use strict';

const fs = require('fs');
const path = require('path');

const { JSDOM, VirtualConsole } = require('jsdom');

const root = path.resolve(__dirname, '..', 'preview');
const read = (p) => fs.readFileSync(path.join(root, p), 'utf8');

const errors = [];
const virtualConsole = new VirtualConsole();
virtualConsole.on('jsdomError', (e) => errors.push('jsdomError: ' + e.message));
virtualConsole.on('error', (...args) => errors.push('console.error: ' + args.join(' ')));

const html = read('index.html')
  .replace('<script src="gem-tags.js"></script>', '')
  .replace('<script src="palettes.js"></script>', '')
  .replace('<script src="model.js"></script>', '')
  .replace('<script src="atrium.js"></script>', '');

const dom = new JSDOM(html, { url: 'http://localhost/preview/', runScripts: 'outside-only', virtualConsole, pretendToBeVisual: true });
const { window } = dom;
const { document } = window;

const snapshot = JSON.parse(read('data/demo-snapshot.json'));
const gemIndex = JSON.parse(read('assets/gems/index.json'));
const notables = JSON.parse(read('assets/notables.json'));
const weights = JSON.parse(read('assets/notable_weights.json'));
const costs = JSON.parse(read('assets/currency_costs.json'));
const tagColors = JSON.parse(read('assets/tag_colors.json'));

window.fetch = (url) => Promise.resolve({
  ok: true,
  json: async () => {
    const target = String(url);
    if (target.includes('gems/index.json')) return gemIndex;
    if (target.includes('notable_weights.json')) return weights;
    if (target.includes('currency_costs.json')) return costs;
    if (target.includes('tag_colors.json')) return tagColors;
    if (target.includes('notables.json')) return notables;
    return snapshot;
  },
});

// one program, the way three <script> tags share the page's global scope: jsdom's indirect eval gives
// each call its own lexical scope, which would hide the model's consts from the views
window.eval([read('gem-tags.js'), read('palettes.js'), read('model.js'),
  read('atrium.js')].join('\n'));

const q = (s) => document.querySelector(s);
const qa = (s) => [...document.querySelectorAll(s)];
const txt = (s) => (q(s) ? q(s).textContent.replace(/\s+/g, ' ').trim() : '<missing>');
const click = (node) => {
  if (!node) throw new Error('click on a missing node');
  node.dispatchEvent(new window.MouseEvent('click', { bubbles: true }));
};
const hover = (node) => node.dispatchEvent(new window.Event('pointerover', { bubbles: true }));
const unhover = (node) => node.dispatchEvent(new window.Event('pointerout', { bubbles: true }));

const wait = (ms) => new Promise((resolve) => setTimeout(resolve, ms));

const results = [];
const check = (label, ok, detail = '') =>
  results.push(`${ok ? 'PASS' : 'FAIL'}  ${label}${detail ? '  — ' + detail : ''}`);

const state = () => window.FE_MODEL.state;

/* the page's own rule for a share (preview/atrium.js pctText): whole numbers from ten up */
const fmtPct = (v) => `${v >= 10 ? Math.round(v) : v.toFixed(1)}%`;


(async () => {
  await wait(90);

  /* ── the shell ─────────────────────────────────────────────────────────── */
  const mock = q('#mock');
  check('the frame renders', !!mock && !!q('.a-body'), txt('.a-brand'));
  check('the frame wears the app\'s own green first', mock.classList.contains('t-atrium'), mock.className);
  check('the six plate layers are the app\'s graded art', qa('.a-photo img[data-plate]').length === 6,
    qa('.a-photo img[data-plate]').map((i) => i.getAttribute('src').split('/').pop()).join(' · '));
  check('the plate shown is the tab', q('.a-photo img[data-plate="clusters"]') && mock.dataset.tab === 'clusters');

  const tabs = qa('.a-bar .a-tab').map((n) => n.dataset.tab);
  check('the bar lists the study\'s five destinations',
    JSON.stringify(tabs) === JSON.stringify(['clusters', 'watchers', 'rare', 'flasks', 'economy']), tabs.join(' · '));
  check('there is no Ladder tab anywhere in the bar',
    !tabs.includes('ladder') && !qa('.a-bar nav a').some((a) => /ladder/i.test(a.textContent)),
    qa('.a-bar nav a').map((a) => a.textContent.trim()).join(' · '));
  check('settings is the gear at the end of the bar', !!q('.a-bar .a-tab-set[data-tab="settings"]'));
  check('the bar carries the sync action', !!q('.a-bar .a-sync'), txt('.a-bar .a-sync'));

  /* ── the cluster screen ────────────────────────────────────────────────── */
  const skill = state().analysis.skills.find((s) => s.name === state().selectedSkill);
  check('the title names the selected skill', txt('.a-titlerow h1') === skill.name, txt('.a-titlerow h1'));
  check('the gem art is the skill\'s own', (q('.a-gem') || {}).src?.includes('assets/gems/'), (q('.a-gem') || {}).src);
  check('the sub-line states damage and the gem\'s tags',
    /damage · [A-Z]/.test(txt('.a-sub')) && txt('.a-sub').includes(' · '), txt('.a-sub'));
  check('the sub-line\'s tooltip keeps the builds and popularity',
    /builds on the ladder · .*% popularity/.test(q('.a-sub').getAttribute('title') || ''),
    q('.a-sub').getAttribute('title'));
  check('the class chips carry the app\'s portrait art', qa('.a-classrow .a-cls').length > 0 &&
    /assets\/asc\/.+\.jpg/.test(q('.a-cls img')?.getAttribute('src') || ''), qa('.a-classrow .a-cls').length + ' classes');

  /* every picture the page asks for has to be on disk: a chip pointing at a plate that was never
     shipped draws a hole, which is how the two newest ascendancies looked before the fallback table
     sent them to their class's portrait */
  const missingArt = [...new Set(qa('img')
    .map((img) => img.getAttribute('src') || '')
    .filter((src) => src && !/^(https?:|data:)/.test(src))
    .filter((src) => !fs.existsSync(path.join(root, src.replace(/^\.?\//, '').split('?')[0]))))];
  check('every image the page asks for exists on disk', missingArt.length === 0, missingArt.join(' · '));

  /* and every name a snapshot can print has a portrait to name: the six base classes, the ascendancies
     with art of their own, and the newer ones (Reliquarian, Luminary) that wear their class's plate */
  const portraits = { ...window.FE_MODEL.BASE_CLASS, ...window.FE_MODEL.ASC_ART };
  const deadPortraits = Object.keys(portraits)
    .map((name) => ({ name, src: window.FE_MODEL.ascIcon(name) }))
    .filter(({ src }) => !src || !fs.existsSync(path.join(root, src.replace(/^\.?\//, ''))));
  check('every class name resolves to a portrait on disk', deadPortraits.length === 0,
    deadPortraits.map((row) => `${row.name} → ${row.src || '<none>'}`).join(' · '));
  /* the two ascendancies that arrived after the art drop have plates of their own: the game paints
     them with their own faces, not the Scion's, so a chip showing the Scion's is the wrong picture */
  check('the two newest ascendancies wear their own faces',
    ['Reliquarian', 'Luminary'].every((name) =>
      window.FE_MODEL.ascIcon(name) && window.FE_MODEL.ascIcon(name) !== window.FE_MODEL.ascIcon('Scion')),
    ['Reliquarian', 'Luminary'].map((n) => `${n} → ${window.FE_MODEL.ascIcon(n)}`).join(' · '));

  /* and the fallback still has to work for the class the next league invents */
  window.FE_MODEL.BASE_CLASS.__probe = 'scion';
  const probe = window.FE_MODEL.ascIcon('__probe');
  delete window.FE_MODEL.BASE_CLASS.__probe;
  check('a class newer than the art still falls back to its base class',
    probe === window.FE_MODEL.ascIcon('Scion'), `__probe → ${probe || '<none>'}`);

  /* the shares are shares of this skill's builds, so they add up to 100 rather than to the slice of
     the skill we happen to have sampled: dividing a ladder page by the skill's league-wide count is
     what made the app print "Slayer · 5%" where the site prints 34% */
  const shareSums = state().analysis.skills
    .map((s) => ({
      name: s.name,
      sum: (s.classes || []).reduce((n, c) => n + (c.percent || 0), 0),
      classes: (s.classes || []).length,
    }))
    .filter((row) => row.classes > 1);
  check('every skill\'s class shares add up to 100', shareSums.every((row) => Math.abs(row.sum - 100) <= 1),
    shareSums.filter((row) => Math.abs(row.sum - 100) > 1).map((r) => `${r.name} ${r.sum.toFixed(1)}%`).join(' | '));

  const repaired = window.FE_MODEL.repairClassShares({
    skills: [{
      name: 'Molten Strike of the Zenith',
      buildCount: 2000,
      classes: [
        { name: 'Juggernaut', count: 66, percent: 3.3 },
        { name: 'Slayer', count: 34, percent: 1.7 },
      ],
    }],
  }).skills[0].classes;
  check('a snapshot saved against the league-wide count is repaired to 66/34',
    Math.round(repaired[0].percent) === 66 && Math.round(repaired[1].percent) === 34,
    repaired.map((c) => `${c.name} ${c.percent.toFixed(1)}`).join(' · '));

  const chipTip = q('.a-classrow .a-cls').getAttribute('title') || '';
  const topClass = (skill.classes || [])[0];
  check('the chip\'s hover states the same share the data holds',
    !topClass || chipTip.includes(fmtPct(topClass.percent)), chipTip);

  /* every notable the app prices has to carry tags: nine of them have an empty modTags in the game's
     own export, and for them the card drew no chip row at all - see DERIVED_TAGS in
     tools/build_notable_weights.py */
  const untagged = Object.values(weights.notables || {}).filter((n) => !(n.tags || []).length);
  check('every notable in the weight table carries at least one tag', untagged.length === 0,
    untagged.map((n) => n.name).join(', '));

  const malice = (weights.notables || {})['overwhelming malice'];
  check('the notable that had no tags now has the ones its text names',
    !!malice && malice.tags.join(' ') === 'critical chaos damage',
    malice ? malice.tags.join(' ') : 'missing');

  /* the item text's markup must never reach a title: poe.ninja started sending a notable as
     "[affliction_notable_ancestral_echo]Ancestral Echo" and the id rode into every combination */
  const cardTitles = qa('.a-list .a-card').map((card) => card.textContent).join(' ');
  check('no combination title carries the item text\'s markup', !/\[[^\]]*\]/.test(cardTitles),
    (cardTitles.match(/\[[^\]]*\][A-Za-z ]*/g) || []).slice(0, 2).join(' | '));

  const repairedNotables = window.FE_MODEL.repairNotableNames({
    characters: [{ clusterJewels: [{ notables: [
      '[affliction_notable_ancestral_echo]Ancestral Echo',
      '[affliction_notable_sleepless_sentries|Sleepless Sentries]',
      'Repeater',
    ] }] }],
  }).characters[0].clusterJewels[0].notables;
  check('a stored marked-up notable is repaired to its name',
    repairedNotables.join(' · ') === 'Ancestral Echo · Sleepless Sentries · Repeater',
    repairedNotables.join(' · '));

  const chips = qa('.a-sizes .a-size');
  check('four size chips: all, large, medium, small', chips.length === 4, chips.map((c) => c.dataset.size).join(' · '));
  check('the chips carry counts', chips.every((c) => /^\d+$/.test(c.querySelector('b').textContent)),
    chips.map((c) => `${c.dataset.size} ${c.querySelector('b').textContent}`).join(' · '));
  check('medium is the app\'s default size', chips.find((c) => c.dataset.size === 'Medium').classList.contains('on'),
    state().size);

  const stats = qa('.a-stats .stat');
  check('three numbers: average, peak, builds', stats.length === 3 && /AVERAGE DPS/.test(txt('.a-stats')),
    stats.map((s) => s.querySelector('em').textContent).join(' · '));
  check('the three numbers are filled in', stats.every((s) => /[\d]/.test(s.querySelector('.num,.val').textContent)),
    stats.map((s) => s.querySelector('.num,.val').textContent).join(' · '));

  const cards = qa('.a-list .a-card');
  check('the list is full-width combination cards', cards.length > 0, cards.length + ' cards');
  check('the list matches what the aggregation says',
    cards.length === state().combos.length, `${cards.length} rendered / ${state().combos.length} aggregated`);
  check('every card carries a share, a build and a bar', cards.every((c) =>
    /\d/.test(c.querySelector('.a-cardpct').textContent) &&
    c.querySelector('.a-cardchar').textContent.trim().length > 0 &&
    !!c.querySelector('.bar i')));
  /* The share on a card is of the builds that run a jewel of the size the chips are on — not of every
     sampled build, and not of the leader either. Recomputed here from the profile the model publishes,
     so a denominator drifting back to the whole sample fails on the numbers rather than on the prose. */
  const benchNow = () => {
    const profile = state().analysis.profiles.get(state().selectedSkill);
    if (!profile) return 0;
    if (state().size === 'All') return profile.buildsWithJewels || 0;
    const row = (profile.sizes || []).find((s) => s.size === state().size);
    return row ? row.adopters : 0;
  };
  const cardShares = cards.map((c) => ({ combo: state().combos[Number(c.dataset.combo)], text: c.querySelector('.a-cardpct').textContent }));
  check('a card\'s share is its builds over the builds that run that size',
    cardShares.length > 0 && benchNow() > 0 && cardShares.every(({ combo, text }) =>
      Math.abs((combo.buildCount * 100) / benchNow() - parseFloat(text)) <= 0.5),
    cardShares.map(({ combo, text }) => `${combo.label}: ${combo.buildCount}/${benchNow()} = ${text}`).join(' · '));
  check('and the bar is drawn at that figure, not at the leader\'s',
    cards.every((c, i) => Math.abs(Math.round(parseFloat(c.querySelector('.bar i').parentElement.style.getPropertyValue('--pct')))
      - Math.round(parseFloat(cards[i].querySelector('.a-cardpct').textContent))) <= 1),
    cards.map((c) => `${c.querySelector('.bar i').parentElement.style.getPropertyValue('--pct')} vs ${c.querySelector('.a-cardpct').textContent}`).join(' · '));
  check('the header says what those shares are of',
    /^\d+ of \d+ sampled builds run a .*cluster jewel( · a build can wear more than one, so the shares add up past 100%)?$/
      .test(txt('.a-bench')),
    txt('.a-bench'));

  check('the first card is the selected combination', cards[0].classList.contains('on'));
  check('the card names notables and modifiers',
    /[A-Za-z]/.test(cards[0].querySelector('.a-cardbody b').textContent) &&
    cards[0].querySelectorAll('.fx-mod').length > 0,
    cards[0].querySelector('.a-cardbody b').textContent);

  /* ── the jewel card ────────────────────────────────────────────────────── */
  hover(cards[0]);
  const tip = q('#aTip');
  check('hovering a card raises its jewel card', !!tip && tip.classList.contains('on'), tip && tip.className);
  check('the card names the base and the item level',
    /Cluster Jewel/.test(txt('#aTip .a-tiphead')) && /Item Level: \d+/.test(txt('#aTip')),
    txt('#aTip .a-tiphead'));
  check('the card lists the notables it rolls', qa('#aTip .a-tipnotes i').length > 0,
    qa('#aTip .a-tipnotes i').map((n) => n.textContent).join(', '));
  check('the card is placed against the frame, not inside the row',
    tip.style.left !== '' && tip.style.top !== '', `${tip.style.left} / ${tip.style.top}`);
  unhover(cards[0]);
  check('leaving the card drops it', !tip.classList.contains('on'));

  /* ── picking a combination ─────────────────────────────────────────────── */
  const before = txt('.a-selected h2');
  const cardNodes = qa('.a-card');
  const statBefore = txt('.a-stats');
  click(cards[Math.min(2, cards.length - 1)]);
  check('picking a card re-selects the combination', txt('.a-selected h2') !== before,
    `${before} → ${txt('.a-selected h2')}`);
  /* Choosing a card patches the highlight, the three figures and the panel. The cards themselves are
     not rebuilt — re-parsing thirteen cards' art for a change of highlight is the most expensive
     thing a reader can ask for and the thing they ask for most — which no markup comparison would
     notice, so the nodes are compared by identity. */
  check('and the cards themselves are patched, not rebuilt',
    qa('.a-card').every((card, i) => card === cardNodes[i]) &&
    qa('.a-card').filter((c) => c.classList.contains('on')).length === 1,
    `${qa('.a-card').length} cards, ${qa('.a-card.on').length} lit`);
  check('and the three figures above re-read the chosen combination', txt('.a-stats') !== statBefore,
    `${statBefore} → ${txt('.a-stats')}`);
  check('the panel\'s char line names a build and its count',
    /top build · .+ · .+ build(s)?$/.test(txt('.a-charln')), txt('.a-charln'));
  check('and the share under it says what it is a share of',
    /^[\d.]+% of the builds wearing a (?:\w+ )?jewel$/.test(txt('.a-share')), txt('.a-share'));
  check('the panel lists the combination\'s notables', qa('.a-selected .fx-notable').length > 0,
    qa('.a-selected .fx-notable').map((n) => n.textContent).join(', '));
  check('the panel shows the jewel\'s level and passives', /iLvl \d+/.test(txt('.a-selgear')), txt('.a-selgear'));

  /* ── the picks ─────────────────────────────────────────────────────────── */
  /* A size chip re-scopes the columns the way a pick does: the frame, the backdrop and the gem rail
     are left alone, so the rail's nodes (and their decoded pictures) survive it. */
  const railBeforeSize = q('.a-picks');
  click(qa('.a-sizes .a-size').find((c) => c.dataset.size === 'Medium'));
  check('a size chip keeps the gem rail\'s own nodes', q('.a-picks') === railBeforeSize,
    `${qa('.a-pick').length} tiles, rail kept ${q('.a-picks') === railBeforeSize}`);

  /* ── the picks ─────────────────────────────────────────────────────────── */
  const picks = qa('.a-picks .a-pick');
  check('the pick rail offers the tracked skills', picks.length > 1, picks.length + ' picks');
  check('the picked gem is marked', picks.filter((p) => p.classList.contains('on')).length === 1);
  const otherPick = picks.find((p) => !p.classList.contains('on'));
  click(otherPick);
  check('picking a gem re-scopes the screen', txt('.a-titlerow h1') === otherPick.dataset.pick,
    `${otherPick.dataset.pick} → ${txt('.a-titlerow h1')}`);
  check('and the title\'s gem art follows it',
    (q('.a-gem') || {}).src?.includes('assets/gems/'), (q('.a-gem') || {}).src);

  /* A pick used to rebuild the whole frame: ~400 nodes parsed again and the gem row's pictures
     re-requested for a switch that leaves the chrome, the backdrop and those tiles untouched. It was
     a visible hitch between two gems. The row now survives the swap node for node — this is the
     assertion that keeps it that way, since a redraw would be invisible in the markup. */
  const pickedTile = qa('.a-picks .a-pick')[0];
  const secondPick = qa('.a-picks .a-pick')[2];
  const cardsBefore = qa('.a-card').map((c) => c.dataset.label).join('|');
  click(secondPick);
  check('picking another gem keeps the gem row\'s own nodes', qa('.a-picks .a-pick')[0] === secondPick &&
    secondPick.classList.contains('on') && !pickedTile.classList.contains('on'),
    `${qa('.a-picks .a-pick')[0].dataset.pick} first, ${secondPick.dataset.pick} on`);
  check('and the rest of the screen is rebuilt under it',
    txt('.a-titlerow h1') === secondPick.dataset.pick && qa('.a-card').map((c) => c.dataset.label).join('|') !== cardsBefore,
    `${txt('.a-titlerow h1')}: ${qa('.a-card').length} cards`);

  /* The ranking above the uniques is the selected skill's own AND the selected size's own, with that
     skill's sample as the denominator. It used to be the league-wide list under a panel about one
     gem, and then the skill's list regardless of the size chips — a second, unrelated page inside
     the panel either way. */
  const chipFor = (size) => qa('.a-sizes .a-size').find((c) => c.dataset.size === size);
  const rankNames = () => qa('.a-chipnots .a-notrow span').map((n) => n.textContent.trim());
  const profileNow = () => state().analysis.profiles.get(state().selectedSkill);
  const ownFor = (size) => {
    const rows = (profileNow().notables || []).filter((n) => size === 'All' || n.size === size);
    const seen = new Set();
    const names = [];
    for (const row of rows) {
      const key = row.name.toLowerCase();
      if (seen.has(key)) continue;
      seen.add(key);
      names.push(row.name);
      if (names.length === 7) break;
    }
    return names;
  };

  const skillBeforeRank = state().selectedSkill;
  const sizeBeforeRank = state().size;
  const zenithPick = qa('.a-picks .a-pick').find((b) => /^Molten Strike of the Zenith/.test(b.dataset.pick || ''));
  if (zenithPick) {
    click(zenithPick);
    click(chipFor('All'));
    await wait(150);

    check('the notables ranking is the selected skill\'s own',
      rankNames().length > 0 && rankNames().join('|') === ownFor('All').join('|'),
      `${rankNames().join(' · ')} | own ${ownFor('All').join(' · ')}`);
    const leagueNames = (state().analysis.global.topNotables || []).slice(0, 7).map((n) => n.name);
    check('and the league-wide ranking is not what a one-gem panel prints',
      rankNames().join('|') !== leagueNames.join('|'), `league: ${leagueNames.join(' · ')}`);
    const firstOwn = (profileNow().notables || [])[0];
    check('with this skill\'s own builds behind the share',
      !!firstOwn && (q('.a-chipnots .a-notrow')?.getAttribute('title') || '')
        .includes(`${firstOwn.count} of ${benchNow()} builds`),
      `${q('.a-chipnots .a-notrow')?.getAttribute('title')} — want ${firstOwn && firstOwn.count} of ${benchNow()} builds`);

    /* the size chips scope the ranking the way they scope the list: a medium row under the Large
       chip is the same mistake one level down */
    for (const size of ['Large', 'Medium', 'Small']) {
      click(chipFor(size));
      await wait(150);
      const names = rankNames();
      const titles = qa('.a-chipnots .a-notrow').map((row) => row.getAttribute('title') || '');
      check(`the ranking follows the ${size} chip`,
        names.length > 0 && names.join('|') === ownFor(size).join('|') &&
        titles.every((t) => new RegExp(`· ${size} ·`).test(t)),
        `${names.join(' · ')} | own ${ownFor(size).join(' · ')}`);
    }

    /* A notable is keyed by size as well as name, so with the three folded together the same one can
       sit twice — two rows reading "Wicked Pall 54%" under a row that prints no size looks like a
       rendering fault. One row per name, and the seventh slot goes to the next notable. */
    click(chipFor('All'));
    await wait(150);
    const repeatsWithin = (rows) => rows.length - new Set(rows.map((n) => n.name.toLowerCase())).size;
    const dupSkill = [...state().analysis.profiles.keys()].find((name) =>
      repeatsWithin((state().analysis.profiles.get(name).notables || []).slice(0, 7)) > 0);
    check('the sample has a skill whose top notables repeat across sizes', !!dupSkill, dupSkill || 'none');
    if (dupSkill) {
      click(qa('.a-picks .a-pick').find((b) => b.dataset.pick === dupSkill));
      await wait(150);
      const names = rankNames().map((n) => n.toLowerCase());
      const expected = ownFor('All');
      check('one row per notable, not one per size',
        new Set(names).size === names.length && names.join('|') === expected.join('|').toLowerCase(),
        `${names.join(' · ')} | own ${expected.join(' · ')}`);
    }

    click(qa('.a-picks .a-pick').find((b) => b.dataset.pick === skillBeforeRank));
    click(chipFor(sizeBeforeRank));
    await wait(150);
    check('and the ranking panel goes back to the skill and size it was on',
      state().selectedSkill === skillBeforeRank && state().size === sizeBeforeRank,
      `${state().selectedSkill} · ${state().size}`);
  } else {
    check('the demo sample has a skill with notables at every size', false, 'no Molten Strike pick');
  }

  /* ── the size chips re-aggregate ───────────────────────────────────────── */
  click(qa('.a-sizes .a-size').find((c) => c.dataset.size === 'Large'));
  check('the large chip switches the size', state().size === 'Large', state().size);
  check('the kicker says what is being listed', /large clusters/.test(txt('.a-kicker')), txt('.a-kicker'));
  check('the list is now large clusters only',
    state().combos.every((c) => c.size === 'Large'), `${qa('.a-list .a-card').length} cards`);
  check('the chosen chip is the only one lit',
    qa('.a-sizes .a-size.on').length === 1 && q('.a-sizes .a-size.on').dataset.size === 'Large');
  click(qa('.a-sizes .a-size').find((c) => c.dataset.size === 'All'));
  check('the all chip folds every size together', state().size === 'All' && /every size/.test(txt('.a-kicker')),
    txt('.a-kicker'));

  /* ── the panel's other blocks ──────────────────────────────────────────── */
  check('most used notables are ranked',
    qa('.a-chipnots .a-notrow').length > 0 && qa('.a-allnots .a-notrow').length > 0
      && qa('.a-notrow b').every((b) => /%/.test(b.textContent)),
    `${qa('.a-chipnots .a-notrow').length} chip rows, ${qa('.a-allnots .a-notrow').length} gem rows`);

  /* The row is one line: name, a bar and the share. The pool and weight are a sentence, and in the
     app a sentence in that 36px column clipped every row mid-word, so it lives on the title here and
     on `LeaderItem.DetailText` there. The bar is drawn at the share too — a bar scaled to the leader
     beside a figure that is not would be two answers to one question. */
  const notableRows = qa('.a-chipnots .a-notrow').map((row) => ({
    title: row.getAttribute('title') || '',
    figure: row.querySelector('b')?.textContent || '',
    bar: row.querySelector('i')?.style.getPropertyValue('--p') || '',
  }));
  const counted = (title) => {
    const match = title.match(/(\d+) of (\d+) builds? wearing a (\w+) jewel/);
    return match ? { count: Number(match[1]), bench: Number(match[2]) } : null;
  };
  check('a notable row states the share as a figure and the count it came from as its title',
    notableRows.length > 0 && notableRows.every((r) => /^[\d.]+%$/.test(r.figure) && counted(r.title)),
    notableRows.map((r) => `${r.figure} | ${r.title}`).join('  ||  '));
  check('and that count over that bench is that figure',
    notableRows.every((r) => {
      const c = counted(r.title);
      return c && Math.abs((c.count * 100) / c.bench - parseFloat(r.figure)) <= 0.5;
    }),
    notableRows.map((r) => {
      const c = counted(r.title);
      return c ? `${c.count}/${c.bench} = ${((c.count * 100) / c.bench).toFixed(1)} vs ${r.figure}` : r.title;
    }).join(' · '));
  check('the ranking says what its shares are of, under its caption',
    /^of the \d+ builds? wearing a (?:\w+ )?cluster jewel$/.test(txt('.a-scope')), txt('.a-scope'));
  check('the bar is drawn at the share it prints',
    notableRows.every((r) => Math.round(parseFloat(r.bar)) === Math.round(parseFloat(r.figure))),
    notableRows.map((r) => `${r.bar} vs ${r.figure}`).join(' · '));

  /* Summing a column of shares is the natural thing to do with them, and the sum is not 100% when a
     build wears two jewels of the size: it is in two rows. The header says so, but only on a sample
     that actually has such builds — on one where everybody wears a single jewel the clause would be
     noise, and leaving it off is what made 68 + 47 + 5.3 + 5.3 + 5.3 over 19 builds look broken. */
  const overlapNow = () => {
    const profile = state().analysis.profiles.get(state().selectedSkill);
    if (!profile) return false;
    const sizes = state().size === 'All' ? ['Large', 'Medium', 'Small'] : [state().size];
    const instances = sizes.reduce(
      (n, size) => n + (profile[size] || []).reduce((m, combo) => m + combo.buildCount, 0), 0);
    return instances > benchNow();
  };
  for (const size of ['All', 'Large', 'Medium', 'Small']) {
    click(chipFor(size));
    await wait(150);
    const cardSum = state().combos.reduce((n, combo) => n + (combo.buildCount * 100) / benchNow(), 0);
    const said = /shares add up past 100%/.test(txt('.a-bench'));
    check(`the header ${overlapNow() ? 'explains' : 'does not claim'} a sum past 100% on ${size}`,
      said === overlapNow() && (!said || cardSum > 100),
      `${size}: ${cardSum.toFixed(1)}% over ${state().combos.length} cards, clause ${said}`);
  }
  click(chipFor('All'));
  await wait(150);

  /* ── the whole gem's ranking, poe.ninja's passives card ─────────────────── */
  /* What the site counts over every build of the gem, not over the twenty the preview samples: the
     numbers come with the snapshot (the demo projects its sample onto the league), and the card says
     so under its caption. The size chips narrow which notables it lists — to the ones whose base can
     roll on that size — without changing the bench, because the site never splits its counts by size. */
  const gemRows = () => qa('.a-allnots .a-notrow');
  const gemRowData = () => gemRows().map((row) => ({
    name: row.querySelector('span').textContent.trim(),
    title: row.getAttribute('title') || '',
    figure: row.querySelector('b').textContent,
    bar: row.querySelector('i').style.getPropertyValue('--p'),
  }));
  const gemProfile = () => state().analysis.profiles.get(state().selectedSkill);
  const gemLadder = () => ({ rows: gemProfile().ladderNotables || [], bench: gemProfile().ladderBuilds || 0 });
  const gemExpected = (chip) => {
    const { rows } = gemLadder();
    const named = rows.length
      ? rows
        .filter((n) => chip === 'All' || window.FE_MODEL.notableSizes(n.name).includes(chip))
        .map((n) => n.name)
      : [];
    return named.slice(0, 7);
  };
  const gemCountOf = (name) => {
    const row = gemLadder().rows.find((n) => n.name === name);
    return row ? row.count : null;
  };

  check('the second ranking is the whole gem, named in its caption',
    txt('.a-captop .a-cap').toLowerCase() === `most used notables (all ${gemProfile().skill} builds)`.toLowerCase(),
    `${txt('.a-captop .a-cap')} — want all ${gemProfile().skill} builds`);
  check('and it carries no select: one category indexed, so a menu would offer one option',
    q('.a-allnots select') === null && q('.a-allnots .a-passkind') === null,
    `${q('.a-allnots select')?.tagName || q('.a-allnots .a-passkind')?.tagName} under the caption`);
  const gemsAll = gemRowData();
  check('it draws the site\'s own counts, not a rank of the sample',
    gemLadder().bench > gemProfile().sampledBuilds && gemsAll.length > 0,
    `${gemLadder().bench} builds on the ladder, ${gemProfile().sampledBuilds} sampled, ${gemsAll.length} rows`);
  check('its rows are those counts, heaviest first, one per name',
    gemsAll.map((r) => r.name).join('|') === gemExpected('All').join('|'),
    `${gemsAll.map((r) => r.name).join(' · ')} | expected ${gemExpected('All').join(' · ')}`);
  check('and each figure is that notable out of every build of the gem',
    gemsAll.length > 0 && gemsAll.every((r) => {
      const count = gemCountOf(r.name);
      const bench = gemLadder().bench;
      const share = count === null ? null : (count * 100) / bench;
      return share !== null && Math.abs(share - parseFloat(r.figure)) <= 0.5
        && Math.round(parseFloat(r.bar)) === Math.round(parseFloat(r.figure))
        && r.title.includes(`${count} of ${bench} builds on this gem's ladder`);
    }),
    gemsAll.map((r) => `${r.name}: ${r.figure} | ${r.title} | bar ${r.bar}`).join('  ||  '));
  check('it names the bench those figures are of, under its caption',
    txt('.a-allnots .a-scope') === `of the ${gemLadder().bench} builds this gem has on the ladder`,
    txt('.a-allnots .a-scope'));

  // and the chips narrow it: a notable whose base cannot roll on the size on screen is not listed,
  // while the bench underneath stays the gem's whole ladder
  for (const size of ['Large', 'Medium', 'Small']) {
    click(chipFor(size));
    await wait(150);
    const shown = gemRowData();
    const expected = gemExpected(size);
    const offChip = shown.filter((r) => !window.FE_MODEL.notableSizes(r.name).includes(size));
    check(`the whole-gem card lists only what a ${size.toLowerCase()} jewel can roll`,
      offChip.length === 0 && shown.map((r) => r.name).join('|') === expected.join('|'),
      `${shown.length} rows: ${shown.map((r) => r.name).join(' · ')} | expected ${expected.join(' · ')}`);
  }
  click(chipFor('All'));
  await wait(150);

  /* The fallback: a snapshot written before the crawler read the site's counts - or one synced in
     quick mode, which never asks per skill - has none, and the card divides the sample instead. It
     must then say "sampled": the ladder card's bench is 1,437 and this one's is 17, and the same
     sentence over both read as a mistake rather than as two populations. */
  const fallbackProfile = gemProfile();
  const keptLadder = { rows: fallbackProfile.ladderNotables, bench: fallbackProfile.ladderBuilds };
  fallbackProfile.ladderNotables = [];
  fallbackProfile.ladderBuilds = 0;
  click(chipFor('Medium'));
  await wait(150);
  const fallbackRows = gemRowData();
  const fallbackBench = (fallbackProfile.sizes || []).find((s) => s.size === 'Medium');
  check('with no census in the snapshot the card divides the sample and says it did',
    fallbackRows.length > 0
      && fallbackBench && fallbackBench.adopters > 0
      && txt('.a-allnots .a-scope') === `of the ${fallbackBench.adopters} sampled build${fallbackBench.adopters === 1 ? '' : 's'} wearing a medium jewel`
      && fallbackRows.every((r) => r.title.includes(`builds in this gem's sample`)),
    `${txt('.a-allnots .a-scope')} | ${fallbackRows[0]?.title || 'no rows'}`);

  fallbackProfile.ladderNotables = keptLadder.rows;
  fallbackProfile.ladderBuilds = keptLadder.bench;
  click(chipFor('All'));
  await wait(150);

  check('the unique switch reflects the state', q('.a-caprow .a-switch')?.getAttribute('aria-checked') === 'true');
  click(q('.a-caprow .a-switch'));
  check('switching uniques off hides the chips', q('.a-uniques').classList.contains('hidden'));
  click(q('.a-caprow .a-switch'));
  check('and switching them back shows them again', !q('.a-uniques').classList.contains('hidden'),
    txt('.a-uniques'));

  /* a unique is an item before it is a combination: the chip beside its name carries the jewel's own
     icon, not the cluster base art (Voices' purple, Megalomaniac's blue crystal). The table is one
     thing; the chip actually drawing it is another, and only a skill whose sample has a unique fills
     the section in — Ice Nova of Frostbolts is the demo's one, so click it, look, and click back. */
  check('the unique icon table names both jewels',
    window.FE_MODEL.uniqueIcon('Voices').endsWith('unique_voices.png') &&
    window.FE_MODEL.uniqueIcon('Megalomaniac').endsWith('unique_megalomaniac.png'),
    ['Voices', 'Megalomaniac'].map((n) => window.FE_MODEL.uniqueIcon(n).split('/').pop()).join(' · '));
  check('both unique icons are in the preview\'s assets',
    ['Voices', 'Megalomaniac'].every((n) => fs.existsSync(path.join(root, window.FE_MODEL.uniqueIcon(n)))),
    ['Voices', 'Megalomaniac'].map((n) => window.FE_MODEL.uniqueIcon(n)).join(' · '));

  /* The row is the *current size's* uniques, the way the app builds it (`ShowAllSizes` concatenates
     the three), and the panel's landing state is a skill whose only unique is a large jewel. That is
     the seam that made 8080 look stale: the row was pinned to medium, so picking Large — where
     Voices lives — still read "none sampled" while the app listed it. Each step here restores the
     state it found, so the checks after it see the page they expected. */
  const readChips = () => qa('.a-uniques .fx-un').map((chip) => {
    const img = chip.querySelector('img');
    return `${chip.textContent.trim()} ← ${img ? img.getAttribute('src').split('/').pop() : 'no icon'}`;
  });
  const pickSkill = (name) => click(qa('.a-picks .a-pick').find((b) => (b.dataset.pick || '').startsWith(name)));
  const pickSize = (size) => click(qa('.a-sizes .a-size').find((b) => b.dataset.size === size));

  const skillBefore = state().selectedSkill;
  const sizeBefore = state().size;
  const zenith = qa('.a-picks .a-pick').some((b) => /^Molten Strike of the Zenith/.test(b.dataset.pick || ''));

  if (zenith) {
    pickSkill('Molten Strike of the Zenith');
    pickSize('Medium');
    await wait(150);
    const emptyChip = q('.a-uniques .fx-un');
    const emptyTitle = (emptyChip && emptyChip.getAttribute('title')) || '';
    check('an empty unique row names its size and points at the one that has a jewel',
      /none at medium/.test(txt('.a-uniques')) && /large/.test(emptyTitle),
      `${txt('.a-uniques')} — ${emptyTitle}`);

    pickSize('Large');
    await wait(150);
    const atLarge = readChips();
    check('the unique row follows the size selector',
      atLarge.some((line) => /^Voices/.test(line) && /unique_voices\.png$/.test(line)), atLarge.join(' · '));

    /* and the jewel's own picture everywhere else it is drawn — the combination card's art and the
       item card it raises. A Megalomaniac card drawn over the medium base plate is the report. */
    const voicesCard = qa('.a-card').find((card) => /^Voices/.test(card.dataset.label || ''));
    const voicesArt = voicesCard && voicesCard.querySelector('.a-cardart').getAttribute('src');
    check('a unique combination card wears the jewel\'s own art',
      /unique_voices\.png$/.test(voicesArt || ''), voicesArt || 'no Voices card');

    if (voicesCard) {
      hover(voicesCard);
      await wait(80);
      const tipJewel = q('#aTip .a-tipjewel');
      check('and the item card it raises draws the same icon',
        /unique_voices\.png$/.test((tipJewel && tipJewel.getAttribute('src')) || '') &&
        /Voices/.test(txt('#aTip .a-tiphead')),
        `${txt('#aTip .a-tiphead')} — ${tipJewel && tipJewel.getAttribute('src')}`);
      unhover(voicesCard);
      await wait(80);
    }

    pickSkill('Ice Nova of Frostbolts');
    pickSize('Medium');
    await wait(150);
    const atMedium = readChips();
    check('a unique jewel chip draws the jewel\'s own icon',
      atMedium.some((line) => /^Megalomaniac/.test(line) && /unique_megalomaniac\.png$/.test(line)),
      atMedium.join(' · '));

    /* The reported card: Megalomaniac over the medium base plate. The combination is labelled by its
       notables, not by the item's name, so it is found by the gear line both surfaces print — the
       one that says "unique". */
    const megaCard = qa('.a-card').find((card) => /unique/.test(card.querySelector('.fx-gear').textContent));
    if (megaCard) {
      hover(megaCard);
      await wait(80);
      const megaTip = q('#aTip');
      const megaArt = megaTip && megaTip.querySelector('.a-tipjewel');
      check('the Megalomaniac item card draws the unique icon, not a medium plate',
        /Megalomaniac/.test(txt('#aTip .a-tiphead')) && /medium cluster jewel/i.test(txt('#aTip .a-tiphead')) &&
        /unique_megalomaniac\.png$/.test((megaArt && megaArt.getAttribute('src')) || ''),
        `${txt('#aTip .a-tiphead')} — ${megaArt && megaArt.getAttribute('src')}`);
      unhover(megaCard);
      await wait(80);
    }
  } else {
    check('the demo sample has a skill with a unique jewel to look at', false, 'no Molten Strike pick');
  }

  pickSkill(skillBefore);
  pickSize(sizeBefore);
  await wait(150);
  check('and the panel goes back to the skill and size it was on',
    state().selectedSkill === skillBefore && state().size === sizeBefore,
    `${state().selectedSkill} · ${state().size}`);

  const routes = qa('.a-routes .fx-route');
  check('three crafting routes are priced', routes.length === 3, routes.length + ' rows');
  check('each route states tries and chaos',
    routes.every((r) => /tries|cycles|sockets|fractures/.test(r.textContent) && /\dc\s*$/.test(r.textContent.trim())),
    routes.map((r) => r.textContent.replace(/\s+/g, ' ').trim()).join(' | '));
  check('the cheapest route is the one highlighted', qa('.a-routes .fx-route.best').length === 1);
  check('the craft target is the combination', txt('.a-target') === txt('.a-selected h2'),
    `${txt('.a-target')} / ${txt('.a-selected h2')}`);
  check('totals carry builds, characters and jewels', qa('.a-totals dt').length === 3 &&
    qa('.a-totals dd').every((d) => d.textContent.trim().length > 0),
    qa('.a-totals dt').map((d, i) => `${d.textContent}=${qa('.a-totals dd')[i].textContent}`).join(' · '));

  /* ── the settings page ─────────────────────────────────────────────────── */
  click(q('.a-tab-set'));
  check('the settings page takes the frame', mock.classList.contains('view-settings') && !!q('.a-settings'));
  check('it is the study\'s page: heading, two sections, foot',
    txt('.a-sethead h1') === 'Settings' && qa('.a-subtab').length === 2 && !!q('.a-setfoot'),
    qa('.a-subtab').map((s) => s.textContent).join(' · '));
  check('general has three cards', qa('.a-setcard').length === 3,
    qa('.a-setcard h2').map((h) => h.textContent).join(' · '));
  check('every row carries a control', qa('.a-setcard .a-row').every((r) =>
    r.querySelector('.a-seggroup,.a-switch,.a-val')));

  /* the floor seg re-runs the analysis — a real effect, not a label */
  const skillsBefore = state().analysis.skills.length;
  click(qa('.a-seg[data-seg="floor"]').find((s) => s.dataset.value === '2'));
  check('the popularity floor re-aggregates', state().analysis.skills.length < skillsBefore,
    `${skillsBefore} skills → ${state().analysis.skills.length}`);

  /* numbers: the other reading of the same figure */
  click(q('.a-subtab[data-subtab="general"]'));
  const compactSeg = qa('.a-seg[data-seg="numbers"]').find((s) => s.dataset.value === 'true');
  click(compactSeg);
  click(q('.a-tab[data-tab="clusters"]'));
  check('the numbers setting re-reads every figure', /,/.test(txt('.a-stats .stat .num')),
    txt('.a-stats .stat .num'));
  click(q('.a-tab-set'));
  click(qa('.a-seg[data-seg="numbers"]').find((s) => s.dataset.value === 'false'));

  /* density: a real class, so it has to reach the list */
  click(qa('.a-seg[data-seg="density"]').find((s) => s.dataset.value === 'compact'));
  check('density changes the frame, not just the switch', mock.classList.contains('is-compact'));
  click(qa('.a-seg[data-seg="density"]').find((s) => s.dataset.value === 'comfortable'));
  check('and comfortable puts it back', !mock.classList.contains('is-compact'));

  /* tooltips off is a real switch too */
  click(qa('.a-switch').find((s) => s.dataset.toggle === 'tips'));
  check('turning tooltips off marks the frame', mock.classList.contains('no-tip'));
  click(q('.a-tab[data-tab="clusters"]'));
  hover(qa('.a-list .a-card')[0]);
  check('and no jewel card is raised while it is off', !q('#aTip').classList.contains('on'));
  click(q('.a-tab-set'));
  click(qa('.a-switch').find((s) => s.dataset.toggle === 'tips'));

  /* highlight notables */
  click(qa('.a-switch').find((s) => s.dataset.toggle === 'highlight'));
  check('the highlight switch marks the frame', mock.classList.contains('no-highlight'));
  click(qa('.a-switch').find((s) => s.dataset.toggle === 'highlight'));

  /* ── the palettes ──────────────────────────────────────────────────────── */
  click(q('.a-subtab[data-subtab="themes"]'));
  const tiles = qa('.a-themes .a-theme');
  check('the themes pane lists all eleven palettes', tiles.length === 11, tiles.length + ' tiles');
  check('each tile paints every swatch the palette has',
    tiles.every((t) => t.querySelectorAll('.a-themesw i').length === 7),
    tiles.map((t) => t.querySelectorAll('.a-themesw i').length).join(','));
  check('the app\'s green is first and is worn', tiles[0].dataset.theme === 'atrium' &&
    mock.classList.contains('t-atrium'), tiles[0].dataset.theme);
  click(tiles.find((t) => t.dataset.theme === 'honey'));
  check('picking a palette repaints the frame', mock.classList.contains('t-honey'), mock.className);
  check('the chosen palette is the one marked',
    qa('.a-themes .a-theme.on').length === 1 && q('.a-themes .a-theme.on').dataset.theme === 'honey',
    qa('.a-themes .a-theme.on').map((t) => t.dataset.theme).join(' · '));
  check('the choice is remembered', window.localStorage.getItem('fe.theme') === 'honey',
    window.localStorage.getItem('fe.theme'));
  check('the foot names the palette', /Honey/.test(txt('.a-setfoot')), txt('.a-setfoot'));
  click(q('.a-themes .a-theme[data-theme="atrium"]'));
  check('and switching back works', mock.classList.contains('t-atrium') &&
    q('.a-themes .a-theme.on').dataset.theme === 'atrium');

  /* every palette the picker lists has a block in the stylesheet */
  const designsCss = read('designs/designs.css');
  const atriumCss = read('atrium.css');
  const missing = [...new Set(window.FE_THEMES.map((t) => t.id))]
    .filter((id) => !new RegExp(`\\.m-atrium\\.t-${id}\\b`).test(designsCss + atriumCss));
  check('every palette the picker offers is defined in the stylesheet', missing.length === 0,
    missing.join(', ') || '11/11');

  /* ── the four pages that are still being built ─────────────────────────── */
  for (const tab of ['watchers', 'rare', 'flasks', 'economy']) {
    click(q(`.a-tab[data-tab="${tab}"]`));
    check(`${tab} is a real page, not an empty frame`, !!q('.a-soon') && txt('.a-soon h1').length > 2,
      `${txt('.a-soon h1')} — ${txt('.a-soon .a-sub')}`);
    check(`${tab} does not wear the cluster numbers`, qa('.a-list .a-card').length === 0);
  }
  click(q('.a-tab[data-tab="clusters"]'));
  check('the cluster screen comes back', qa('.a-list .a-card').length > 0);

  /* ── sync ──────────────────────────────────────────────────────────────── */
  const sync = q('.a-sync');
  click(sync);
  check('sync puts the button in a working state', q('.a-sync').disabled === true);
  await wait(600);
  check('sync finishes and re-renders', q('.a-sync').disabled === false && !!q('.a-list .a-card'),
    qa('.a-list .a-card').length + ' cards');

  /* ── the footer ────────────────────────────────────────────────────────── */
  const status = txt('.a-status');
  check('the footer counts the sample', /builds · .* characters · .* jewels · .* combinations/.test(status), status);
  check('the footer names the snapshot and calls the sample synthetic', /snapshot .+synthetic sample/.test(status),
    status);

  /* ── nothing old survived ──────────────────────────────────────────────── */
  const index = read('index.html');
  check('the page loads the study\'s stylesheet, not a copy of it', index.includes('designs/designs.css'));
  check('the page loads three scripts', (index.match(/<script src=/g) || []).length === 3,
    (index.match(/<script src="[^"]+"/g) || []).join(' '));
  check('the old generation is gone', !fs.existsSync(path.join(root, 'app.js')) &&
    !fs.existsSync(path.join(root, 'styles.css')) && !index.includes('side-nav'));
  check('the plates are the app\'s own graded files',
    fs.readdirSync(path.join(root, 'assets/plates/app')).length === 6);

  /* ── and the console stayed quiet ──────────────────────────────────────── */
  check('no script errors', errors.length === 0, errors.slice(0, 3).join(' | '));

  /* ── report ────────────────────────────────────────────────────────────── */
  const failed = results.filter((r) => r.startsWith('FAIL'));
  for (const line of results.filter((r) => r.startsWith('FAIL'))) console.log(line);
  console.log(`\n${results.length - failed.length}/${results.length} checks passed`);
  if (failed.length) {
    console.log(`\n${failed.length} failing check(s) — see above`);
    process.exit(1);
  }
})().catch((error) => {
  console.error('the smoke test itself threw:', error);
  process.exit(1);
});

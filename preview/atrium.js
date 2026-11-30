/* ============================================================
   Forever Exiled — the preview's screens

   The app on 8081 was rebuilt from the study; this page is the same rebuild, in the same markup, on
   the same data the shipped app aggregates. designs.css is the study's own stylesheet, linked rather
   than copied, so the frame here cannot drift from the frame it was drawn in: the bar, the plate, the
   headline, the cards, the inspector and the settings page are all the study's classes driven by real
   values instead of D.

   What the preview can do that the study's mock cannot: every number is computed from the bundled
   snapshot, the size chips re-aggregate, the picks re-scope, the palette is worn and remembered, and
   every settings control changes something. Nothing here talks to the network — the app does the crawl.
   ============================================================ */

'use strict';

const TABS = ['clusters', 'watchers', 'rare', 'flasks', 'economy'];

const TAB_LABEL = {
  clusters: 'Cluster Jewels',
  watchers: "Watcher's Eyes",
  rare: 'Rare Items',
  flasks: 'Flasks',
  economy: 'Economy',
};

/* the four pages the study leaves blank and the app marks SOON, in the app's words */
const SOON = {
  watchers: {
    kicker: 'WATCHER\u2019S EYES',
    title: 'Watcher\u2019s Eyes',
    body: 'Which auras the ladder\u2019s jewels are watching, and which modifiers they actually pay for.',
  },
  rare: {
    kicker: 'RARE ITEMS',
    title: 'Rare Items',
    body: 'The rare gear around the clusters: bases, influenced mods, and what the ladder is wearing.',
  },
  flasks: {
    kicker: 'FLASKS',
    title: 'Flasks',
    body: 'Flask lineups per build — which suffixes are assumed, and which are being crafted for.',
  },
  economy: {
    kicker: 'ECONOMY',
    title: 'Economy',
    body: 'Currency costs for the crafting routes the advisor recommends, tracked across the league.',
  },
};

const PLATE = {
  clusters: 'assets/plates/app/plate_clusters.jpg',
  watchers: 'assets/plates/app/plate_watchers.jpg',
  rare: 'assets/plates/app/plate_rare.jpg',
  flasks: 'assets/plates/app/plate_flasks.jpg',
  economy: 'assets/plates/app/plate_economy.jpg',
  settings: 'assets/plates/app/plate_settings.jpg',
};

/* ─────────────────────────── small helpers ─────────────────────────── */

const pctText = (v) => `${v >= 10 ? Math.round(v) : v.toFixed(1)}%`;

/** The app formats DPS with DpsFormatter; the Numbers setting asks for the other reading. */
function dpsText(v) {
  return state.fullNumbers
    ? Math.round(v || 0).toLocaleString('en-US')
    : trimNum(v || 0);
}

function countText(v) {
  return state.fullNumbers ? Number(v || 0).toLocaleString('en-US') : fmtQty(v || 0);
}

function activeCombo() {
  return selectedCombo() || null;
}

/* What a share on this screen is a share of: the builds wearing a jewel of the size the chips are
   on (or of any size, on All). A build with no medium jewel in it could not have run a medium
   combination, so counting it in the denominator turned five players who all run the same jewel
   into 10% each. The app's `Bench` reads the same numbers off the same profile. */
function bench() {
  const profile = selectedProfile();
  if (!profile) {
    // no skill picked: the panel is showing the league's own list, so its bench is the league's
    const g = state.analysis ? state.analysis.global : null;
    if (!g) return 0;
    if (state.size === 'All') return g.buildsWithJewels || 0;
    const row = (g.sizeMix || []).find((s) => s.size === state.size);
    return row ? row.count : 0;
  }
  if (state.size === 'All') return profile.buildsWithJewels || 0;
  const row = (profile.sizes || []).find((s) => s.size === state.size);
  return row ? row.adopters : 0;
}

function shareOf(combo) {
  const total = bench();
  return total > 0 ? (combo.buildCount * 100) / total : 0;
}

/* "of the builds wearing a medium cluster jewel" — the population a share is a share of, as a phrase,
   for the places that print a figure without room for the whole sentence. */
function scopeSentence() {
  return `of the builds wearing a ${state.size === 'All' ? 'cluster' : state.size.toLowerCase()} jewel`;
}

/* The sentence the header prints so a 40% beside a league total of 4,195 cannot be misread. */
function benchSentence() {
  const profile = selectedProfile();
  if (!profile) return '';
  const total = bench();
  if (!total) return '';
  const unit = state.size === 'All' ? 'cluster jewel' : `${state.size.toLowerCase()} cluster jewel`;
  return `${total} of ${profile.sampledBuilds} sampled build${profile.sampledBuilds === 1 ? '' : 's'} run a ${unit}`;
}

/* How many (build, combination) pairs the chip's list is made of. More than `bench()` means some
   build wears more than one jewel of that size, which is why the shares can add up past 100%: the
   figure on a card is the builds running that combination, and a build with two large jewels is in
   two rows. */
function comboInstances() {
  const profile = selectedProfile();
  if (!profile) return 0;
  const sizes = state.size === 'All' ? SIZES : [state.size];
  return sizes.reduce((n, size) => n + (profile[size] || []).reduce((m, c) => m + c.buildCount, 0), 0);
}

function sharesOverlap() {
  return comboInstances() > bench();
}

/* The line under the header. The clause about builds wearing more than one jewel is only there when
   the sample has such builds: saying it on a sample where everyone wears one would be noise, and
   leaving it off is what made 68 + 47 + 5.3 + 5.3 + 5.3 look like a broken total. */
function benchLine() {
  const sentence = benchSentence();
  if (!sentence) return '';
  return sharesOverlap()
    ? `${sentence} · a build can wear more than one, so the shares add up past 100%`
    : sentence;
}

function combosFor(size) {
  const profile = selectedProfile();
  if (!profile) return [];
  if (size === 'All') {
    return [...profile.Large, ...profile.Medium, ...profile.Small]
      .sort((a, b) => b.buildCount - a.buildCount || b.percentOfBuilds - a.percentOfBuilds);
  }
  return (profile[size] || []).slice();
}

/** Everything the combinations list shows: the size, the uniques switch, the iLvl floor. */
function listCombos() {
  let combos = combosFor(state.size);
  if (!state.showUniques) combos = combos.filter((c) => !isUniqueCombo(c));
  if (!state.includeLowItemLevel) {
    combos = combos.filter((c) => (c.representative.itemLevel || 0) >= 68);
  }
  state.combos = combos;
  if (state.selectedCombo >= combos.length) state.selectedCombo = 0;
  return combos;
}

const sizeLabel = (size) => (size === 'All' ? 'All' : size);

/* ─────────────────────────── the frame ─────────────────────────── */

function photoHtml() {
  return Object.entries(PLATE)
    .map(([tab, src]) => `<img data-plate="${tab}" src="${src}" alt="">`)
    .join('');
}

function tabsHtml() {
  return TABS.map((tab) => `
    <a class="a-tab${state.tab === tab ? ' on' : ''}" data-tab="${tab}"
       aria-current="${state.tab === tab ? 'page' : 'false'}">${TAB_LABEL[tab]}</a>`).join('');
}

function barHtml() {
  return `
  <header class="a-bar">
    <span class="a-brand"><img src="assets/logo.png" alt="">forever exiled</span>
    <nav class="a-tabs">${tabsHtml()}<span class="a-navsep"></span>
      <a class="a-tab-set${state.tab === 'settings' ? ' on' : ''}" data-tab="settings" aria-label="Settings">
        <svg viewBox="0 0 24 24" width="15" height="15" fill="none" stroke="currentColor" stroke-width="1.7"
             stroke-linecap="round" aria-hidden="true"><circle cx="12" cy="12" r="3.1"></circle>
          <circle cx="12" cy="12" r="7.6" stroke-dasharray="2.4 4.1"></circle>
          <path d="M12 1.9v2.4M12 19.7v2.4M3.1 12h2.4M18.5 12h2.4"></path></svg>
        <span>Settings</span></a>
    </nav>
    <div class="a-barright">
      <button class="a-sync" data-sync${state.syncing ? ' disabled' : ''}>
        ${state.syncing ? 'Sampling…' : 'Sync ladder'}</button>
    </div>
  </header>`;
}

/* ─────────────────────────── the cluster screen ─────────────────────────── */

function sizeChipsHtml() {
  const profile = selectedProfile();
  const chips = ['All', ...SIZES].map((size) => {
    const n = profile ? combosFor(size).length : 0;
    const on = state.size === size ? ' on' : '';
    const dim = n ? '' : ' dim';
    return `<button class="a-size${on}${dim}" data-size="${size}" title="${size} cluster combinations">
      <span>${sizeLabel(size)}</span><b>${n}</b></button>`;
  }).join('');
  return `<div class="a-sizes" role="group" aria-label="Cluster size">${chips}</div>`;
}

function kickerHtml() {
  const profile = selectedProfile();
  const combos = listCombos();
  const level = state.size === 'All' ? 'every size' : `${state.size.toLowerCase()} clusters`;
  const n = combos.length;
  return `<p class="a-kicker">Cluster Jewels · ${level} · ${n} combination${n === 1 ? '' : 's'}</p>`;
}

/* What the shares below are of, on its own line: `3,951 of 4,195 sampled builds run a medium cluster
   jewel` does not fit beside the chips at any window this screen is used at, and a header that ends
   in an ellipsis half-way through the denominator is worse than no denominator. */
function benchLineHtml() {
  const sentence = benchLine();
  return sentence ? `<p class="a-bench">${sentence}</p>` : '';
}

// A gem's tags, in the game's order, from the table tools/build_gem_tags.py writes for both the app
// and this preview - so the byline under the title cannot say one thing here and another in the app.
function tagsOfGem(name) {
  const table = (typeof window !== 'undefined' && window.GEM_TAGS) || {};
  return table[name] || [];
}

function titleHtml() {
  const skill = selectedSkillStat();
  if (!skill) return '';
  const combo = activeCombo();
  const gem = gemIcon(skill.name);
  const classes = (skill.classes || []).slice(0, 3).map((c) => {
    const art = ascIcon(c.name);
    return `<span class="a-cls" title="${esc(c.name)} · ${pctText(c.percent)} of this skill's builds">
      ${art ? `<img src="${art}" alt="${esc(c.name)}">` : ''}${esc(c.name)}</span>`;
  }).join('');
  const char = combo
    ? `<span class="a-char" title="the build running this combination">
         <b>${esc(combo.topBuildName || '—')}</b>
         <em>${combo.topBuildClass ? esc(combo.topBuildClass) : 'unknown class'} · lvl ${
           (skill.topBuilds || []).find((b) => b.name === combo.topBuildName)?.level || '—'}</em></span>`
    : '';
  return `
  <div class="a-titlerow">
    ${gem ? `<img class="a-gem" src="${gem}" alt="">` : ''}
    <div class="a-titlebody">
      <h1>${esc(skill.name)}</h1>
      <p class="a-sub" title="${esc(`${countText(skill.buildCount)} builds on the ladder · ${
        pctText(skill.popularityPercent)} popularity`)}">${esc(skill.damageType || 'Unknown')} damage${
        tagsOfGem(skill.name).length ? ' · ' + tagsOfGem(skill.name).map(esc).join(' · ') : ''}</p>
      <div class="a-meta">${char}${classes ? `<span class="a-classrow">${classes}</span>` : ''}</div>
    </div>
  </div>`;
}

function statsHtml() {
  const combo = activeCombo();
  const skill = selectedSkillStat();
  if (!skill) return '';
  const average = combo ? combo.averageDps : skill.averageDps;
  const peak = combo ? combo.peakDps : skill.peakDps;
  const builds = combo ? combo.buildCount : skill.buildCount;
  return `
  <div class="a-stats">
    <div class="stat"><em>AVERAGE DPS</em><b class="num">${dpsText(average)}</b></div>
    <div class="stat"><em>PEAK DPS</em><b class="val">${dpsText(peak)}</b></div>
    <div class="stat"><em>BUILDS</em><b class="val">${countText(builds)}</b></div>
  </div>`;
}

/** The jewel, written the way the item card writes it — name, base, level, passives, mods, notables. */
function tipInner(combo) {
  const jewel = combo.representative || {};
  const name = jewel.itemName || jewel.baseType || `${jewel.size} Cluster Jewel`;
  const mods = [];
  if (jewel.grantType) mods.push(jewel.grantType);
  if (jewel.effectPercent > 0) mods.push(`${jewel.effectPercent}% increased Effect`);
  return `
    <span class="a-tiphead"><b>${esc(name)}</b><em>${esc(jewel.baseType || `${jewel.size} Cluster Jewel`)}</em></span>
    <span class="a-tipbody">
      <span class="a-tipline">Item Level: ${jewel.itemLevel || '—'}</span>
      <span class="a-tipline">Adds ${jewel.passives != null ? jewel.passives : '—'} Passive Skills${
        jewel.fractured ? ' (fractured)' : ''}${jewel.corrupted ? ' (corrupted)' : ''}</span>
      ${jewel.jewelSockets ? `<span class="a-tipline">${jewel.jewelSockets} Jewel Socket${
        jewel.jewelSockets > 1 ? 's' : ''}</span>` : ''}
      <span class="a-tipmods">${mods.map((m) => `<i>${esc(m)}</i>`).join('')}</span>
      <span class="a-tipnotes">${(jewel.notables || []).map((n) => `<i>${esc(n)}</i>`).join('')}</span>
      <img class="a-tipjewel" src="${jewelIcon(combo.size, jewel.itemName)}" alt="">
    </span>`;
}

function cardHtml(combo, index) {
  const mods = [];
  if (combo.grantType) mods.push(`<i class="fx-mod">${esc(combo.grantType)}</i>`);
  if (combo.effectPercent > 0) mods.push(`<i class="fx-mod">${combo.effectPercent}% increased Effect</i>`);
  const jewel = combo.representative || {};
  const gear = [
    jewel.itemLevel ? `iLvl ${jewel.itemLevel}` : null,
    esc(combo.passivesLabel),
    isUniqueCombo(combo) ? 'unique' : null,
  ].filter(Boolean).join(' · ');
  return `
  <button class="a-card${index === state.selectedCombo ? ' on' : ''}" data-combo="${index}"
          data-label="${esc(combo.label)}" data-cluster-size="${combo.size}">
    <img class="a-cardart" src="${jewelIcon(combo.size, jewel.itemName)}" alt="">
    <span class="a-cardbody">
      <b>${esc(combo.label)}</b>
      <span class="fx-mods">${mods.join('')}</span>
      <span class="fx-gear">${gear}</span>
      <span class="bar" style="--pct:${Math.min(100, Math.round(shareOf(combo)))}%"><i></i></span>
    </span>
    <span class="a-cardright">
      <b class="a-cardpct" title="${benchSentence()}">${pctText(shareOf(combo))}</b>
      <em class="a-cardchar" title="the build running this combination">${esc(combo.topBuildName || '—')}</em>
    </span>
  </button>`;
}

function emptyHtml() {
  const size = state.size === 'All' ? 'cluster' : `${state.size.toLowerCase()} cluster`;
  return `
  <div class="a-empty">
    <img src="${SIZE_IMG[state.size === 'All' ? 'Medium' : state.size] || SIZE_IMG.Medium}" alt="">
    <h2>No ${size} combinations${state.showUniques ? '' : ' (uniques hidden)'}</h2>
    <p>${selectedProfile()
      ? 'No build in this snapshot runs that size. Switch the size chip, or sync the ladder for a fresher sample.'
      : 'Pick a skill from the panel to see its combinations.'}</p>
  </div>`;
}

function mainHtml() {
  const combos = state.tab === 'clusters' ? listCombos() : [];
  return `
  <section class="a-main">
    <div class="a-headline">${kickerHtml()}${sizeChipsHtml()}</div>
    ${benchLineHtml()}
    ${titleHtml()}
    ${statsHtml()}
    <div class="a-list">${combos.length ? combos.map(cardHtml).join('') : emptyHtml()}</div>
  </section>`;
}

function picksHtml() {
  // every gem, the chosen one first: the picker is the only way to another skill, so it cannot be a
  // top-eight. It wraps under the panel at the study's 34px tile, 26px art.
  const all = visibleSkills();
  const target = all.find((sk) => sk.name === state.selectedSkill) || all[0];
  const skills = target ? [target, ...all.filter((sk) => sk !== target)] : [];
  return `<div class="a-picks">${skills.map((sk) => `
    <button class="a-pick${sk.name === state.selectedSkill ? ' on' : ''}" data-pick="${esc(sk.name)}"
            title="${esc(sk.name)} — ${countText(sk.buildCount)} builds" aria-label="${esc(sk.name)}">
      <img src="${gemIcon(sk.name)}" alt="">
    </button>`).join('')}</div>`;
}

/* What a notable row says on hover. The row itself is one line: the name, a bar drawn at the share
   and the share — the study's 54/36px columns leave room for nothing else, and a sentence in the
   figure's column was clipped mid-word in the app. The sentence lives here, and the app's
   `LeaderItem.DetailText` is built to the same shape so the two read alike.

   The share it prints is over the same bench the cards use — the builds wearing a jewel of the chip's
   size, or of any size on All — so one panel never answers with two populations. */

function notableShare(n) {
  const total = bench();
  return total > 0 ? (n.count * 100) / total : 0;
}

function notableTitle(n) {
  const total = bench();
  const builds = total > 0
    ? state.size === 'All'
      ? `${n.count} of ${total} build${total === 1 ? '' : 's'} wearing a cluster jewel`
      : `${n.count} of ${total} build${total === 1 ? '' : 's'} wearing a ${state.size.toLowerCase()} jewel`
    : `${n.count} build${n.count === 1 ? '' : 's'}`;
  const pool = notablePool(n.name, n.size);
  const weight = pool ? notableWeight(n.name, pool.tag) : null;
  const tail = pool && weight ? ` · ${pool.label} pool · weight ${Number(weight).toLocaleString('en-US')}` : '';
  return esc(`${n.name} · ${n.size} · ${builds}${tail}`);
}

/* poe.ninja's passives card, cluster tab: the same notables over every build of the gem rather than the
   snapshot's sample of it, so it answers "what do these builds run" at ladder scale. It carried a select
   with a single entry — every category it could offer is data the snapshot never fetches — and one
   option behind a chevron is a menu pretending to be a choice. */

/* What the second ranking is drawn from: poe.ninja's own per-notable counts over every build of the
   gem when it published them, this skill's sample when it did not. Either way the bench is named, and
   either way the size chips narrow the rows — to the notables whose base can roll on that size. */
function gemRanking() {
  const profile = selectedProfile();
  const ladder = profile ? profile.ladderNotables || [] : [];
  const ladderBench = profile ? profile.ladderBuilds || 0 : 0;
  const chip = state.size === 'All' ? null : state.size;

  if (ladder.length && ladderBench > 0) {
    const rows = ladder
      .filter((n) => !chip || notableSizes(n.name).includes(chip))
      .map((n) => ({ name: n.name, count: n.count, size: chip || notableSizes(n.name)[0] || 'Medium' }));
    return {
      rows,
      bench: ladderBench,
      phrase: "on this gem's ladder",
      scope: `of the ${ladderBench} build${ladderBench === 1 ? '' : 's'} this gem has on the ladder`,
    };
  }

  // the sample's own list, one row per name — the same list the ranking above draws on, narrowed by
  // the same chip and divided by the same bench
  const seen = new Set();
  const rows = (profile ? profile.notables || [] : [])
    .filter((n) => !chip || n.size === chip)
    .filter((n) => (seen.has(n.name.toLowerCase()) ? false : seen.add(n.name.toLowerCase())));
  const total = bench();
  const unit = chip ? `${chip.toLowerCase()} jewel` : 'cluster jewel';
  // "sampled" where the ladder says nothing: the two benches are 17 and 1,437 on the same sentence
  // otherwise, and the smaller one reads as a mistake rather than as the sample it is
  return {
    rows,
    bench: total,
    phrase: "in this gem's sample",
    scope: total > 0 ? `of the ${total} sampled build${total === 1 ? '' : 's'} wearing a ${unit}` : '',
  };
}

function gemShare(n, total) {
  return total > 0 ? (n.count * 100) / total : 0;
}

function allNotablesHtml() {
  const profile = selectedProfile();
  if (!profile) return '';
  const gem = gemRanking();
  const rows = gem.rows.slice(0, 7);
  if (!rows.length) return '';
  const scope = gem.scope ? `<p class="a-scope">${esc(gem.scope)}</p>` : '';
  return `
  <div class="a-allnots">
    <div class="a-captop">
      <p class="a-cap">Most used notables (all ${esc(profile.skill)} builds)</p>
    </div>${scope}
    <div class="a-notlist">${rows.map((n) => `
      <div class="a-notrow" title="${esc(n.name)} · ${esc(n.size)} · ${n.count} of ${gem.bench} builds ${esc(gem.phrase)}">
        <span>${esc(n.name)}</span><i style="--p:${Math.min(100, Math.round(gemShare(n, gem.bench)))}%"></i><b>${pctText(gemShare(n, gem.bench))}</b>
      </div>`).join('')}</div>
  </div>`;
}

function notablesHtml() {
  // the skill on screen's own notables, not the league's: with a skill selected and no cluster
  // sample of its own the section goes away, rather than borrowing someone else's ranking
  const profile = selectedProfile();
  const ranked = (profile ? (profile.notables || []) : (state.analysis.global.topNotables || []))
    // the size chips scope it the way they scope the list: Large prints what this skill rolls on
    // large jewels, All folds the three together
    .filter((n) => state.size === 'All' || n.size === state.size);
  // One row per notable. The list is keyed by size as well as name — the same notable can be rolled
  // on a large and on a medium jewel — but the row prints name / bar / share and has nowhere to say
  // which, so two lines reading "Wicked Pall 54%" looked like a rendering fault. The stronger entry
  // is the one kept, and its tooltip names the size.
  const seen = new Set();
  const rows = ranked.filter((n) => {
    const key = n.name.toLowerCase();
    if (seen.has(key)) return false;
    seen.add(key);
    return true;
  }).slice(0, 7);
  if (!rows.length) return '';
  const total = bench();
  const unit = state.size === 'All' ? 'cluster jewel' : `${state.size.toLowerCase()} cluster jewel`;
  const scope = total > 0
    ? `<p class="a-scope">of the ${total} build${total === 1 ? '' : 's'} wearing a ${unit}</p>`
    : '';
  return `
  <p class="a-cap">Most used notables</p>${scope}
  <div class="a-notlist a-chipnots">${rows.map((n) => `
    <div class="a-notrow" title="${notableTitle(n)}">
      <span>${esc(n.name)}</span><i style="--p:${Math.min(100, Math.round(notableShare(n)))}%"></i><b>${pctText(notableShare(n))}</b>
    </div>`).join('')}</div>`;
}

/* Nothing in this size, but something in another: saying "none sampled" left a reader who had just
   picked large staring at a dead row, unsure whether the panel had updated at all. */
function emptyUniques() {
  const size = state.size === 'All' ? 'All' : state.size;
  const elsewhere = ['Large', 'Medium', 'Small']
    .filter((other) => other !== size && combosFor(other).some(isUniqueCombo))
    .map((other) => other.toLowerCase());
  if (size === 'All') {
    return `<span class="fx-un" title="no unique cluster jewel in the sample">none sampled</span>`;
  }
  const title = `no unique cluster jewel among this skill's ${size.toLowerCase()} combinations${
    elsewhere.length ? ` — it runs one at ${elsewhere.join(' / ')}` : ''}`;
  return `<span class="fx-un" title="${esc(title)}">none at ${size.toLowerCase()}</span>`;
}

function uniquesHtml() {
  // The app builds this row from the current size's combinations — `ShowAllSizes` concatenates the
  // three — so the preview cannot pin it to medium. It did, and the seam showed the moment a skill's
  // only unique was a large jewel: pick Large and the app lists Voices while 8080 said "none sampled".
  const pool = state.size === 'All'
    ? ['Large', 'Medium', 'Small'].flatMap((size) => combosFor(size))
    : combosFor(state.size);
  const inSize = pool.filter(isUniqueCombo);
  const uniques = [...new Set(inSize.map((c) => c.representative.itemName || c.label))].slice(0, 3);
  const chips = uniques.length
    ? uniques.map((name) => {
      const match = inSize.filter((c) => (c.representative.itemName || c.label) === name);
      const share = match.reduce((n, c) => n + c.percentOfBuilds, 0);
      const icon = uniqueIcon(name);
      return `<span class="fx-un" title="${esc(name)} — ${match.length} combination${
        match.length === 1 ? '' : 's'}">${icon ? `<img src="${icon}" alt="">` : ''}${
        esc(name)}<span>${pctText(share)}</span></span>`;
    }).join('')
    : emptyUniques();

  return `
  <div class="a-caprow">
    <p class="a-cap">Unique cluster jewels</p>
    <button class="a-switch${state.showUniques ? ' on' : ''}" data-toggle="uniques"
            role="switch" aria-checked="${state.showUniques}"
            aria-label="Show unique cluster jewels"><i></i></button>
  </div>
  <span class="a-uniques${state.showUniques ? '' : ' hidden'}">${chips}</span>`;
}

function craftHtml() {
  const combo = activeCombo();
  if (!combo) return '';
  const { target, routes } = craftRoutes(combo);
  if (!target) return '';
  const list = routes.slice(0, 3);
  const best = list.reduce((min, r) => (min === null || r.chaos < min ? r.chaos : min), null);
  const rows = list.map((r) => `
    <div class="fx-route${r.chaos === best ? ' best' : ''}" title="${esc(r.note || r.name)}">
      <b>${esc(r.name)}</b><span>${fmtQty(r.tries)} ${esc(r.unit || 'tries')}</span><span>${fmtQty(r.chaos)}c</span>
    </div>`).join('');
  return `
  <p class="a-cap">Crafting — ${list.length || 3} routes</p>
  <b class="a-target" data-craft-combo>${esc(combo.label)}</b>
  <span class="fx-routes a-routes">${rows || '<div class="fx-route"><b>no route priced</b><span></span><span></span></div>'}</span>
  <p class="a-note" style="margin:6px 0 0">iLvl ${target.minimumLevel} ${esc(target.label)} · ${
    target.unavailable.length ? `${target.unavailable.length} notable(s) need a higher base` : 'every notable fits'}</p>`;
}

function totalsHtml() {
  const g = state.analysis.global;
  return `
  <dl class="a-totals">
    <dt>Builds</dt><dd>${countText(g.totalBuildsInLeague)}</dd>
    <dt>Characters</dt><dd>${countText(g.charactersSampled)}</dd>
    <dt>Jewels</dt><dd>${countText(g.jewelsCatalogued)}</dd>
  </dl>`;
}

function panelHtml() {
  const combo = activeCombo();
  const skill = selectedSkillStat();
  if (!combo) {
    return `<aside class="a-panel">${picksHtml()}
      <p class="a-cap">Selected combination</p>
      <p class="a-note">Nothing selected — every card in the list can be picked.</p>
      ${totalsHtml()}</aside>`;
  }
  const jewel = combo.representative || {};
  const mods = [];
  if (combo.grantType) mods.push(`<i class="fx-mod">${esc(combo.grantType)}</i>`);
  if (combo.effectPercent > 0) mods.push(`<i class="fx-mod">${combo.effectPercent}% increased Effect</i>`);
  const gear = [jewel.itemLevel ? `iLvl ${jewel.itemLevel}` : null, esc(combo.passivesLabel)]
    .filter(Boolean).join(' · ');

  return `
  <aside class="a-panel">
    <div class="a-selected">
      <p class="a-cap">Selected combination</p>
      <h2>${esc(combo.label)}</h2>
      <p class="a-charln">top build · <b>${esc(combo.topBuildName || '—')}</b>${
        combo.topBuildClass ? ` · ${esc(combo.topBuildClass)}` : ''} · ${countText(combo.buildCount)} ${
        combo.buildCount === 1 ? 'build' : 'builds'}</p>
      ${skill ? `<p class="a-share">${pctText(shareOf(combo))} ${scopeSentence()}</p>` : ''}
      <span class="fx-notables">${(combo.notables || []).map((n) => `<i class="fx-notable">${esc(n)}</i>`).join('')}</span>
      <span class="fx-mods">${mods.join('')}</span>
      <span class="a-selgear fx-gear">${gear}</span>
      <span class="a-selbar"><span class="bar" style="--pct:${Math.min(100, Math.round(shareOf(combo)))}%"><i></i></span></span>
    </div>
    ${picksHtml()}
    ${notablesHtml()}
    ${allNotablesHtml()}
    <div class="a-dotrule" aria-hidden="true"></div>
    ${uniquesHtml()}
    ${craftHtml()}
    ${totalsHtml()}
  </aside>`;
}

/* ─────────────────────────── the pages the study leaves blank ─────────────────────────── */

function soonHtml(tab) {
  const page = SOON[tab];
  return `
  <section class="a-soon">
    <p class="a-kicker">${page.kicker}</p>
    <h1>${page.title}</h1>
    <p class="a-sub">${page.body}</p>
    <span class="a-soontag">Coming soon</span>
  </section>`;
}

/* ─────────────────────────── settings ─────────────────────────── */

const FLOORS = [
  { label: '0.5%', value: 0.5 },
  { label: '1%', value: 1 },
  { label: '2%', value: 2 },
];

const REFRESH = [
  { label: 'Off', value: 0 },
  { label: '5 min', value: 5 },
  { label: '15 min', value: 15 },
  { label: '1 h', value: 60 },
];

function segHtml(rows, current, key, label) {
  return `<div class="a-seggroup" role="group" aria-label="${label}">${rows.map((row) => `
    <button class="a-seg${row.value === current || row.label === current ? ' on' : ''}"
            data-seg="${key}" data-value="${esc(String(row.value ?? row.label))}">${esc(row.label)}</button>`).join('')}</div>`;
}

function switchHtml(key, on, label) {
  return `<button class="a-switch${on ? ' on' : ''}" data-toggle="${key}" role="switch"
    aria-checked="${on}" aria-label="${esc(label)}"><i></i></button>`;
}

function generalPaneHtml() {
  const snap = state.snapshot;
  const d = state.settings;
  return `
  <div class="a-setpane" data-pane="general"${state.subtab === 'general' ? '' : ' hidden'}>
    <div class="a-setcards">
      <section class="a-setcard">
        <h2>Ladder</h2>
        <div class="a-row"><span>Popularity floor</span>${segHtml(FLOORS, d.floor, 'floor', 'Popularity floor')}</div>
        <div class="a-row"><span>Snapshot</span><b class="a-val">${esc(snap.snapshotName || snap.snapshotVersion)}</b></div>
        <div class="a-row"><span>Auto-refresh</span>${segHtml(REFRESH, d.refresh, 'refresh', 'Auto-refresh')}</div>
        <div class="a-row"><span>Tier depth</span><b class="a-val">${d.depth} builds</b></div>
        <div class="a-row"><span>Request pacing</span><b class="a-val">${d.pacing} req/s</b></div>
      </section>

      <section class="a-setcard">
        <h2>Cluster jewels</h2>
        <div class="a-row"><span>Show unique cluster jewels</span>${switchHtml('uniques', state.showUniques, 'Show unique cluster jewels')}</div>
        <div class="a-row"><span>Show item tooltip on hover</span>${switchHtml('tips', state.showTips, 'Show item tooltip on hover')}</div>
        <div class="a-row"><span>Include jewels under iLvl 68</span>${switchHtml('lowIlvl', state.includeLowItemLevel, 'Include jewels under iLvl 68')}</div>
        <div class="a-row"><span>Highlight notables in lists</span>${switchHtml('highlight', state.highlightNotables, 'Highlight notables in lists')}</div>
      </section>

      <section class="a-setcard">
        <h2>Display</h2>
        <div class="a-row"><span>Density</span>${segHtml([{ label: 'Comfortable', value: 'comfortable' }, { label: 'Compact', value: 'compact' }], d.density, 'density', 'Density')}</div>
        <div class="a-row"><span>Numbers</span>${segHtml([{ label: '34.5M', value: false }, { label: '34,532,119', value: true }], state.fullNumbers, 'numbers', 'Number format')}</div>
        <div class="a-row"><span>Palette</span><b class="a-val">${esc(themeById(state.theme).label)} · ${esc(themeById(state.theme).tag)}</b></div>
      </section>
    </div>
  </div>`;
}

function themesPaneHtml() {
  const tiles = themeList().map((theme) => `
    <button class="a-theme${theme.id === state.theme ? ' on' : ''}" data-theme="${theme.id}"
            aria-pressed="${theme.id === state.theme}" title="${esc(theme.label)} — ${esc(theme.tag)}">
      <span class="a-themesw">${theme.swatches.map((c) => `<i style="background:${c}"></i>`).join('')}</span>
      <b>${esc(theme.label)}</b>
      <em>${esc(theme.tag)}</em>
    </button>`).join('');
  return `
  <div class="a-setpane" data-pane="themes"${state.subtab === 'themes' ? '' : ' hidden'}>
    <p class="a-sethint">The app's eleven palettes. Pick one and the whole frame changes under it — chrome,
      values, modifiers and the plate with it. The choice is remembered on this device, the way the app
      remembers it in settings.json.</p>
    <div class="a-themes">${tiles}</div>
  </div>`;
}

function settingsHtml() {
  const theme = themeById(state.theme);
  return `
  <div class="a-settings" role="tabpanel" aria-label="Settings">
    <div class="a-sethead">
      <h1>Settings</h1>
      <p>Stored on this device. Applies to every snapshot and every page — the same settings the app keeps.</p>
    </div>

    <div class="a-subtabs" role="tablist" aria-label="Settings sections">
      <button class="a-subtab${state.subtab === 'general' ? ' on' : ''}" role="tab" data-subtab="general"
              aria-selected="${state.subtab === 'general'}">General</button>
      <button class="a-subtab${state.subtab === 'themes' ? ' on' : ''}" role="tab" data-subtab="themes"
              aria-selected="${state.subtab === 'themes'}">Themes</button>
    </div>

    ${generalPaneHtml()}
    ${themesPaneHtml()}

    <div class="a-setfoot">
      <span class="a-note">${esc(theme.label)} · ${esc(theme.tag)} · preview build, v0.9.4</span>
      <div class="a-setbtns">
        <button class="a-btn" data-return>Close</button>
      </div>
    </div>
  </div>`;
}

/* ─────────────────────────── the footer ─────────────────────────── */

function statusHtml() {
  const g = state.analysis ? state.analysis.global : null;
  const snap = state.snapshot;
  const counts = g
    ? `${countText(g.totalBuildsInLeague)} builds · ${countText(g.charactersSampled)} characters · ${
      countText(g.jewelsCatalogued)} jewels · ${countText(g.combosFound)} combinations`
    : 'loading…';
  const source = snap
    ? `snapshot ${esc(snap.snapshotName || snap.snapshotVersion)}${isSynthetic() ? ' · synthetic sample' : ''}`
    : 'no snapshot';
  return `<span>${counts}</span><span>${source}</span>`;
}

/* ─────────────────────────── draw ─────────────────────────── */

function frameHtml() {
  const cls = [
    'mock', 'm-atrium', `t-${state.theme}`,
    state.tab === 'settings' ? 'view-settings' : `view-${state.tab}`,
    state.settings.density === 'compact' ? 'is-compact' : '',
    state.highlightNotables ? '' : 'no-highlight',
    state.showTips ? '' : 'no-tip',
    state.fullNumbers ? 'full-numbers' : '',
    'lit',
  ].filter(Boolean).join(' ');

  const body = state.tab === 'clusters'
    ? `<div class="a-body">${mainHtml()}${panelHtml()}</div>`
    : state.tab === 'settings' ? '' : `<div class="a-body">${soonHtml(state.tab)}</div>`;

  return { cls, html: `
  <div class="a-shade"></div>
  <div class="a-photo" aria-hidden="true">${photoHtml()}<i></i><s></s><b></b></div>
  ${barHtml()}
  ${body}
  ${settingsHtml()}
  <span class="a-tip a-float" id="aTip" role="tooltip" aria-hidden="true"></span>
  <footer class="a-status" id="aStatus">${statusHtml()}</footer>` };
}

/* The jewel card is frame-level, like the app's: it is placed against the frame so the list's own
   scroll container cannot clip it, and it flips to the card's left rather than leaving the frame. */
function showTip(index) {
  if (!state.showTips) return;
  const mock = qs('#mock');
  const tip = qs('#aTip');
  const combos = state.combos || [];
  const combo = combos[index];
  const card = qs(`.a-card[data-combo="${index}"]`);
  if (!mock || !tip || !combo || !card) return;

  tip.innerHTML = tipInner(combo);
  tip.classList.add('on');
  tip.setAttribute('aria-hidden', 'false');

  const frame = mock.getBoundingClientRect();
  const rect = card.getBoundingClientRect();
  const width = tip.offsetWidth || 316;
  const height = tip.offsetHeight || 260;

  let left = rect.right - frame.left + 14;
  if (left + width > frame.width - 12) left = Math.max(12, rect.left - frame.left - width - 14);
  let top = rect.top - frame.top + rect.height / 2 - height / 2;
  top = Math.max(12, Math.min(top, frame.height - height - 12));

  tip.style.left = `${Math.round(left)}px`;
  tip.style.top = `${Math.round(top)}px`;
}

function hideTip() {
  const tip = qs('#aTip');
  if (!tip) return;
  tip.classList.remove('on');
  tip.setAttribute('aria-hidden', 'true');
}

/* bars animate from zero on every draw, the way the study's do */
function lit() {
  const mock = qs('#mock');
  if (!mock) return;
  mock.classList.remove('lit');
  void mock.offsetWidth;
  mock.classList.add('lit');
}

function draw() {
  const mock = qs('#mock');
  if (!mock) return;
  const { cls, html } = frameHtml();
  mock.className = cls;
  mock.dataset.tab = state.tab;
  mock.innerHTML = html;
  hideTip();
  lit();
  const status = qs('#aStatus');
  if (status) status.dataset.drawn = '1';
}

const qs = (selector, root = document) => (root || document).querySelector(selector);

/* A gem pick, a size chip and a combination card all change what is inside the two columns and
   nothing else: not the backdrop painting, not the top bar, not the gem rail. Rebuilding the whole
   frame for them — which is what draw() does, and what every one of them used to call — parsed ~400
   nodes again (16 ms of innerHTML against 6 ms for the body alone in the harness) and re-inserted the
   full-window backdrop for a repaint. It also restarted lit(), whose grow-in is a 0.9s *width*
   transition on every bar in the frame: layout on each frame for a second after every click.

   So: rebuild the columns, carry the gem rail over node for node (tiles, decoded pictures and all),
   and leave the frame's class list alone. draw() remains for what really does change the frame — the
   tab, the palette, the density, the settings that alter the mock's class list. */
function rebuildBody({ scrollTop = 0 } = {}) {
  const body = qs('.a-body');
  if (state.tab !== 'clusters' || !body) {
    draw();
    return null;
  }

  const picks = qs('.a-picks');
  body.innerHTML = mainHtml() + panelHtml();

  const freshPicks = qs('.a-picks');
  if (picks && freshPicks) {
    freshPicks.replaceWith(picks);
  }

  const list = qs('.a-list');
  if (list) list.scrollTop = scrollTop;

  hideTip();
  return picks;
}

/* A pick also moves its tile to the front, which is the order picksHtml() would have produced. */
function swapSkill(name) {
  if (!name) {
    return;
  }

  selectSkill(name);
  const picks = rebuildBody();
  if (!picks) {
    return;
  }

  const tile = [...picks.querySelectorAll('.a-pick')].find((b) => b.dataset.pick === name);
  if (tile) {
    picks.querySelectorAll('.a-pick').forEach((b) => b.classList.toggle('on', b === tile));
    if (picks.firstElementChild !== tile) picks.insertBefore(tile, picks.firstElementChild);
  }
}

/* Choosing a combination re-reads the panel and the three figures above it. The list itself only
   changes which card is lit, so it is not rebuilt at all: thirteen cards' art re-parsed for a change
   of highlight is the most expensive thing a reader can ask for, and it is the thing they ask for
   most often. */
function selectCard(index) {
  state.selectedCombo = index;

  const cards = [...document.querySelectorAll('.a-card')];
  cards.forEach((card, i) => card.classList.toggle('on', i === index));

  const stats = qs('.a-stats');
  if (stats && state.tab === 'clusters') stats.outerHTML = statsHtml();

  const panel = qs('.a-panel');
  if (panel && state.tab === 'clusters') {
    const picks = qs('.a-picks');
    panel.innerHTML = panelHtml();
    const freshPicks = qs('.a-picks');
    if (picks && freshPicks) freshPicks.replaceWith(picks);
  }

  hideTip();
}

/* ─────────────────────────── interaction ─────────────────────────── */

let refreshTimer = null;

function scheduleRefresh() {
  if (refreshTimer) clearInterval(refreshTimer);
  refreshTimer = null;
  const minutes = state.settings.refresh;
  if (!minutes) return;
  refreshTimer = setInterval(() => resync(true), minutes * 60_000);
}

async function resync(auto) {
  if (state.syncing) return;
  state.syncing = true;
  draw();
  await new Promise((r) => setTimeout(r, auto ? 0 : 420));
  state.analysis = analyze(state.snapshot, state.floor);
  const keep = state.selectedSkill;
  state.selectedSkill = state.analysis.skills.some((s) => s.name === keep) ? keep : visibleSkills()[0]?.name || null;
  state.syncing = false;
  state.lastSync = new Date();
  draw();
}

function setFloor(value) {
  state.floor = value;
  state.settings.floor = value;
  state.analysis = analyze(state.snapshot, state.floor);
  const keep = state.selectedSkill;
  state.selectedSkill = state.analysis.skills.some((s) => s.name === keep) ? keep : visibleSkills()[0]?.name || null;
  state.selectedCombo = 0;
}

function applyPalette(id) {
  if (!themeById(id)) return;
  state.theme = id;
  rememberTheme(id);
  draw();
}

function onClick(event) {
  const node = event.target.closest('[data-tab],[data-size],[data-pick],[data-combo],[data-subtab],[data-theme],[data-toggle],[data-seg],[data-sync],[data-return]');
  if (!node) return;

  if (node.dataset.tab) {
    state.tab = node.dataset.tab;
    if (state.tab !== 'clusters') state.selectedCombo = 0;
    draw();
    return;
  }

  if (node.dataset.size) {
    setSize(node.dataset.size);
    rebuildBody();
    return;
  }

  if (node.dataset.pick) {
    swapSkill(node.dataset.pick);
    return;
  }

  if (node.dataset.combo != null) {
    selectCard(Number(node.dataset.combo));
    return;
  }

  if (node.dataset.subtab) {
    state.subtab = node.dataset.subtab;
    draw();
    return;
  }

  if (node.dataset.theme) {
    applyPalette(node.dataset.theme);
    return;
  }

  if (node.dataset.toggle) {
    const key = node.dataset.toggle;
    if (key === 'uniques') state.showUniques = !state.showUniques;
    if (key === 'tips') state.showTips = !state.showTips;
    if (key === 'lowIlvl') state.includeLowItemLevel = !state.includeLowItemLevel;
    if (key === 'highlight') state.highlightNotables = !state.highlightNotables;
    draw();
    return;
  }

  if (node.dataset.seg) {
    const key = node.dataset.seg;
    const raw = node.dataset.value;
    if (key === 'floor') setFloor(Number(raw));
    if (key === 'refresh') { state.settings.refresh = Number(raw); scheduleRefresh(); }
    if (key === 'density') state.settings.density = raw;
    if (key === 'numbers') state.fullNumbers = raw === 'true';
    draw();
    return;
  }

  if (node.dataset.sync !== undefined) {
    resync(false);
    return;
  }

  if (node.dataset.return !== undefined) {
    state.tab = 'clusters';
    draw();
  }
}

function wire() {
  const mock = qs('#mock');
  mock.addEventListener('click', onClick);
  mock.addEventListener('pointerover', (event) => {
    const card = event.target.closest('.a-card');
    if (card) showTip(Number(card.dataset.combo));
  });
  mock.addEventListener('pointerout', (event) => {
    const card = event.target.closest('.a-card');
    if (card && !card.contains(event.relatedTarget)) hideTip();
  });
  mock.addEventListener('pointerleave', hideTip);

  // the jewel card answers the pointer without JavaScript: designs.css shows .a-tip on :hover, and
  // the "show item tooltip" setting removes it a different way — by hiding it in CSS (see atrium.css)
  document.addEventListener('keydown', (event) => {
    if (event.key === 'Escape' && state.tab !== 'clusters') {
      state.tab = 'clusters';
      draw();
    }
  });
}

/* ─────────────────────────── boot ─────────────────────────── */

async function boot() {
  const mock = qs('#mock');
  mock.innerHTML = '<div class="a-boot">Loading the bundled snapshot…</div>';
  try {
    await loadSnapshot();
  } catch (error) {
    mock.innerHTML = `<div class="a-boot"><b>Snapshot not loaded</b>
      <p>${esc(error.message)}</p>
      <p>Serve this folder over HTTP — browsers block local file reads for security.</p></div>`;
    return;
  }
  state.settings.floor = state.floor;
  wire();
  draw();
  scheduleRefresh();
}

if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', boot);
else boot();

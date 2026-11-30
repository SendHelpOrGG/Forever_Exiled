/* ============================================================
   Forever Exiled — the model
   The data half of the preview: the same aggregation rules as MetaAnalyzer.cs, the formatting rules of
   DpsFormatter.cs, and the craft maths of CraftAdvisor.cs, with every rule of the app's screens
   written in markup — the strings this file returns are HTML for the views to place.

   Split out of app.js when the preview was rebuilt on the study: the views changed shape, the
   arithmetic did not. Nothing in here touches the document.
   ============================================================ */

'use strict';
/* ─────────────────────────── constants ─────────────────────────── */

const SIZES = ['Large', 'Medium', 'Small'];

const SIZE_COLOR = { Large: '#E2794F', Medium: '#59C2CE', Small: '#A98BE8' };
const SIZE_IMG = {
  Large: 'assets/cluster_large.png',
  Medium: 'assets/cluster_medium.png',
  Small: 'assets/cluster_small.png',
};

const DAMAGE_COLOR = {
  Cold: '#69B7E8', Fire: '#E8794A', Lightning: '#E7C55E',
  Chaos: '#AE7BE0', Physical: '#B6BEC8', Minion: '#74C6A2',
};

const KNOWN_DAMAGE = {
  'molten strike of the zenith': 'Fire', 'molten strike': 'Fire', 'hexblast': 'Chaos',
  'ice nova of frostbolts': 'Cold', 'ice nova': 'Cold', 'winter orb': 'Cold',
  'splitting steel': 'Physical', 'lightning strike': 'Lightning',
  'righteous fire': 'Fire', 'fire trap': 'Fire', 'animate guardian': 'Minion',
  'raise spectre': 'Minion', 'summon raging spirit': 'Minion',
  'animate weapon of ranged arms': 'Minion', 'penance brand': 'Lightning',
  'penance brand of dissipation': 'Lightning', 'ethereal knives': 'Physical',
  'cyclone of tumult': 'Physical', 'cyclone': 'Physical', 'void shockwave': 'Physical',
  'earthshatter': 'Physical', 'boneshatter of complex trauma': 'Physical',
  'boneshatter': 'Physical', 'essence drain': 'Chaos', 'blight of contagion': 'Chaos',
  'storm burst of repulsion': 'Lightning', 'toxic rain': 'Chaos', 'soulrend': 'Chaos',
  'arc': 'Lightning', 'spark': 'Lightning', 'ball lightning of orbiting': 'Lightning',
  'venom gyre': 'Chaos', 'detonate dead of chain reaction': 'Fire',
  'explosive arrow': 'Fire', 'burning arrow': 'Fire', 'caustic arrow': 'Chaos',
  'lightning arrow': 'Lightning', 'tornado shot': 'Physical', 'kinetic blast': 'Physical',
  'ice shot': 'Cold', 'spectral helix': 'Physical', 'frost blades': 'Cold',
};

const DAMAGE_KEYWORDS = [
  ['fire', 'Fire'], ['flame', 'Fire'], ['burn', 'Fire'], ['ignite', 'Fire'], ['molten', 'Fire'],
  ['cold', 'Cold'], ['ice', 'Cold'], ['frost', 'Cold'], ['freeze', 'Cold'], ['winter', 'Cold'],
  ['lightning', 'Lightning'], ['storm', 'Lightning'], ['spark', 'Lightning'], ['arc', 'Lightning'],
  ['chaos', 'Chaos'], ['poison', 'Chaos'], ['toxic', 'Chaos'], ['blight', 'Chaos'], ['void', 'Chaos'],
  ['summon', 'Minion'], ['animate', 'Minion'], ['spectre', 'Minion'], ['golem', 'Minion'],
  ['skeleton', 'Minion'], ['raise', 'Minion'],
];

/* ─────────────────────────── formatting (DpsFormatter.cs) ────────── */

function trimNum(v) {
  const t = v >= 100 ? v.toFixed(0) : v >= 10 ? v.toFixed(1) : v.toFixed(2);
  return String(parseFloat(t));
}

const fmt = {
  dps(v) {
    if (!(v > 0)) return '–';
    if (v >= 1e9) return trimNum(v / 1e9) + 'B';
    if (v >= 1e6) return trimNum(v / 1e6) + 'M';
    if (v >= 1e3) return trimNum(v / 1e3) + 'K';
    return String(Math.round(v));
  },
  pct(v, decimals = 1) {
    if (!Number.isFinite(v)) return '–';
    const t = decimals <= 0 ? v.toFixed(0) : String(parseFloat(v.toFixed(decimals)));
    return t + '%';
  },
  count(v) { return Number(v).toLocaleString('en-US'); },
  chaos(v) {
    if (!Number.isFinite(v) || v <= 0) return '–';
    if (v >= 1000) return trimNum(v / 1000) + 'K c';
    return (v >= 100 ? Math.round(v) : parseFloat(v.toFixed(1))) + ' c';
  },
};

const esc = (s) => String(s ?? '').replace(/[&<>"']/g, (c) => (
  { '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]
));

function damageOf(skillName) {
  const key = String(skillName || '').toLowerCase();
  if (KNOWN_DAMAGE[key]) return KNOWN_DAMAGE[key];
  for (const [word, type] of DAMAGE_KEYWORDS) if (key.includes(word)) return type;
  return 'Physical';
}

/* ─────────────────────────── aggregation (MetaAnalyzer.cs) ───────── */

function comboKey(jewel) {
  const notables = (jewel.notables || []).length
    ? [...jewel.notables].sort((a, b) => a.toLowerCase().localeCompare(b.toLowerCase())).join(' + ')
    : (jewel.itemName && jewel.itemName.trim() ? jewel.itemName : '(no notables)');
  return jewel.size + '|' + notables;
}

function comboLabel(jewel) {
  const notables = (jewel.notables || []).slice()
    .sort((a, b) => a.toLowerCase().localeCompare(b.toLowerCase()));
  if (notables.length) return notables.join(' + ');
  if (jewel.itemName && jewel.itemName.trim()) {
    return jewel.jewelSockets > 0 ? `${jewel.itemName} (${jewel.jewelSockets} sockets)` : jewel.itemName;
  }
  return 'No named notables';
}

function modeOf(bag, fallback) {
  let best = fallback, bestValue = -1;
  for (const [key, value] of Object.entries(bag)) {
    if (value > bestValue) { bestValue = value; best = key; }
  }
  return best;
}

function buildCombos(characters, size, denominator, includeSkills) {
  const groups = new Map();

  for (const build of characters) {
    const seen = new Set();
    for (const jewel of build.clusterJewels || []) {
      const key = comboKey(jewel);
      if (jewel.size !== size || seen.has(key)) continue;
      seen.add(key);

      let acc = groups.get(key);
      if (!acc) {
        acc = {
          sample: jewel, count: 0, dpsSum: 0, peakDps: 0,
          topBuildName: '', topBuildAccount: '', topBuildClass: '',
          passives: {}, grants: {}, effects: {}, skills: {},
        };
        groups.set(key, acc);
      }

      acc.count += 1;
      acc.dpsSum += build.dps || 0;
      if ((build.dps || 0) >= acc.peakDps) {
        acc.peakDps = build.dps || 0;
        acc.topBuildName = build.name;
        acc.topBuildAccount = build.account;
        acc.topBuildClass = build.className;
      }
      const passives = jewel.passives != null ? `${jewel.passives} passives` : 'unknown passives';
      acc.passives[passives] = (acc.passives[passives] || 0) + 1;
      if (jewel.grantType) acc.grants[jewel.grantType] = (acc.grants[jewel.grantType] || 0) + 1;
      if (jewel.effectPercent > 0) acc.effects[jewel.effectPercent] = (acc.effects[jewel.effectPercent] || 0) + 1;
      if (build.mainSkill) acc.skills[build.mainSkill] = (acc.skills[build.mainSkill] || 0) + 1;
    }
  }

  const combos = [...groups.values()].map((acc) => {
    const combo = {
      size,
      notables: (acc.sample.notables || []).slice(),
      label: comboLabel(acc.sample),
      buildCount: acc.count,
      percentOfBuilds: denominator > 0 ? (acc.count * 100) / denominator : 0,
      sampleSize: denominator,
      averageDps: acc.count > 0 ? acc.dpsSum / acc.count : 0,
      peakDps: acc.peakDps,
      topBuildName: acc.topBuildName,
      topBuildAccount: acc.topBuildAccount,
      topBuildClass: acc.topBuildClass,
      representative: acc.sample,
      grantType: Object.keys(acc.grants).length ? modeOf(acc.grants) : acc.sample.grantType || '',
      passivesLabel: Object.keys(acc.passives).length ? modeOf(acc.passives) : 'unknown passives',
      effectPercent: Object.keys(acc.effects).length ? Number(modeOf(acc.effects)) : 0,
      skills: [],
    };
    if (includeSkills) {
      combo.skills = Object.entries(acc.skills)
        .sort((a, b) => b[1] - a[1]).slice(0, 4).map(([name]) => name);
    }
    return combo;
  });

  combos.sort((a, b) =>
    b.buildCount - a.buildCount ||
    b.percentOfBuilds - a.percentOfBuilds ||
    b.averageDps - a.averageDps);

  return combos;
}

/* The benches, per size: how many of these builds wear a jewel of it. Every share the app prints is
   over one of these, not over every build in the sample - a build with no medium jewel in it is not a
   build that could have run a medium combination. */
function adoptersBySize(builds) {
  const counts = {};
  for (const size of SIZES) {
    counts[size] = builds.filter((b) => (b.clusterJewels || []).some((j) => j.size === size)).length;
  }
  return counts;
}

function buildProfile(skill, builds) {
  const sampledKeys = new Set(builds.map((b) => `${b.account}/${b.name}`.toLowerCase()));
  const pending = (skill.topBuilds || [])
    .filter((b) => !sampledKeys.has(`${b.account}/${b.name}`.toLowerCase())).length;

  const adopters = adoptersBySize(builds);
  const combosBySize = {
    Large: buildCombos(builds, 'Large', adopters.Large, false),
    Medium: buildCombos(builds, 'Medium', adopters.Medium, false),
    Small: buildCombos(builds, 'Small', adopters.Small, false),
  };

  return {
    skill: skill.name,
    sampledBuilds: builds.length,
    // builds wearing at least one cluster jewel: the denominator of the All chip's shares
    buildsWithJewels: builds.filter((b) => (b.clusterJewels || []).length > 0).length,
    pendingBuilds: pending,
    topBuilds: (skill.topBuilds || []).length,
    // this skill's own notables, counted like the league list (a build once per notable per size,
    // over this skill's sampled builds): the panel is about one gem, and a ranking of what the whole
    // ladder wears under it was a second, unrelated page
    notables: notableStats(builds),
    // what the site counts over every build of the gem: its own numbers, not this sample's. Empty
    // when it published none, and then the card falls back to the sample and says which bench it is on.
    ladderNotables: skill.ladderNotables || [],
    ladderBuilds: skill.ladderBuilds || 0,
    Large: combosBySize.Large,
    Medium: combosBySize.Medium,
    Small: combosBySize.Small,
    // how many of this skill's builds run at least one jewel of each size,
    // plus the combination that size leads to - the answer to "which size do I take?"
    sizes: SIZES.map((size) => {
      const adopters = builds.filter(
        (b) => (b.clusterJewels || []).some((j) => j.size === size)).length;
      return {
        size,
        adopters,
        total: builds.length,
        percent: builds.length ? (adopters * 100) / builds.length : 0,
        combos: combosBySize[size].length,
        top: combosBySize[size][0] || null,
      };
    }),
  };
}

function notableStats(characters) {
  const adopters = adoptersBySize(characters);
  const counts = new Map();
  for (const build of characters) {
    for (const jewel of build.clusterJewels || []) {
      for (const notable of jewel.notables || []) {
        const key = `${jewel.size}|${notable}`;
        let entry = counts.get(key);
        if (!entry) { entry = { size: jewel.size, name: notable, builds: new Set() }; counts.set(key, entry); }
        entry.builds.add(`${build.account}/${build.name}`);
      }
    }
  }
  return [...counts.values()]
    .map((e) => ({
      name: e.name, size: e.size, count: e.builds.size,
      percent: adopters[e.size] ? (e.builds.size * 100) / adopters[e.size] : 0,
    }))
    .sort((a, b) => b.count - a.count || a.name.toLowerCase().localeCompare(b.name.toLowerCase()))
    .slice(0, 24);
}

function sizeMix(characters) {
  return SIZES.map((size) => {
    const count = characters.filter((c) => (c.clusterJewels || []).some((j) => j.size === size)).length;
    return { size, count, percent: characters.length ? (count * 100) / characters.length : 0 };
  });
}

function toBuildRef(c) {
  return {
    name: c.name, account: c.account, className: c.className, mainSkill: c.mainSkill,
    level: c.level, dps: c.dps, league: c.league,
    clusterJewelCount: (c.clusterJewels || []).length,
  };
}

/**
 * poe.ninja publishes no DPS of its own for some Vaal variants - the damage belongs to the gem
 * it is socketed beside - so their column reads zero. Borrowing the base gem's figures is what
 * the site is effectively showing, as long as the row says where they came from.
 */
function borrowBaseGemDps(skills) {
  const byName = new Map(skills.map((skill) => [String(skill.name).toLowerCase(), skill]));
  for (const skill of skills) {
    if (skill.peakDps > 0) continue;
    const name = String(skill.name);
    if (!/^vaal /i.test(name)) continue;
    const source = byName.get(name.slice(5).toLowerCase());
    if (!source || source.peakDps <= 0) continue;
    skill.averageDps = source.averageDps;
    skill.peakDps = source.peakDps;
    skill.medianDps = source.medianDps;
    skill.dpsFromSkill = source.name;
  }
  return skills;
}

function analyze(snapshot, floor) {
  const skills = borrowBaseGemDps(snapshot.skills
    .filter((s) => s.popularityPercent >= floor)
    .slice())
    .sort((a, b) => b.peakDps - a.peakDps || b.averageDps - a.averageDps || b.buildCount - a.buildCount);

  // the same set on both sides of "x of y": a build counts as a sample only while it is one of
  // the skill's tracked top builds, so the numerator can never outgrow its denominator
  const profiles = new Map();
  const scoped = [];
  for (const skill of skills) {
    const owned = snapshot.characters.filter(
      (c) => String(c.mainSkill || '').toLowerCase() === skill.name.toLowerCase());
    const tracked = new Set((skill.topBuilds || [])
      .map((b) => `${b.account}/${b.name}`.toLowerCase()));
    const builds = tracked.size
      ? owned.filter((c) => tracked.has(`${c.account}/${c.name}`.toLowerCase()))
      : owned;
    scoped.push(...builds);
    profiles.set(skill.name, buildProfile(skill, builds));
  }

  const characters = scoped;
  const allKeys = new Set();
  for (const c of characters) for (const j of c.clusterJewels || []) allKeys.add(comboKey(j));

  const adopters = adoptersBySize(characters);
  const large = buildCombos(characters, 'Large', adopters.Large, true);
  const medium = buildCombos(characters, 'Medium', adopters.Medium, true);
  const combined = [...large, ...medium].sort((a, b) =>
    b.buildCount - a.buildCount ||
    b.percentOfBuilds - a.percentOfBuilds ||
    b.averageDps - a.averageDps);

  let topDpsBuilds = characters.slice()
    .sort((a, b) => b.dps - a.dps).slice(0, 12).map(toBuildRef);

  if (!topDpsBuilds.length) {
    topDpsBuilds = skills.flatMap((s) => s.topBuilds || [])
      .sort((a, b) => b.dps - a.dps).slice(0, 12);
  }

  const ladder = characters.length
    ? characters.slice().sort((a, b) => b.dps - a.dps).map(toBuildRef)
    : skills.flatMap((s) => s.topBuilds || [])
        .filter((b) => b.name)
        .sort((a, b) => b.dps - a.dps);

  const covered = [...profiles.values()].filter((p) => p.sampledBuilds > 0).length;

  return {
    snapshot,
    skills,
    profiles,
    global: {
      totalBuildsInLeague: snapshot.totalBuildsInLeague,
      skillsTracked: skills.length,
      charactersSampled: characters.length,
      buildsWithJewels: characters.filter((c) => (c.clusterJewels || []).length > 0).length,
      jewelsCatalogued: characters.reduce((n, c) => n + (c.clusterJewels || []).length, 0),
      combosFound: allKeys.size,
      topCombos: combined.slice(0, 12),
      largeCombos: large,
      mediumCombos: medium,
      leaderCombo: combined[0] || null,
      topNotables: notableStats(characters),
      sizeMix: sizeMix(characters),
      topDpsBuilds,
      coveragePercent: profiles.size ? (covered * 100) / profiles.size : 0,
      ladder,
    },
  };
}

/* ─────────────────────────── state ─────────────────────────── */

const state = {
  tab: 'clusters',
  pane: 'lab',
  snapshot: null,
  analysis: null,
  query: '',
  sort: 'dps',
  selectedSkill: null,
  combos: [],
  selectedCombo: 0,
  size: 'Medium',
  floor: 1,
  metaSize: 'all',
  // the combination the Meta tab's crafting card prices (null = the global leader)
  metaCombo: null,
  // Voices and Megalomaniac are fixed items, not rollable combinations
  showUniques: true,
  ladderQuery: '',
  ladderSort: { key: 'dps', dir: -1 },
  settings: {
    depth: 12,
    pacing: 5,
    league: 'Allflame (current)',
    // the popularity floor the analysis runs at, and how often the sample is re-read
    floor: 1,
    refresh: 0,
    density: 'comfortable',
  },
  // the palette the page wears, and the switches the screens read
  theme: 'atrium',
  fullNumbers: false,
  showTips: true,
  highlightNotables: true,
  includeLowItemLevel: false,
  subtab: 'general',
  syncing: false,
  lastSync: null,
  busy: false,
};

/* ─────────────────────────── helpers ─────────────────────────── */

function isSynthetic() {
  const snap = state.snapshot;
  if (!snap) return true;
  return snap.synthetic === true || snap.source === 'sample';
}

const ASC_ART = {
  ascendant: 'ascendant', reliquarian: 'reliquarian', luminary: 'luminary',
  assassin: 'assassin', berserker: 'berserker', champion: 'champion',
  chieftain: 'chieftain', deadeye: 'deadeye', elementalist: 'elementalist', gladiator: 'gladiator',
  guardian: 'guardian', hierophant: 'hierophant', inquisitor: 'inquisitor', juggernaut: 'juggernaut',
  necromancer: 'necromancer', occultist: 'occultist', pathfinder: 'pathfinder', raider: 'raider',
  saboteur: 'saboteur', slayer: 'slayer', trickster: 'trickster', warden: 'warden',
  duelist: 'duelist', marauder: 'marauder', ranger: 'ranger', scion: 'scion', shadow: 'shadow',
  templar: 'templar', witch: 'witch',
};

/* Which class each ascendancy descends from — the fallback for one newer than the art this build
   ships. Every ascendancy here has a plate today (Reliquarian and Luminary, Scion's, arrived without
   one), so this is for whatever the next league adds; Palette.BaseClassOf in the app is the same
   table. */
const BASE_CLASS = {
  juggernaut: 'marauder', berserker: 'marauder', chieftain: 'marauder',
  deadeye: 'ranger', raider: 'ranger', pathfinder: 'ranger', warden: 'ranger',
  necromancer: 'witch', occultist: 'witch', elementalist: 'witch',
  slayer: 'duelist', gladiator: 'duelist', champion: 'duelist',
  assassin: 'shadow', saboteur: 'shadow', trickster: 'shadow',
  inquisitor: 'templar', hierophant: 'templar', guardian: 'templar',
  ascendant: 'scion', reliquarian: 'scion', luminary: 'scion',
};

function ascIcon(name) {
  const key = String(name || '').trim().toLowerCase();
  if (!key) return '';
  if (ASC_ART[key]) return `assets/asc/${ASC_ART[key]}.jpg`;
  const base = BASE_CLASS[key];
  return base && ASC_ART[base] ? `assets/asc/${ASC_ART[base]}.jpg` : '';
}

/* The unique cluster jewels' own icons. A unique is an item before it is a combination, and the
   cluster base art beside the name reads as a rolled jewel; these are the game's own icons for the
   two the ladder samples. Palette.ImageForUnique is the app's half of this table. */
const UNIQUE_ART = {
  voices: 'assets/unique_voices.png',
  megalomaniac: 'assets/unique_megalomaniac.png',
};

function uniqueIcon(name) {
  const key = String(name || '').trim().toLowerCase();
  if (!key) return '';
  if (UNIQUE_ART[key]) return UNIQUE_ART[key];
  // a combination label reads "Voices (3 sockets)", so the item name is the part before the bracket
  return UNIQUE_ART[key.split(' (')[0]] || '';
}

/**
 * The picture of a jewel, wherever one is drawn: the tooltip's foot, a combination card's art. A
 * named unique wears its own icon; everything else wears the cluster base plate for its size. The
 * app's half of this is Palette.ImageForJewel — a card that draws Megalomaniac over a medium plate
 * is the bug this exists to prevent.
 */
function jewelIcon(size, itemName) {
  return uniqueIcon(itemName) || SIZE_IMG[size] || '';
}

function ascImg(name, extra = '') {
  const src = ascIcon(name);
  return src ? `<img class="asc ${extra}" src="${src}" alt="" loading="lazy">` : '';
}

function slugify(name) {
  return String(name || '')
    .toLowerCase()
    .replace(/['\u2019,.]/g, '')
    .replace(/[^a-z0-9 ]+/g, '')
    .trim()
    .replace(/\s+/g, '_');
}

/** Notable passive text from assets/notables.json (cluster-jewel notables). */
let notableText = {};

async function loadNotableText() {
  try {
    const response = await fetch('assets/notables.json', { cache: 'no-store' });
    if (!response.ok) return;
    const data = await response.json();
    notableText = data.notables || {};
  } catch {
    notableText = {};
  }
}

let notableWeights = null;
let currencyCosts = null;

async function loadCurrencyCosts() {
  try {
    const response = await fetch('assets/currency_costs.json', { cache: 'no-store' });
    if (!response.ok) return;
    const data = await response.json();
    currencyCosts = data;
  } catch {
    currencyCosts = null;
  }
}

function priceOf(key) {
  const table = currencyCosts && currencyCosts.currency ? currencyCosts.currency : null;
  return table && typeof table[key] === 'number' ? table[key] : 0;
}

/* ── mod tag colours ──
   Every notable carries the tags the game gates it with (fire, damage, speed...).
   One hue per family so the chips read at a glance instead of all being one grey. */
let tagColors = null;

async function loadTagColors() {
  try {
    const response = await fetch('assets/tag_colors.json', { cache: 'no-store' });
    if (!response.ok) return;
    tagColors = await response.json();
  } catch {
    tagColors = null;
  }
}

function tagColor(tag) {
  const key = String(tag || '').trim().toLowerCase();
  const table = tagColors && tagColors.tags ? tagColors.tags : {};
  return table[key] || (tagColors && tagColors.default) || '#8888ff';
}

/* chip markup: text in the tag's own hue, on a 12% tint of it, with a 30% border */
function tagChip(tag, className = '') {
  const color = tagColor(tag);
  const label = esc(String(tag).replace(/_/g, ' '));
  return `<span class="tagchip ${className}" title="mod tag: ${label}" style="color:${color};`
    + `background:${alpha(color, 0.12)};border-color:${alpha(color, 0.3)}">${label}</span>`;
}

/* "#e06c63" -> "rgba(224,108,99,0.12)"; anything unparseable falls back to the neutral magic blue */
function alpha(hex, value) {
  const match = /^#?([0-9a-f]{6})$/i.exec(String(hex || '').trim());
  if (!match) return `rgba(136,136,255,${value})`;
  const n = parseInt(match[1], 16);
  return `rgba(${(n >> 16) & 255},${(n >> 8) & 255},${n & 255},${value})`;
}

async function loadNotableWeights() {
  try {
    const response = await fetch('assets/notable_weights.json', { cache: 'no-store' });
    if (!response.ok) return;
    notableWeights = await response.json();
  } catch {
    notableWeights = null;
  }
}

/* The pool a cluster jewel rolls its notables from, keyed by its base enchant. */
function poolFor(jewel) {
  if (!notableWeights || !jewel) return null;
  const grant = String(jewel.grantType || '').trim().toLowerCase();
  if (!grant) return null;

  const size = String(jewel.size || '').toLowerCase();
  const normalised = grant.replace(/[\d.]+%?/g, ' ').replace(/\s+/g, ' ').trim();
  const grants = notableWeights.grants;

  return grants[`${size}|${grant}`] || grants[`any|${grant}`]
    || grants[`${size}~${normalised}`] || grants[`any~${normalised}`] || null;
}

/* A mod only joins the pool once the base's item level reaches its level, so the
   weight behind a notable shrinks with the base: an iLvl 68 jewel cannot roll the
   notables that need 75. */
function poolTotalAt(slot, size, iLvl) {
  if (!slot) return 0;
  const full = slot.total[size] || 0;
  if (!iLvl) return full;

  const points = (slot.levels && slot.levels[size]) || [];
  let total = 0;
  for (const [level, weight] of points) {
    if (level > iLvl) break;
    total = weight;
  }

  return total || full;
}

function poolInfo(tag, size, iLvl) {
  if (!notableWeights || !tag) return null;
  const category = notableWeights.categories[tag];
  if (!category) return null;

  // prefix and suffix slots roll from separate pools, so a notable is weighed
  // against its own affix type
  const totals = {};
  for (const kind of ['Prefix', 'Suffix']) {
    totals[kind] = poolTotalAt(category.pools ? category.pools[kind] : null, size, iLvl);
  }

  // how many mods compete for each slot: the tag's notables plus the generic grants
  const generic = {};
  for (const kind of ['Prefix', 'Suffix']) {
    const slot = category.pools ? category.pools[kind] : null;
    generic[kind] = slot && slot.genericCount ? slot.genericCount : 0;
  }

  return { tag, label: category.label, size, ilvl: iLvl || 0, totals, generic, count: category.notables.length };
}

function notableLevel(name) {
  const entry = notableWeights && notableWeights.notables[String(name || '').trim().toLowerCase()];
  return entry ? entry.level || 1 : 1;
}

function poolTotalFor(pool, name) {
  if (!pool) return 0;
  return pool.totals[notableType(name)] || 0;
}

/* weight of one notable inside a pool, and the chance of rolling it */
function notableWeight(name, tag) {
  if (!notableWeights || !tag) return null;
  const entry = notableWeights.notables[String(name || '').trim().toLowerCase()];
  const weight = entry && entry.weights ? entry.weights[tag] : 0;
  return weight ? weight : null;
}

/* The cluster sizes whose bases can roll a notable: the union of the sizes of the pools it belongs to.
   A name never says which size the jewel was, and poe.ninja's ladder counts do not say either, so a
   ranking that has to answer the size chips asks the pools — the same table the app reads for the same
   question. The `sizes` array the JSON carries per notable is not this: it lists all three for every
   notable, which is the base table's shape rather than the pools'. */
function notableSizes(name) {
  if (!notableWeights) return [];
  const entry = notableWeights.notables[String(name || '').trim().toLowerCase()];
  if (!entry || !entry.weights) return [];
  const sizes = [];
  for (const tag of Object.keys(entry.weights)) {
    const category = notableWeights.categories[tag];
    for (const size of (category && category.sizes) || []) {
      if (!sizes.includes(size)) sizes.push(size);
    }
  }
  return sizes;
}

/* The pool a notable belongs to when we only know its size and name. */
function notablePool(name, size) {
  if (!notableWeights) return null;
  const entry = notableWeights.notables[String(name || '').trim().toLowerCase()];
  if (!entry || !entry.weights) return null;

  let best = null;
  for (const [tag, weight] of Object.entries(entry.weights)) {
    const category = notableWeights.categories[tag];
    if (!category || (size && !category.sizes.includes(size))) continue;
    if (!best || weight > best.weight) best = { tag, weight };
  }

  return best ? poolInfo(best.tag, size) : null;
}

function weightLine(name, pool) {
  if (!pool) return '';
  const weight = notableWeight(name, pool.tag);
  const total = poolTotalFor(pool, name);
  if (!weight || !total) return '';
  const chance = (weight * 100) / total;
  const pct = chance >= 10 ? chance.toFixed(0) : chance.toFixed(1);
  return `<span class="item-weight" title="${esc(pool.label)} pool · ${fmt.count(weight)} of ${fmt.count(total)} weight">${fmt.count(weight)}<i>${pct}%</i></span>`;
}

function notableLines(name) {
  const entry = notableText[String(name || '').trim().toLowerCase()];
  return entry ? entry : null;
}

/** Slug list from assets/gems/index.json — tells us which gems have art. */
let gemIndex = null;

async function loadGemIndex() {
  try {
    const response = await fetch('assets/gems/index.json', { cache: 'no-store' });
    if (!response.ok) return;
    const data = await response.json();
    gemIndex = new Set(data.slugs || []);
  } catch {
    gemIndex = null; // no index: fall back to optimistic paths
  }
}

function gemIcon(skillName) {
  const slug = slugify(skillName);
  if (!slug) return '';
  if (!gemIndex) return `assets/gems/${slug}.png`;
  if (gemIndex.has(slug)) return `assets/gems/${slug}.png`;

  // transmuted gems share the base skill's art, so try a variant before giving up
  const prefix = `${slug}_`;
  for (const candidate of gemIndex) {
    if (candidate.startsWith(prefix)) return `assets/gems/${candidate}.png`;
  }
  return '';
}

/** Gem art inside a tile; falls back to the gem glyph when we have no art. */
function gemTile(skillName, extra = '') {
  const src = gemIcon(skillName);
  const cls = `gem-slot ${extra}`.trim();
  return src
    ? `<span class="${cls}"><img src="${src}" alt="" loading="lazy" onerror="this.parentNode.classList.add('empty');this.remove()"></span>`
    : `<span class="${cls} empty"><svg class="ic"><use href="#i-gem"/></svg></span>`;
}

/** Class art in a tile of its own — same size as the gem tile next to it. */
function ascTile(name, extra = '') {
  const src = ascIcon(name);
  const cls = `asc-slot ${extra}`.trim();
  return src
    ? `<span class="${cls}"><img src="${src}" alt="" loading="lazy"></span>`
    : `<span class="${cls} empty"><svg class="ic"><use href="#i-user"/></svg></span>`;
}

function topClassOf(skill) {
  const top = (skill.classes || [])[0];
  return top ? top.name : '';
}

function classTextOf(skill) {
  const top = (skill.classes || [])[0];
  if (!top) return '—';
  return top.percent > 0.5 ? `${top.name} · ${fmt.pct(top.percent, 0)}` : top.name;
}

function comboMax(combos) {
  return combos.reduce((m, c) => Math.max(m, c.buildCount), 0);
}





const SIZE_TAG_CLASS = { Large: 'tag-orange', Medium: 'tag-blue', Small: 'tag-purple' };

/* ─────────────────────────── header / shell ─────────────────────────── */



/* ─────────────────────────── skill rail ─────────────────────────── */

function visibleSkills() {
  const query = state.query.trim().toLowerCase();
  const list = state.analysis.skills.slice();

  const filtered = query
    ? list.filter((s) =>
        s.name.toLowerCase().includes(query) ||
        classTextOf(s).toLowerCase().includes(query) ||
        String(s.damageType || '').toLowerCase().includes(query))
    : list;

  if (state.sort === 'popularity') {
    filtered.sort((a, b) => b.popularityPercent - a.popularityPercent || b.peakDps - a.peakDps);
  }
  return filtered;
}

/** Where a skill's number came from, said plainly - Vaal gems borrow the base gem's DPS. */
function dpsCaption(skill) {
  return skill.dpsFromSkill ? `peak · ${skill.dpsFromSkill}` : 'peak dps';
}



/* ─────────────────────── item tooltip (as on the site) ───────────────────── */

const RARITY_COLOR = { normal: '#c8c8c8', magic: '#8888ff', rare: '#ffff77', unique: '#af6025' };

let tipEl = null;



/**
 * The cluster jewel card poe.ninja shows on hover, rebuilt line for line: a gold header band
 * carrying the name and the base type, then centred blocks of properties, notables and the
 * flavour line, separated by hairlines and closed by the jewel's own art. It carries no
 * analytics - the weights and tags belong to the crafting surface, not to the item.
 */
function itemTipHtml(combo) {
  const item = combo.representative || {};
  const rarity = String(item.rarity || (item.itemName ? 'rare' : 'magic')).toLowerCase();
  const name = item.itemName || '';
  const base = item.baseType || `${combo.size} Cluster Jewel`;
  const nameColor = RARITY_COLOR[rarity] || RARITY_COLOR.magic;
  const icon = jewelIcon(combo.size, name);

  const blue = (text) => `<div class="tip-line blue">${esc(text)}</div>`;
  const gold = (text) => `<div class="tip-line gold">${esc(text)}</div>`;
  const dim = (text) => `<div class="tip-line dim">${esc(text)}</div>`;
  const sep = '<div class="tip-sep"></div>';

  // item level first, the way the game prints the item's own properties
  const head = [];
  if (item.itemLevel) head.push(dim(`Item Level: ${item.itemLevel}`));

  // what the base does, before any notable
  const base_ = [];
  if (item.passives != null) {
    base_.push(blue(`Adds ${item.passives} Passive Skill${item.passives === 1 ? '' : 's'}`));
  }
  if (item.jewelSockets > 0) {
    base_.push(blue(`${item.jewelSockets} Added Passive Skill${item.jewelSockets === 1 ? ' is a' : 's are'} Jewel Socket${item.jewelSockets === 1 ? '' : 's'}`));
  }

  // the cluster type and its effect are small-passive mods, so they sit with the base block
  const smalls = [];
  if (combo.grantType) smalls.push(blue(`Added Small Passive Skills grant: ${combo.grantType}`));
  if (combo.effectPercent > 0) smalls.push(blue(`Added Small Passive Skills have ${combo.effectPercent}% increased Effect`));

  // the notables themselves: the affix line, then what each one grants
  const affixes = [];
  const notables = combo.notables || [];
  notables.forEach((notable, index) => {
    affixes.push(gold(`1 Added Passive Skill is ${notable}`));
    // the crafted "also grant" line follows the first notable, as the game orders it
    if (index === 0) {
      for (const small of item.smallGrants || []) affixes.push(blue(small));
    }
  });

  const details = [];
  for (const notable of notables) {
    const lines = notableLines(notable);
    // the mod tags the game gates this notable with, as coloured chips
    const tags = notableTags(notable);
    const tagRow = tags.length
      ? `<div class="tip-tags">${tags.map((tag) => tagChip(tag)).join('')}</div>`
      : '';

    if (!lines && !tagRow) continue;

    details.push(`<div class="tip-notable">${esc(notable)}</div>`);
    for (const stat of (lines && lines.stats) || []) details.push(blue(stat));
    for (const reminder of (lines && lines.reminder) || []) {
      details.push(`<div class="tip-line faint">${esc(reminder)}</div>`);
    }
    if (tagRow) details.push(tagRow);
  }

  const flags = [];
  if (item.fractured) flags.push('<div class="tip-line fractured">Fractured Item</div>');
  if (item.corrupted) flags.push('<div class="tip-line corrupt">Corrupted</div>');

  const blocks = [
    head.join(''),
    base_.join('') + smalls.join(''),
    affixes.join(''),
    details.join(''),
    flags.join(''),
  ].filter((block) => block.length > 0);

  return `
    <div class="tip-head">
      ${icon ? `<span class="tip-head-icon"><img src="${icon}" alt=""></span>` : ''}
      <span class="tip-titles">
        ${name ? `<span class="tip-name" style="color:${nameColor}">${esc(name)}</span>` : ''}
        <span class="tip-base"${name ? '' : ` style="color:${nameColor}"`}>${esc(base)}</span>
      </span>
    </div>
    <div class="tip-body">
      ${blocks.map((block) => `<div class="tip-block">${block}</div>`).join(sep)}
      <div class="tip-foot">${icon ? `<img src="${icon}" alt="">` : ''}</div>
    </div>`;
}





function hideTip() {
  if (tipEl) tipEl.hidden = true;
}

/** Hover any cluster jewel to get the item card, exactly like the site. */


/* ─────────────────────────── cluster lab ─────────────────────────── */

function selectedSkillStat() {
  return state.analysis.skills.find((s) => s.name === state.selectedSkill) || null;
}

function selectedProfile() {
  return state.selectedSkill ? state.analysis.profiles.get(state.selectedSkill) || null : null;
}



const UNIQUE_NAMES = new Set(['voices', 'megalomaniac']);

/** True for Voices, Megalomaniac and any other unique cluster jewel in a combination. */
function isUniqueCombo(combo) {
  const item = (combo && combo.representative) || {};
  if (String(item.rarity || '').toLowerCase() === 'unique') return true;
  return UNIQUE_NAMES.has(String(item.itemName || '').trim().toLowerCase());
}





/** The combinations a list should show: uniques only when they are switched on. */
function visibleCombos(combos) {
  return state.showUniques ? combos : combos.filter((combo) => !isUniqueCombo(combo));
}



function emptyState(title, message, withButton) {
  return `
    <div class="card">
      <div class="empty">
        <img src="assets/cluster_medium.png" alt="">
        <h3>${esc(title)}</h3>
        <p>${esc(message)}</p>
        ${withButton ? `<button class="btn primary" data-analyze><svg class="ic sm"><use href="#i-bolt"/></svg>ANALYZE BUILDS</button>` : ''}
      </div>
    </div>`;
}

function panel(title, extra = '') {
  return `<div class="panel-head"><span class="section-title">${title}</span>${extra}</div>`;
}



/* ─────────────────────── crafting estimates ───────────────────────
   Odds come straight from the spawn weights: a base rolls its affixes from one
   prefix pool and one suffix pool, so the chance of a notable is its weight
   divided by its pool. Costs are those odds times the price of one attempt. */

const MAGIC_SLOTS = 1;   // magic cluster jewel: one prefix + one suffix
const RARE_SLOTS = 2;    // a rare jewel is priced as two prefixes + two suffixes
const RARE_CAP = 3;      // ... and a cluster jewel can hold three of a type if a combo needs it

function notableType(name) {
  const entry = notableWeights && notableWeights.notables[String(name || '').trim().toLowerCase()];
  return entry ? entry.type : '';
}

function notableTags(name) {
  const entry = notableWeights && notableWeights.notables[String(name || '').trim().toLowerCase()];
  return entry && entry.tags ? entry.tags : [];
}

/* Probability that all of `weights` show up within `slots` draws of their pool
   (inclusion-exclusion, draws treated as independent). */
function presenceChance(weights, total, slots) {
  if (!weights.length) return 1;
  if (!total) return 0;
  const q = weights.map((w) => w / total);
  // P(all present) = sum over subsets T of (-1)^|T| * P(none of T present)
  let chance = 1;
  for (let mask = 1; mask < 1 << q.length; mask += 1) {
    let sum = 0;
    let bits = 0;
    for (let i = 0; i < q.length; i += 1) {
      if (mask & (1 << i)) {
        sum += q[i];
        bits += 1;
      }
    }
    const term = Math.pow(Math.max(0, 1 - sum), slots);
    chance += bits % 2 ? -term : term;
  }
  return Math.max(0, Math.min(1, chance));
}

function craftTarget(combo, levelOverride) {
  const tag = poolFor(combo);
  if (!tag) return null;
  const category = notableWeights.categories[tag];
  if (!category) return null;

  const targets = (combo.notables || []).map((name) => ({
    name,
    weight: notableWeight(name, tag) || 0,
    type: notableType(name),
  }));

  // the cheapest base that can still roll every notable in the combination - unless the
  // caller asks for a specific item level (an iLvl 86 base rolls a bigger pool, so it is
  // harder and dearer than the iLvl 68 that just barely fits)
  const minimumLevel = levelOverride
    || targets.reduce((level, target) => Math.max(level, notableLevel(target.name)), 1);
  const unavailable = targets.filter((target) => notableLevel(target.name) > minimumLevel);

  return {
    tag,
    label: category.label,
    size: combo.size,
    targets,
    unavailable,
    minimumLevel,
    prefixTotal: poolTotalAt(category.pools.Prefix, combo.size, minimumLevel),
    suffixTotal: poolTotalAt(category.pools.Suffix, combo.size, minimumLevel),
  };
}

/* The routes craftofexile ranks, each as { tries, unit, currency[], chaos }.

   A magic jewel holds one prefix and one suffix, so it can never carry two notables of
   the same type. A rare one holds up to three of each kind. Every route therefore has to
   say which item it rolls and how many mods it can land, or the odds come out fantasy:
   an alt->regal "cycle" only becomes worthwhile when the regal quietly turns the magic
   jewel into a rare and lands the second mod. */
function craftRoutes(combo, levelOverride) {
  const target = craftTarget(combo, levelOverride);
  if (!target || !target.targets.length) return { target, routes: [] };

  const prefix = target.targets.filter((t) => t.type === 'Prefix');
  const suffix = target.targets.filter((t) => t.type === 'Suffix');
  const unknown = target.targets.filter((t) => !t.weight || !t.type);
  const routes = [];

  const cost = (entries) => entries.reduce((sum, e) => sum + e.qty * priceOf(e.key), 0);
  const currency = (entries) => entries.filter((e) => e.qty > 0).map((e) => ({ ...e, qty: Math.ceil(e.qty) }));

  // 1. Alteration + Augmentation on a magic jewel: one prefix and one suffix slot
  if (!unknown.length && prefix.length <= MAGIC_SLOTS && suffix.length <= MAGIC_SLOTS && target.targets.length >= 1) {
    const p = presenceChance(prefix.map((t) => t.weight), target.prefixTotal, MAGIC_SLOTS)
      * presenceChance(suffix.map((t) => t.weight), target.suffixTotal, MAGIC_SLOTS);
    if (p > 0) {
      const tries = Math.ceil(1 / p);
      const entries = currency([{ key: 'alteration', label: 'Alt', qty: tries },
        { key: 'augmentation', label: 'Aug', qty: tries * 0.45 }]);
      routes.push({ key: 'alt', name: 'Alt + Aug', unit: 'tries',
        note: 'magic jewel, 1 prefix + 1 suffix — no regal needed',
        tries, currency: entries, chaos: cost(entries) });
    }
  }

  // 2-4. anything that rerolls a rare jewel: chaos, harvest, a 3-fossil resonator
  const rarePrefixSlots = Math.min(RARE_CAP, Math.max(RARE_SLOTS, prefix.length));
  const rareSuffixSlots = Math.min(RARE_CAP, Math.max(RARE_SLOTS, suffix.length));
  const rareChance = presenceChance(prefix.map((t) => t.weight), target.prefixTotal, rarePrefixSlots)
    * presenceChance(suffix.map((t) => t.weight), target.suffixTotal, rareSuffixSlots);
  const rareNote = `rare jewel, ${rarePrefixSlots} prefix${rarePrefixSlots === 1 ? '' : 'es'} + ${rareSuffixSlots} suffix${rareSuffixSlots === 1 ? '' : 'es'}`;

  if (rareChance > 0) {
    const tries = Math.ceil(1 / rareChance);

    const chaosEntries = currency([{ key: 'chaos', label: 'Chaos', qty: tries }]);
    routes.push({ key: 'chaos', name: 'Chaos Orb', unit: 'tries', note: rareNote,
      tries, currency: chaosEntries, chaos: cost(chaosEntries) });

    const harvestEntries = currency([{ key: 'harvest_reforge', label: 'Reforge', qty: tries }]);
    routes.push({ key: 'harvest', name: 'Harvest Reforge', unit: 'tries', note: 'reforge rare, same pool odds',
      tries, currency: harvestEntries, chaos: cost(harvestEntries) });

    const fossilEntries = currency([{ key: 'resonator', label: 'Resonator', qty: tries },
      { key: 'fossil', label: 'Fossil', qty: tries * 3 }]);
    routes.push({ key: 'fossil', name: 'Fossil (3-socket)', unit: 'tries', note: 'odds treat fossils as neutral',
      tries, currency: fossilEntries, chaos: cost(fossilEntries) });
  }

  /* 5. Alt -> Regal. The magic jewel chases what fits in one slot of each type; the regal
     then has to add the one target that is left, and the cycle scours back if it misses.
     Only combos where the magic stage can hold all but one target can be crafted this way. */
  if (!unknown.length) {
    const cycle = altRegalCycle(target);
    if (cycle) {
      const { pMagic, pRegal } = cycle;
      // a cycle is one magic-stage hunt plus exactly one regal, so the number of cycles
      // is set by the regal alone; the alt count is how many rolls each hunt needs
      const cycles = Math.ceil(1 / pRegal);
      const alts = cycles * (1 / pMagic);
      const entries = currency([
        { key: 'alteration', label: 'Alt', qty: alts },
        { key: 'augmentation', label: 'Aug', qty: alts * 0.45 },
        { key: 'regal', label: 'Regal', qty: cycles },
        { key: 'scouring', label: 'Scour', qty: cycles },
        { key: 'transmutation', label: 'Transmute', qty: cycles },
      ]);
      routes.push({ key: 'altregal', name: 'Alt → Regal', unit: 'cycles',
        note: `${fmtQty(alts / cycles)} alts per cycle, then 1 regal · ≈ ${fmtQty(alts + alts * 0.45)} orbs rolled`,
        tries: cycles, currency: entries, chaos: cost(entries) });
    }
  }

  routes.sort((a, b) => a.chaos - b.chaos);
  return { target, routes };
}

/* What a magic jewel can hold, and what the regal then has to deliver. */
function altRegalCycle(target) {
  const prefix = target.targets.filter((t) => t.type === 'Prefix');
  const suffix = target.targets.filter((t) => t.type === 'Suffix');
  if (target.targets.length < 2) return null;               // one mod: alt + aug is enough
  if (prefix.length > 2 || suffix.length > 2) return null;  // two mods cannot carry three notables

  // the magic stage takes one placeholder of each type, then the regal adds the last target
  const magicPrefix = prefix.slice(0, 1);
  const magicSuffix = suffix.slice(0, 1);
  const missing = target.targets.filter((t) => !magicPrefix.includes(t) && !magicSuffix.includes(t));
  if (missing.length !== 1) return null;

  const accept = (list, total) => (total > 0 ? list.reduce((sum, t) => sum + t.weight, 0) / total : 0);

  // either prefix may be the one the magic stage lands, so chase both
  const pMagic = (prefix.length ? accept(prefix.length === 2 ? prefix : magicPrefix, target.prefixTotal) : 1)
    * (suffix.length ? accept(magicSuffix, target.suffixTotal) : 1);

  const need = missing[0];
  const pool = need.type === 'Prefix' ? target.prefixTotal : target.suffixTotal;
  const other = need.type === 'Prefix' ? target.suffixTotal : target.prefixTotal;
  // a regal picks a mod of either type, so only its share of the pool can be a prefix
  const typeShare = pool + other > 0 ? pool / (pool + other) : 0.5;
  // if the magic stage landed the other notable, that mod is gone from the pool
  const spent = need.type === 'Prefix' ? magicPrefix.reduce((s, t) => s + t.weight, 0) : magicSuffix.reduce((s, t) => s + t.weight, 0);
  const pRegal = pool > spent ? typeShare * (need.weight / (pool - spent)) : 0;

  return pMagic > 0 && pRegal > 0 ? { pMagic, pRegal } : null;
}

function fmtQty(value) {
  return fmt.count(Math.max(1, Math.round(value)));
}



function selectedCombo() {
  const combos = state.combos || [];
  return combos[state.selectedCombo] || combos[0] || null;
}



/* ─────────────────────────── ladder page ─────────────────────────── */



/* ─────────────────────────── appearance ─────────────────────────── */

/* The eleven palettes are generated from the app's own tokens (tools/make_preview_palettes.py writes
   palettes.js), so the preview's picker offers the same eleven the app's Settings page offers, in the
   same order, with the same five swatches. Which one is worn is a class on the frame — the browser's
   version of the app's DynamicResource swap — and the choice is kept in localStorage, the way the app
   keeps it in settings.json. */

const THEME_KEY = 'fe.theme';

function themeList() {
  return window.FE_THEMES || [];
}

function themeById(id) {
  const list = themeList();
  return list.find((t) => t.id === id) || list[0] || null;
}

function savedTheme() {
  try {
    const id = localStorage.getItem(THEME_KEY);
    if (id && themeById(id)) return id;
  } catch (_) { /* private mode: fall through to the app's own green */ }
  return themeList().length ? themeList()[0].id : 'atrium';
}

function rememberTheme(id) {
  try { localStorage.setItem(THEME_KEY, id); } catch (_) { /* the page still repaints */ }
  state.theme = id;
}

/* ─────────────────────────── moves that are not drawing ─────────────────────────── */

function setSize(size) {
  // "All" is a chip, not a size: the screens fold every size together for it
  if (size !== 'All' && !SIZES.includes(size)) return;
  state.size = size;
  state.selectedCombo = 0;
}

function selectSkill(name) {
  state.selectedSkill = name;
  state.selectedCombo = 0;
}

function selectCombo(index) {
  if (index >= 0 && index < (state.combos || []).length) state.selectedCombo = index;
}

/** The readable half of a notable, whatever markup the item text arrived in: `[id|Name]`, `[id]Name`
 *  and `[id]` all reduce to the name (or to the id opened out into words). The app's
 *  ClusterJewelParser.ReadableName is the same rule; poe.ninja started sending the linked form and it
 *  reached the combination titles as "[affliction_notable_ancestral_echo]Ancestral Echo". */
function readableName(raw) {
  let name = String(raw == null ? '' : raw).trim();
  if (!name) return name;
  const tokens = [...name.matchAll(/\[([^\[\]]*)\]/g)];
  if (tokens.length) {
    const only = tokens.length === 1 && tokens[0].index === 0 && tokens[0][0] === name;
    name = only
      ? readableToken(tokens[0][1])
      : name.replace(/\[([^\[\]]*)\]/g, (_all, token) => {
          const parts = splitToken(token);
          return parts.length > 1 ? parts[parts.length - 1] : '';
        });
  }
  name = name.replace(/\s+/g, ' ').trim();
  if (name.includes('_') && !name.includes(' ')) {
    name = name.replace(/_/g, ' ').replace(/\b\w/g, (c) => c.toUpperCase());
  }
  return name.trim();
}

function splitToken(token) {
  return String(token).split('|').map((part) => part.trim()).filter(Boolean);
}

function readableToken(token) {
  const parts = splitToken(token);
  return parts.length ? parts[parts.length - 1] : '';
}

/** Snapshots saved by an older build hold those marked-up names, and the counts/ids are intact, so the
 *  names are repaired on load the way the app repairs them in NotableNames.Repair. */
function repairNotableNames(snapshot) {
  for (const character of (snapshot && snapshot.characters) || []) {
    for (const jewel of character.clusterJewels || []) {
      const seen = new Set();
      jewel.notables = (jewel.notables || [])
        .map(readableName)
        .filter((name) => {
          if (!name || seen.has(name.toLowerCase())) return false;
          seen.add(name.toLowerCase());
          return true;
        });
    }
  }
  return snapshot;
}

/** Shares measured against a skill's league-wide build count do not add up to 100: the ladder gives
 *  a page of builds, so dividing that page by the whole population turned a 34% class into 5%.
 *  Snapshots written by an older build carry those figures, and the counts were never diluted, so
 *  the shares are rebuilt from them — the same repair ClassShares.Repair does in the app, because
 *  the preview draws whatever cache file is dropped into data/ and must not disagree with it. */
function repairClassShares(snapshot) {
  for (const skill of (snapshot && snapshot.skills) || []) {
    const classes = (skill.classes || []).filter((c) => c && c.count > 0);
    if (!classes.length) continue;
    const total = classes.reduce((n, c) => n + c.count, 0);
    if (!total) continue;
    skill.classes = classes
      .map((c) => ({ ...c, percent: (c.count * 100) / total }))
      .sort((a, b) => b.count - a.count || b.percent - a.percent);
  }
  return snapshot;
}

/* ─────────────────────────── load ─────────────────────────── */

/* A real crawl can be dropped in as data/live-snapshot.json (the app's cache file); the bundled demo
   is the fallback, and anything with source !== 'sample' loses the synthetic banner automatically. */
async function loadSnapshot() {
  let snapshot = await fetch('data/live-snapshot.json', { cache: 'no-store' })
    .then((r) => (r.ok ? r.json() : null))
    .catch(() => null);

  if (!snapshot) {
    const response = await fetch('data/demo-snapshot.json', { cache: 'no-store' });
    if (!response.ok) throw new Error(`data/demo-snapshot.json — HTTP ${response.status}`);
    snapshot = await response.json();
  }

  repairClassShares(snapshot);
  repairNotableNames(snapshot);

  await Promise.all([loadGemIndex(), loadNotableText(), loadNotableWeights(), loadTagColors(), loadCurrencyCosts()]);

  state.snapshot = snapshot;
  state.floor = snapshot.minPopularityPercent || 1;
  state.analysis = analyze(snapshot, state.floor);
  const first = visibleSkills()[0];
  state.selectedSkill = first ? first.name : null;
  state.theme = savedTheme();
  return state.analysis;
}

/* The model's state, published read-only: the views draw from it, and a console (or the smoke test)
   needs to see the same numbers they were drawn from without reaching into the frame's markup. */
window.FE_MODEL = {
  get state() { return state; },
  get SIZES() { return SIZES; },
  repairClassShares,
  repairNotableNames,
  readableName,
  /* which cluster sizes can roll a notable: the size chips ask it, and so does the smoke test */
  notableSizes,
  /* the class-portrait lookup, so the smoke test can prove every name a snapshot can print resolves
     to a file that was actually shipped */
  ascIcon,
  uniqueIcon,
  get ASC_ART() { return ASC_ART; },
  get BASE_CLASS() { return BASE_CLASS; },
  get UNIQUE_ART() { return UNIQUE_ART; },
};

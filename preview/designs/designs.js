/*
 * Ten design directions for Forever Exiled — ten layouts, not ten skins, all dark.
 *
 * Every mock carries the whole cluster-jewel surface, because that is what the app actually does:
 * the skill (share, average and peak DPS), the combinations with their notables and their mods,
 * cluster size, passives and the iLvl floor, the price, the unique cluster jewels (Voices and
 * Megalomaniac), the most-used notables, three crafting routes with their currency and tries, and
 * the all-builds totals.
 *
 *   01 Obsidian     bento cockpit
 *   02 Blueprint    technical schematic with callouts and dimensions
 *   03 Terminal     market terminal: tape, quote panel, ticket
 *   04 Studio       creative tool: canvas, inspector, layers
 *   05 Ember        cinematic full-bleed hero
 *   06 Atlas        treemap of the meta
 *   07 Switchboard  control room: channel strips, faders, master
 *   08 Prism        command palette over blurred art
 *   09 Ledger       dense master/detail tables
 *   10 Trophy       art wall with a framed plate
 */

'use strict';

const A = '../assets';

const art = {
  gem: (n) => `${A}/gems/${n}.png`,
  asc: (n) => `${A}/asc/${n}.jpg`,
  ascIcon: (n) => `${A}/asc_icons/asc_${n}.png`,
  cluster: (n) => `${A}/${n}.png`,
  unique: (n) => `${A}/unique_${n}.png`,
};

/* the picture of a jewel: a mock that marks one `unique` wears that jewel's own icon, everything
   else the cluster base plate — the same rule as Palette.ImageForJewel and jewelIcon() */
const jewelArt = (c) => (c.unique ? art.unique(c.unique) : art.cluster(c.art));

const D = {
  skill: {
    name: 'Winter Orb', gem: 'winter_orb', asc: 'occultist', damage: 'Cold',
    classes: [
      { name: 'Occultist', icon: 'occultist' },
      { name: 'Elementalist', icon: 'elementalist' },
      { name: 'Assassin', icon: 'assassin' },
    ],
    character: 'Hazblast', level: 97, tags: ['Cold', 'Spell', 'Duration'],
    builds: '1,910', pop: '20.5%', avg: '34.5M', peak: '145M', sampled: '21 of 24',
  },
  skills: [
    { gem: 'winter_orb', asc: 'occultist', name: 'Winter Orb', short: 'Winter Orb', dmg: 'Cold', dps: '145M', avg: '34.5M', pop: '20.5' },
    { gem: 'molten_strike_of_the_zenith', asc: 'pathfinder', name: 'Molten Strike of the Zenith', short: 'Molten Strike', dmg: 'Fire', dps: '128M', avg: '29.8M', pop: '17.8' },
    { gem: 'righteous_fire', asc: 'champion', name: 'Righteous Fire', short: 'Righteous Fire', dmg: 'Fire', dps: '96M', avg: '22.4M', pop: '12.3' },
    { gem: 'lightning_strike', asc: 'deadeye', name: 'Lightning Strike', short: 'Lightning Strike', dmg: 'Lightning', dps: '88M', avg: '19.6M', pop: '9.6' },
    { gem: 'hexblast', asc: 'occultist', name: 'Hexblast', short: 'Hexblast', dmg: 'Chaos', dps: '74M', avg: '16.2M', pop: '6.1' },
  ],
  combos: [
    {
      art: 'cluster_large', size: 'Large', passives: 12, ilvl: 75, price: '4.2 div', pct: 68, builds: 15, avg: '41.2M', char: 'Hazblast', jewel: 'Dragon Wound',
      notables: ['Prism Weave', 'Snowstorm', 'Sadist'],
      mods: ['+35% increased Effect of Small Passives', '+12% increased Cold Damage'],
      tags: ['Cold', 'Damage'],
    },
    {
      art: 'cluster_medium', size: 'Medium', passives: 8, ilvl: 68, price: '2.6 div', pct: 44, builds: 10, avg: '38.7M', char: 'Veyra', jewel: 'Frozen Halo',
      notables: ['Blanketed Snow', 'Cold to the Core'],
      mods: ['+25% increased Effect of Small Passives', 'Adds 4 to 6 Cold Damage to Spells'],
      tags: ['Cold', 'Spell'],
    },
    {
      art: 'cluster_medium', size: 'Medium', passives: 6, ilvl: 84, price: '6.8 div', pct: 31, builds: 7, avg: '44.1M', char: 'Korrinth', jewel: 'Sleeting Gaze',
      notables: ['Eye to Eye', 'Repeater'],
      mods: ['+20% increased Projectile Damage', '+15% increased Attack Speed'],
      tags: ['Projectile', 'Speed'],
    },
    {
      art: 'cluster_small', size: 'Small', passives: 3, ilvl: 50, price: '1.4 div', pct: 12, builds: 3, avg: '29.4M', char: 'Ashvane', jewel: 'Rime Spark',
      notables: ['Snowstorm'],
      mods: ['12% increased Cold Damage', '+8% to Cold Resistance'],
      tags: ['Cold', 'Resist'],
    },
  ],
  uniques: [{ name: 'Voices', art: 'voices', count: 21 }, { name: 'Megalomaniac', art: 'megalomaniac', count: 34 }],
  notables: [['Prism Weave', 68], ['Snowstorm', 61], ['Sadist', 44], ['Blanketed Snow', 38], ['Cold to the Core', 27]],
  routes: [
    { name: 'Alt + Augment', tries: '1 in 12', cost: '3.2 div' },
    { name: 'Frigid + Prismatic fossil', tries: '1 in 9', cost: '4.8 div' },
    { name: 'Harvest reforge (Cold)', tries: '1 in 16', cost: '2.4 div' },
  ],
  totals: { builds: '124,363', chars: '234', jewels: '592', combos: '34', skills: '18' },
  nav: ['Cluster Jewels', "Watcher's Eyes", 'Rare Items', 'Flasks', 'Economy'],
};

const bar = (pct) => `<span class="bar" style="--pct:${pct}%"><i></i></span>`;
const stat = (label, value) => `<div class="stat"><em>${label}</em><b class="num">${value}</b></div>`;
/* One plate per destination, and the picture answers to the tab's name. Four of these destinations
   are an item, so their plate is that item: Watcher's Eyes is a unique jewel in Path of Exile, so it
   is the jewel itself, not a painting of a monster. Settings has no artefact of its own, so it takes
   the game's wordmark — the one panel that is about the app rather than about a feature.
   All six are 16:9 and 1440 x 810, so the frame never crops them; the five composed plates are built
   by tools/make_tab_plates.py with the artefact on the mask's centre (52 % / 40 %), the grove is the
   painting the frame shipped with. Every destination except Settings now takes supplied art, and
   tools/make_tab_plates_art.py crops each one onto the same 52 % / 40 % core and saturation-boosts it
   to survive the grayscale(.86) the stylesheet grades every plate with. The composite for Economy is
   built by tools/make_economy_tab.py. */
const PLATES = [
  ['clusters', 'bleed_grove.jpg'],
  ['watchers', 'tab_watchers_eye.jpg'],
  ['rare', 'tab_rare_items.jpg'],
  ['flasks', 'tab_flasks.jpg'],
  ['economy', 'tab_economy.jpg'],
  ['settings', 'tab_settings.jpg'],
];
const plateArt = () => PLATES
  .map(([tab, file]) => `<img data-plate="${tab}" src="${A}/splash/${file}" alt="">`).join('');
/* the five main destinations are the first five plates, in the same order */
const navLinks = (cls) => D.nav.map((n, i) => `<a class="${cls}${i === 0 ? ' on' : ''}" data-nav data-view="main" data-tab="${PLATES[i][0]}">${n}</a>`).join('');
const sizeChips = () => ['LARGE 13', 'MEDIUM 5', 'SMALL 2']
  .map((l) => `<button class="sz" data-size="${l.split(' ')[0].toLowerCase()}">${l}</button>`).join('');

/* the feature kit — notables are rose, cluster modifiers are azure, uniques are counted chips */
const notablesOf = (c) => `<span class="fx-notables">${c.notables.map((n) => `<i class="fx-notable">${n}</i>`).join('')}</span>`;
const modsOf = (c) => `<span class="fx-mods">${c.mods.map((m) => `<i class="fx-mod">${m}</i>`).join('')}</span>`;
const tagsOf = (c) => `<span class="fx-tags">${c.tags.map((t) => `<i class="fx-tag">${t}</i>`).join('')}</span>`;
const gearOf = (c) => `<span class="fx-gear">${c.size} · ${c.passives} passives · iLvl ${c.ilvl}+ · ${c.price}</span>`;
/* the jewel's own icon, not the cluster base art: a unique is an item, and the two icons are
   recognisable before the name is read */
const uniquesOf = () => `<span class="fx-uniques">${D.uniques
  .map((u) => `<i class="fx-un"><img src="${art.unique(u.art)}" alt=""><b>${u.name}</b><span>${u.count}</span></i>`).join('')}</span>`;
const routesOf = (cls) => `<span class="fx-routes ${cls || ''}">${D.routes
  .map((r, i) => `<i class="fx-route${i === 0 ? ' best' : ''}"><b>${r.name}</b><span>${r.tries}</span><span>${r.cost}</span></i>`).join('')}</span>`;

/* ============================================================== the layouts */

const L = {};

/* ══════════════════════════════════════════════════════ ATRIUM — the one ═══
   The merged 04 + 05 direction: cinematic cover, inspector panel, combinations
   stacked top-down. The ten gallery entries below are palettes of this DOM.  */

L.atrium = () => {
  const sizes = ['Large', 'Medium', 'Small'].map((sz) => ({
    sz,
    n: D.combos.filter((c) => c.size === sz).length,
  }));
  const cls = (c) => `<span class="a-cls" title="${c.name}"><img src="${art.ascIcon(c.icon)}" alt="${c.name}">${c.name}</span>`;
  const tip = (c) => `
    <span class="a-tip" role="tooltip">
      <span class="a-tiphead"><b>${c.jewel}</b><em>${c.size} Cluster Jewel</em></span>
      <span class="a-tipbody">
        <span class="a-tipline">Item Level: ${c.ilvl}</span>
        <span class="a-tipline">Adds ${c.passives} Passive Skills</span>
        <span class="a-tipline">1 Added Passive Skill is a Jewel Socket</span>
        <span class="a-tipmods">${c.mods.map((m) => `<i>${m}</i>`).join('')}</span>
        <span class="a-tipnotes">${c.notables.map((n) => `<i>${n}</i>`).join('')}</span>
        <img class="a-tipjewel" src="${jewelArt(c)}" alt="">
      </span>
    </span>`;
  const top = D.combos[0];

  return `
  <div class="a-shade"></div>
  <div class="a-photo" aria-hidden="true">
    ${plateArt()}
    <i></i>
    <s></s>
    <b></b>
  </div>

  <header class="a-bar">
    <span class="a-brand"><img src="${A}/logo.png" alt="">forever exiled</span>
    <nav class="a-tabs">${navLinks('')}<span class="a-navsep"></span><a class="a-tab-set" data-nav data-view="settings" data-tab="settings" aria-label="Settings"><svg viewBox="0 0 24 24" width="15" height="15" fill="none" stroke="currentColor" stroke-width="1.7" stroke-linecap="round" aria-hidden="true"><circle cx="12" cy="12" r="3.1"></circle><circle cx="12" cy="12" r="7.6" stroke-dasharray="2.4 4.1"></circle><path d="M12 1.9v2.4M12 19.7v2.4M3.1 12h2.4M18.5 12h2.4"></path></svg><span>Settings</span></a></nav>
    <div class="a-barright">
      <button class="a-sync" data-press>Sync ladder</button>
    </div>
  </header>

  <div class="a-body">
    <section class="a-main">
      <div class="a-headline">
        <p class="a-kicker">Cluster Jewels · iLvl 75+</p>
        <div class="a-sizes" role="group" aria-label="Cluster size">
          <button class="a-size on" data-size="" title="Every size"><span>All</span><b>${D.combos.length}</b></button>
          ${sizes.map((s) => `<button class="a-size${s.n ? '' : ' dim'}" data-size="${s.sz.toLowerCase()}" title="${s.sz} clusters"><span>${s.sz}</span><b>${s.n}</b></button>`).join('')}
        </div>
      </div>

      <div class="a-titlerow">
        <img class="a-gem" src="${art.gem(D.skill.gem)}" alt="">
        <div class="a-titlebody">
          <h1 data-hero-name>${D.skill.name}</h1>
          <p class="a-sub">${D.skill.damage} damage · ${D.skill.tags.join(' · ')}</p>
          <div class="a-meta">
            <span class="a-char" title="character running this combination"><b>${D.skill.character}</b><em>lvl ${D.skill.level}</em></span>
            <span class="a-classrow">${D.skill.classes.map(cls).join('')}</span>
          </div>
        </div>
      </div>

      <div class="a-stats" data-stats>
        ${stat('AVERAGE DPS', D.skill.avg)}${stat('PEAK DPS', D.skill.peak)}
        <div class="stat"><em>BUILDS</em><b class="val">${D.skill.builds}</b></div>
      </div>

      <div class="a-list">
        ${D.combos.map((c) => `
          <button class="a-card" data-combo data-label="${c.notables.join(' + ')}" data-cluster-size="${c.size}">
            <img class="a-cardart" src="${jewelArt(c)}" alt="">
            <span class="a-cardbody">
              <b>${c.notables.join(' + ')}</b>
              ${modsOf(c)}
              ${gearOf(c)}
              ${bar(c.pct)}
            </span>
            <span class="a-cardright">
              <b class="a-cardpct">${c.pct}%</b>
              <em class="a-cardchar" title="character">${c.char}</em>
            </span>
            ${tip(c)}
          </button>`).join('')}
      </div>
    </section>

    <aside class="a-panel">
      <div class="a-selected">
        <p class="a-cap">Selected combination</p>
        <h2>${top.notables.join(' + ')}</h2>
        <p class="a-charln">top build · <b>${top.char}</b> · ${D.skill.classes[0].name} · ${top.builds} builds</p>
        ${notablesOf(top)}
        ${modsOf(top)}
        <span class="a-selgear">${gearOf(top)}</span>
        <span class="a-selbar">${bar(top.pct)}</span>
      </div>

      <div class="a-picks">${D.skills.map((sk, i) => `<button class="a-pick${i === 0 ? ' on' : ''}" data-pick data-label="${sk.name}" title="${sk.name}"><img src="${art.gem(sk.gem)}" alt=""></button>`).join('')}</div>

      <p class="a-cap">Most used notables</p>
      <div class="a-notlist">${D.notables.map(([n, pc]) => `<div class="a-notrow"><span>${n}</span><i style="--p:${pc}%"></i><b>${pc}%</b></div>`).join('')}</div>

      <div class="a-dotrule" aria-hidden="true"></div>

      <div class="a-caprow">
        <p class="a-cap">Unique cluster jewels</p>
        <button class="a-switch on" data-toggle="uniques" aria-pressed="true" title="Show unique cluster jewels"><i></i></button>
      </div>
      <span class="a-uniques" data-uniques>${uniquesOf()}</span>

      <p class="a-cap">Crafting — 3 routes</p>
      <b class="a-target" data-craft-combo>Prism Weave + Snowstorm</b>
      ${routesOf('a-routes')}

      <dl class="a-totals">
        <dt>Builds</dt><dd>${D.totals.builds}</dd>
        <dt>Characters</dt><dd>${D.totals.chars}</dd>
        <dt>Jewels</dt><dd>${D.totals.jewels}</dd>
      </dl>
    </aside>
  </div>

  <div class="a-settings" role="tabpanel" aria-label="Settings">
    <div class="a-sethead">
      <h1>Settings</h1>
      <p>Stored on this device. Applies to every snapshot and every ladder page.</p>
    </div>

    <div class="a-subtabs" role="tablist" aria-label="Settings sections">
      <button class="a-subtab on" role="tab" data-subtab="general" aria-selected="true">General</button>
      <button class="a-subtab" role="tab" data-subtab="themes" aria-selected="false">Themes</button>
    </div>

    <div class="a-setpane" data-pane="general">
    <div class="a-setcards">
      <section class="a-setcard">
        <h2>Ladder</h2>
        <div class="a-row"><span>League</span>
          <div class="a-seggroup" data-seggroup>
            <button class="a-seg on" data-seg>Standard</button>
            <button class="a-seg" data-seg>Hardcore</button>
            <button class="a-seg" data-seg>Ruthless</button>
          </div>
        </div>
        <div class="a-row"><span>Snapshot</span><b class="a-val">demo-2026-11-07</b></div>
        <div class="a-row"><span>Auto-refresh</span>
          <div class="a-seggroup" data-seggroup>
            <button class="a-seg" data-seg>Off</button>
            <button class="a-seg" data-seg>5 min</button>
            <button class="a-seg on" data-seg>15 min</button>
            <button class="a-seg" data-seg>1 h</button>
          </div>
        </div>
        <div class="a-row"><span>Include offline builds</span><button class="a-switch" data-switch aria-pressed="false" aria-label="Include offline builds"><i></i></button></div>
      </section>

      <section class="a-setcard">
        <h2>Cluster jewels</h2>
        <div class="a-row"><span>Show unique cluster jewels</span><button class="a-switch on" data-switch aria-pressed="true" aria-label="Show unique cluster jewels"><i></i></button></div>
        <div class="a-row"><span>Group combinations by notable</span><button class="a-switch on" data-switch aria-pressed="true" aria-label="Group combinations by notable"><i></i></button></div>
        <div class="a-row"><span>Show item tooltip on hover</span><button class="a-switch on" data-switch aria-pressed="true" aria-label="Show item tooltip on hover"><i></i></button></div>
        <div class="a-row"><span>Include jewels under iLvl 68</span><button class="a-switch" data-switch aria-pressed="false" aria-label="Include jewels under iLvl 68"><i></i></button></div>
        <div class="a-row"><span>Highlight notables in lists</span><button class="a-switch on" data-switch aria-pressed="true" aria-label="Highlight notables in lists"><i></i></button></div>
      </section>

      <section class="a-setcard">
        <h2>Display</h2>
        <div class="a-row"><span>Density</span>
          <div class="a-seggroup" data-seggroup>
            <button class="a-seg on" data-seg>Comfortable</button>
            <button class="a-seg" data-seg>Compact</button>
          </div>
        </div>
        <div class="a-row"><span>Numbers</span>
          <div class="a-seggroup" data-seggroup>
            <button class="a-seg on" data-seg>34.5M</button>
            <button class="a-seg" data-seg>34,532,119</button>
          </div>
        </div>
        <div class="a-row"><span>Compact panel headers</span><button class="a-switch" data-switch aria-pressed="false" aria-label="Compact panel headers"><i></i></button></div>
      </section>
    </div>
    </div>

    <div class="a-setpane" data-pane="themes" hidden>
      <p class="a-sethint">The same layout in ten palettes. Pick one and the whole frame changes under it — chrome, values, modifiers and the halo with it.</p>
      <div class="a-themes">
        ${VARIANTS.map((v) => `
        <button class="a-theme" data-theme="${v.theme}" aria-pressed="false" title="${v.name}">
          <span class="a-themesw">${v.sw.map((c) => `<i style="background:${c}"></i>`).join('')}</span>
          <b>${v.name.replace('Atrium \u00b7 ', '')}</b>
          <em>${v.tag}</em>
        </button>`).join('')}
      </div>
    </div>

    <div class="a-setfoot">
      <span class="a-note">Saved to this device · v0.9.4</span>
      <div class="a-setbtns">
        <button class="a-btn" data-return>Cancel</button>
        <button class="a-btn primary" data-return>Save</button>
      </div>
    </div>
  </div>

  <footer class="a-status" data-status><span>124,363 builds · 234 characters · 592 jewels · 34 combinations</span><span>snapshot demo-2026-11-07</span></footer>
`;
};

const VARIANTS = [
  {
    id: 'crimson', layout: 'atrium', theme: 'crimson', name: 'Atrium · Crimson', tag: 'Red + gold',
    intent: 'The original direction with the pink taken out and a warm gold added: a red accent on a near-neutral warm black for the chrome, and yellow reserved for the things the eye should land on first — the average DPS, the share percentages, the craft target, the best route and the notables. The gold never touches a surface, only a value.',
    keeps: 'The atmosphere of the first pass — the halo, the art washing into the field — now with a codified highlight colour.',
    costs: 'Red and gold together are the loudest pairing here; in noir they would be unthinkable.',
    tags: ['crimson', 'gold', 'warm'],
    sw: ['#0b080d', '#191320', '#ff4d5e', '#ffb0b8', '#f2c94c', '#86b6ff', '#ffe08a'],
  },
  {
    id: 'violet', layout: 'atrium', theme: 'violet', name: 'Atrium · Violet', tag: 'Violet',
    intent: 'A saturated violet accent on a violet-black field: the halo, the glass and the hairlines all take the hue, the numbers go lavender, and the modifiers move to cyan so they still read as a second category.',
    keeps: 'The most theatrical of the five — closest to the splash art in the backdrop.',
    costs: 'Violet on violet is the lowest contrast pairing here; small caps lose a little weight.',
    tags: ['violet', 'theatrical', 'cool'],
    sw: ['#0a0817', '#191233', '#a06bff', '#d9c8ff', '#c9a9ff', '#6fd6ff', '#efe4b0'],
  },
  {
    id: 'azure', layout: 'atrium', theme: 'azure', name: 'Atrium · Azure', tag: 'Blue',
    intent: 'A clear azure accent on a navy-black field, pale blue text and pale blue notables, with the modifiers pushed to violet. The most conventional of the five: the colour stays out of the way of the data.',
    keeps: 'The easiest to read for long — nothing in the palette asks for attention.',
    costs: 'The safest and the least distinctive; blue is what every tool already uses.',
    tags: ['azure', 'legible', 'tooling'],
    sw: ['#070c18', '#131c33', '#4b8dff', '#b3ccff', '#9dc0ff', '#c8a6ff', '#f0b3b8'],
  },
  {
    id: 'cyan', layout: 'atrium', theme: 'cyan', name: 'Atrium · Cyan', tag: 'Cyan',
    intent: 'A cyan accent on a deep teal-black field that matches the cold damage of the build, pale cyan numbers, and violet reserved for the cluster modifiers so the two feature categories never blur.',
    keeps: 'The accent and the content agree — a cold skill in a cold palette.',
    costs: 'Cyan glows, so the frame feels brighter than the others even at the same darkness.',
    tags: ['cyan', 'cold', 'atmospheric'],
    sw: ['#061318', '#0f242c', '#2ad4e6', '#a6ecf6', '#8fe9f5', '#b58cff', '#ffd88a'],
  },
  {
    id: 'noir', layout: 'atrium', theme: 'noir', name: 'Atrium · Noir', tag: 'Black & white',
    intent: 'The same screen with no hue left in it: pure black field, white accent, white hairlines, white notables and a single cool grey for the cluster modifiers. Nothing about the layout, the type or the controls changes — only the colour, plus the desaturated splash art behind it.',
    keeps: 'The most neutral reading of the screen — the data is the only thing with contrast.',
    costs: 'Without a hue the panel and the art flatten into one another more than in the coloured palettes.',
    tags: ['noir', 'monochrome', 'neutral'],
    sw: ['#000000', '#0c0c0e', '#f4f6f8', '#eef0f3', '#9fa8b6', '#d9b45c', '#efd9a0'],
  },
  {
    id: 'neon', layout: 'atrium', theme: 'neon', name: 'Atrium · Neon', tag: 'Magenta + cyan',
    intent: 'Three hues, three jobs, on a neutral near-black field: magenta carries the chrome and the active fills, cyan carries every value and every ranking bar, and amber marks the one action worth taking — the craft target and the best route. The bars run cyan into magenta by themselves.',
    keeps: 'The most electric of the ten, and the only one with a three-stop read: chrome, value, action.',
    costs: 'Three accents is about the most a screen this dense can hold; nothing in it is calm.',
    tags: ['neon', 'tri-tone', 'loud'],
    sw: ['#08060c', '#12101c', '#ff3ea5', '#ff9ecf', '#63e6ff', '#ffc861', '#ffd79a'],
  },
  {
    id: 'ember', layout: 'atrium', theme: 'ember', name: 'Atrium · Ember', tag: 'Orange + ice',
    intent: 'Warm soot, an orange chrome, and the cluster modifiers dropped into a cold ice blue: the two feature categories split by temperature rather than by hue, which still holds when the colour is not read at all. The art is graded warm to match.',
    keeps: 'The strongest hot-and-cold contrast of the ten — the frame reads like forge light.',
    costs: 'Orange is the loudest chrome here, and the panel competes with the splash art behind it.',
    tags: ['ember', 'warm', 'duotone'],
    sw: ['#0c0604', '#1c1210', '#ff7f38', '#ffd2a6', '#ffb27a', '#9fc6e8', '#c3a2ff'],
  },
  {
    id: 'rose', layout: 'atrium', theme: 'rose', name: 'Atrium · Rose Gold', tag: 'Rose + gold',
    intent: 'A rose chrome on a plum-black field, gold on the notables and periwinkle on the cluster modifiers: warm metal against a cold field, and not one hue used twice. A coral marks the craft target, so the warm notes have somewhere to point.',
    keeps: 'The only rose chrome in the set, and the softest warm-against-cool pairing of the ten.',
    costs: 'Rose reads as a mood more than as a signal, so the values have to stay gold to be found.',
    tags: ['rose', 'gold', 'jewel'],
    sw: ['#0a0614', '#171029', '#f07d9f', '#ffb9cb', '#ffd479', '#9dc4ff', '#ff9d84'],
  },
  {
    id: 'honey', layout: 'atrium', theme: 'honey', name: 'Atrium · Honey', tag: 'Gold chrome',
    intent: 'Here the gold is not a highlight on someone else\u2019s palette — it is the chrome: tabs, chips, active fills and every value. Warm charcoal underneath and steel blue on the modifiers, so the frame does not sink into one warm blur.',
    keeps: 'The warmest gold of the ten, and the only palette where a value and the chrome are the same colour.',
    costs: 'Gold carries weight — any darker and it turns brown, so every value stays high and bright.',
    tags: ['honey', 'gold', 'warm'],
    sw: ['#0b0803', '#141311', '#ffc04a', '#ffd98f', '#ffe3a8', '#8fb4e8', '#ffb3c1'],
  },
  {
    id: 'steel', layout: 'atrium', theme: 'steel', name: 'Atrium · Steel', tag: 'Matte grey-blue',
    intent: 'A desaturated blue-grey chrome, hairline rules, almost no glow and greyscale art: the frame the data has to carry on its own. No accent competes with a number.',
    keeps: 'The quietest frame of the ten, and the one that survives a dim monitor.',
    costs: 'At a glance it is the least distinct — closest to Noir in mood, only bluer.',
    tags: ['steel', 'matte', 'quiet'],
    sw: ['#06090c', '#101820', '#a9c9df', '#d5e6f2', '#dcecf8', '#8fa3b9', '#ffcf8a'],
  },
];

function variantSection(v, index) {
  const n = String(index + 1).padStart(2, '0');
  return `
    <section class="variant" id="${v.id}">
      <div class="v-head">
        <div class="v-num">${n}</div>
        <div class="v-copy">
          <h2>${v.name} <span class="v-tag">${v.tag}</span></h2>
          <p>${v.intent}</p>
          <div class="v-tags">${v.tags.map((t) => `<span>${t}</span>`).join('')}</div>
        </div>
        <div class="v-swatches">${v.sw.map((c) => `<i style="background:${c}" title="${c}"></i>`).join('')}</div>
      </div>
      <div class="v-frame"><div class="mock m-${v.layout || v.id} t-${v.theme || v.id}" data-layout="${v.id}" data-tab="clusters">${L[v.layout || v.id]()}</div></div>
      <div class="v-notes">
        <div><b>Keeps</b><span>${v.keeps}</span></div>
        <div><b>Costs</b><span>${v.costs}</span></div>
      </div>
    </section>`;
}

/* ============================================================== interactions */

/* Four of the six destinations are still being built. Their tab answers and their plate changes, but
   the page under the bar is left empty — rather than wearing the cluster study's numbers, its skills
   and its crafting routes under another tab's name, which reads as a feature that already works. */
const PENDING = new Set(['watchers', 'rare', 'flasks', 'economy']);

function setTab(mock, tab) {
  mock.dataset.tab = tab;
  mock.classList.toggle('is-pending', PENDING.has(tab));
}

/**
 * Selecting a skill rewrites every hero name in the mock; selecting a combination rewrites the
 * crafting target; the size chips filter the combination list. Same hand-off the real app makes.
 */
function wireMock(mock) {
  const pickAll = (sel, el) => mock.querySelectorAll(sel).forEach((n) => n.classList.toggle('on', n === el));
  setTab(mock, mock.dataset.tab || 'clusters');

  mock.querySelectorAll('[data-theme]').forEach((b) => {
    const on = mock.classList.contains('t-' + b.dataset.theme);
    b.classList.toggle('on', on);
    b.setAttribute('aria-pressed', String(on));
  });

  mock.addEventListener('click', (event) => {
    const target = event.target;
    if (!target || typeof target.closest !== 'function') return;

    const nav = target.closest('[data-nav]');
    if (nav) {
      // Remember which destination we came from, so Cancel / Save can put the bar back.
      const main = [...mock.querySelectorAll('[data-nav][data-view="main"]')];
      const at = main.indexOf(nav);
      if (at !== -1) mock.dataset.lastTab = String(at);
      pickAll('[data-nav]', nav);
      mock.classList.toggle('view-settings', nav.dataset.view === 'settings');
      /* the plate follows the destination, exactly like the bar highlight does */
      setTab(mock, nav.dataset.tab || 'clusters');
      return;
    }

    if (target.closest('[data-return]')) {
      mock.classList.remove('view-settings');
      const main = [...mock.querySelectorAll('[data-nav][data-view="main"]')];
      const back = Math.min(Number(mock.dataset.lastTab || 0), main.length - 1);
      main.forEach((n, i) => n.classList.toggle('on', i === back));
      if (main[back]) setTab(mock, main[back].dataset.tab || 'clusters');
      const gear = mock.querySelector('[data-nav][data-view="settings"]');
      if (gear) gear.classList.remove('on');
      return;
    }

    const sub = target.closest('[data-subtab]');
    if (sub) {
      mock.querySelectorAll('[data-subtab]').forEach((b) => {
        const on = b === sub;
        b.classList.toggle('on', on);
        b.setAttribute('aria-selected', String(on));
      });
      mock.querySelectorAll('.a-setpane[data-pane]').forEach((pane) => { pane.hidden = pane.dataset.pane !== sub.dataset.subtab; });
      return;
    }

    const theme = target.closest('[data-theme]');
    if (theme) {
      VARIANTS.forEach((v) => mock.classList.remove('t-' + v.theme));
      mock.classList.add('t-' + theme.dataset.theme);
      mock.querySelectorAll('[data-theme]').forEach((b) => {
        const on = b === theme;
        b.classList.toggle('on', on);
        b.setAttribute('aria-pressed', String(on));
      });
      return;
    }

    const sw = target.closest('[data-switch]');
    if (sw) {
      const on = !sw.classList.contains('on');
      sw.classList.toggle('on', on);
      sw.setAttribute('aria-pressed', String(on));
      return;
    }

    const seg = target.closest('[data-seg]');
    if (seg) {
      const group = seg.closest('[data-seggroup]');
      if (group) [...group.querySelectorAll('[data-seg]')].forEach((n) => n.classList.toggle('on', n === seg));
      return;
    }

    const toggle = target.closest('[data-toggle]');
    if (toggle) {
      const on = !toggle.classList.contains('on');
      toggle.classList.toggle('on', on);
      toggle.setAttribute('aria-pressed', String(on));
      mock.querySelectorAll('[data-' + toggle.dataset.toggle + ']').forEach((el) => el.classList.toggle('hidden', !on));
      return;
    }

    const size = target.closest('[data-size]');
    if (size) {
      pickAll('[data-size]', size);
      const want = (size.dataset.size || '').toLowerCase();
      mock.querySelectorAll('[data-combo][data-cluster-size]').forEach((row) => {
        row.classList.toggle('off', Boolean(want) && row.dataset.clusterSize.toLowerCase() !== want);
      });
      return;
    }

    const combo = target.closest('[data-combo]');
    if (combo) {
      pickAll('[data-combo]', combo);
      const name = (combo.dataset.label || '').trim();
      if (name) mock.querySelectorAll('[data-craft-combo]').forEach((el) => { el.textContent = name; });
      return;
    }

    const skill = target.closest('[data-pick]');
    if (skill) {
      pickAll('[data-pick]', skill);
      const name = (skill.dataset.label || '').trim();
      if (name) mock.querySelectorAll('[data-hero-name]').forEach((el) => { el.textContent = name; });
    }
  });
}

/** Bars grow from zero the first time a mock is on screen. */
function animateBars(mock) {
  if (typeof window.requestAnimationFrame !== 'function') { mock.classList.add('lit'); return; }
  window.requestAnimationFrame(() => window.requestAnimationFrame(() => mock.classList.add('lit')));
}

function build() {
  document.getElementById('galList').innerHTML = VARIANTS.map(variantSection).join('');

  document.getElementById('galIndex').innerHTML = `
    <div class="idx-cap">The ten</div>
    ${VARIANTS.map((v, i) => `
      <a href="#${v.id}" data-target="${v.id}">
        <b>${String(i + 1).padStart(2, '0')}</b><span>${v.name}</span>
      </a>`).join('')}
    <div class="idx-foot">One layout, ten palettes. Hover and click inside any frame: skills and combinations all answer.</div>`;

  document.querySelectorAll('.gal-index a').forEach((a) => {
    a.addEventListener('click', (e) => {
      e.preventDefault();
      const target = document.getElementById(a.dataset.target);
      if (target && target.scrollIntoView) target.scrollIntoView({ behavior: 'smooth', block: 'start' });
    });
  });

  document.querySelectorAll('.mock').forEach((mock) => { wireMock(mock); animateBars(mock); });

  document.querySelectorAll('.v-frame').forEach((frame) => {
    const btn = document.createElement('button');
    btn.className = 'frame-zoom';
    btn.type = 'button';
    btn.textContent = '1:1';
    btn.addEventListener('click', () => {
      const full = frame.classList.toggle('full');
      btn.textContent = full ? 'fit' : '1:1';
      fitFrames();
    });
    frame.appendChild(btn);
  });

  fitFrames();
  window.addEventListener('resize', fitFrames);
  observeSections();
}

function fitFrames() {
  document.querySelectorAll('.v-frame').forEach((frame) => {
    const mock = frame.firstElementChild;
    if (!mock || !mock.classList || !frame.clientWidth) return;
    if (frame.classList.contains('full')) { mock.style.transform = 'none'; return; }
    const scale = Math.min(1, frame.clientWidth / 1280);
    mock.style.transform = `scale(${scale})`;
    frame.style.height = `${Math.round(720 * scale)}px`;
  });
}

function observeSections() {
  if (typeof IntersectionObserver === 'undefined') return;

  const sections = document.querySelectorAll('.variant');
  const links = new Map([...document.querySelectorAll('.gal-index a')].map((a) => [a.dataset.target, a]));

  const io = new IntersectionObserver((entries) => {
    entries.forEach((entry) => {
      if (!entry.isIntersecting) return;
      links.forEach((a) => a.classList.remove('on'));
      const link = links.get(entry.target.id);
      if (link) link.classList.add('on');
    });
  }, { rootMargin: '-45% 0px -50% 0px' });

  sections.forEach((s) => io.observe(s));
}

/* the background study (backdrops.html) reuses the mock template and the wiring, so both are
   published; scripts see each other's top-level consts in a browser, but not through eval */
window.FE = { L, D, art, wireMock, fitFrames };

/* the gallery is the only page that owns these containers */
if (document.getElementById('galList')) build();

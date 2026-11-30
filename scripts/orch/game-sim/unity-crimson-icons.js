/* unity-crimson-icons.js - Exact Crimson Containment SVG vector icons & Toolkit art URLs.
   Paths mirror Assets/01_Game/08_UI/Toolkit/Icons/*.svg using currentColor for zero-latency
   CSS tinting (--zc-muted idle, --zc-bone hover, --zc-crimson-bright active) with zero 404s. */

const ART_PREFIX = '/api/game-sim/unity-art/file/';

export function toolkitArtUrl(relPath) {
  if (!relPath) return '';
  return ART_PREFIX + relPath.split('/').map(encodeURIComponent).join('/');
}

export const CRIMSON_ART = {
  portraits: [
    toolkitArtUrl('Assets/01_Game/08_UI/Toolkit/Art/Portraits/portrait_01.jpg'),
    toolkitArtUrl('Assets/01_Game/08_UI/Toolkit/Art/Portraits/portrait_02.jpg'),
    toolkitArtUrl('Assets/01_Game/08_UI/Toolkit/Art/Portraits/portrait_03.jpg'),
    toolkitArtUrl('Assets/01_Game/08_UI/Toolkit/Art/Portraits/portrait_04.jpg')
  ],
  mainPeace: toolkitArtUrl('Assets/01_Game/08_UI/Toolkit/Art/MainMenu/main_peace.jpg'),
  mainNightmare: toolkitArtUrl('Assets/01_Game/08_UI/Toolkit/Art/MainMenu/main_nightmare.jpg'),
  pauseSafehouse: toolkitArtUrl('Assets/01_Game/08_UI/Toolkit/Art/Pause/pause_01_safehouse.jpg'),
  settingsBackdrop: toolkitArtUrl('Assets/01_Game/08_UI/Toolkit/Art/MainMenu/main_peace.jpg'),
  fonts: [
    [400, toolkitArtUrl('Assets/03_ThirdParty/Mind Code Interactive/Easy Build System/Packages/Samples/Shared/Art/UI/Montserrat Font/Montserrat-Regular.ttf')],
    [600, toolkitArtUrl('Assets/03_ThirdParty/Mind Code Interactive/Easy Build System/Packages/Samples/Shared/Art/UI/Montserrat Font/Montserrat-SemiBold.ttf')],
    [700, toolkitArtUrl('Assets/03_ThirdParty/Mind Code Interactive/Easy Build System/Packages/Samples/Shared/Art/UI/Montserrat Font/Montserrat-Bold.ttf')],
    [800, toolkitArtUrl('Assets/03_ThirdParty/Mind Code Interactive/Easy Build System/Packages/Samples/Shared/Art/UI/Montserrat Font/Montserrat-ExtraBold.ttf')]
  ]
};

const SVG_NS = 'http://www.w3.org/2000/svg';

export const CRIMSON_ICONS = {
  'zombera-mark': {
    vb: '0 0 36 25',
    fillOnly: true,
    body: '<path fill="currentColor" d="M8 2h25l-5 6H4zm11 8h9L13 24H4zM2 18h6l-5 6H0zM23 18h9l-4 6H19z"/>'
  },
  'nav-squad': {
    vb: '0 0 24 24',
    body: '<circle cx="9" cy="8" r="3"/><circle cx="17" cy="9" r="2.5"/><path d="M3 19c0-3 2.5-5 6-5s6 2 6 5"/><path d="M15 14.5c2.5 0 5 1.5 5 4.5"/>'
  },
  'nav-inventory': {
    vb: '0 0 24 24',
    body: '<rect x="5" y="7" width="14" height="13" rx="2"/><path d="M9 7V5a3 3 0 0 1 6 0v2"/><line x1="5" y1="13" x2="19" y2="13"/><line x1="12" y1="11" x2="12" y2="15"/>'
  },
  'nav-crafting': {
    vb: '0 0 24 24',
    body: '<path d="M14.7 6.3a4 4 0 0 0-5.4 5.4L4 17l3 3 5.3-5.3a4 4 0 0 0 5.4-5.4l-2.2 2.2-2-2z"/>'
  },
  'nav-map': {
    vb: '0 0 24 24',
    body: '<polygon points="3 6 9 4 15 7 21 5 21 18 15 20 9 17 3 19"/><line x1="9" y1="4" x2="9" y2="17"/><line x1="15" y1="7" x2="15" y2="20"/>'
  },
  'nav-missions': {
    vb: '0 0 24 24',
    body: '<rect x="5" y="4" width="14" height="17" rx="1.5"/><path d="M9 4h6v3H9z"/><path d="M8.5 12l2 2 4.5-4.5"/><line x1="9" y1="17" x2="15" y2="17"/>'
  },
  'nav-formations': {
    vb: '0 0 24 24',
    body: '<polyline points="5 16 12 10 19 16"/><polyline points="5 11 12 5 19 11"/><polyline points="5 21 12 15 19 21"/>'
  },
  'nav-jobs': {
    vb: '0 0 24 24',
    body: '<path d="M4 14a8 8 0 0 1 16 0"/><line x1="2" y1="14" x2="22" y2="14"/><line x1="12" y1="6" x2="12" y2="10"/><path d="M6 17c1.5 2 10.5 2 12 0"/>'
  },
  'nav-factions': {
    vb: '0 0 24 24',
    body: '<line x1="5" y1="4" x2="5" y2="21"/><path d="M5 5h12l-2.5 4.5L17 14H5"/>'
  },
  'form-def': {
    vb: '0 0 24 24',
    body: '<path d="M12 3l7 3v6c0 4.5-3 7.5-7 9-4-1.5-7-4.5-7-9V6z"/>'
  },
  'form-spr': {
    vb: '0 0 24 24',
    body: '<circle cx="12" cy="12" r="2"/><circle cx="5" cy="6" r="2"/><circle cx="19" cy="6" r="2"/><circle cx="5" cy="18" r="2"/><circle cx="19" cy="18" r="2"/>'
  },
  'form-wdg': {
    vb: '0 0 24 24',
    body: '<polygon points="12 4 20 19 12 15 4 19"/>'
  },
  'form-cir': {
    vb: '0 0 24 24',
    body: '<circle cx="12" cy="12" r="7"/><circle cx="12" cy="12" r="2"/>'
  },
  'form-spw': {
    vb: '0 0 24 24',
    body: '<line x1="4" y1="8" x2="20" y2="8"/><line x1="4" y1="16" x2="20" y2="16"/><circle cx="8" cy="8" r="1.5"/><circle cx="16" cy="8" r="1.5"/><circle cx="12" cy="16" r="1.5"/>'
  },
  'ui-build': {
    vb: '0 0 24 24',
    body: '<path d="M14 4l6 6-3 3-6-6z"/><line x1="11" y1="13" x2="4" y2="20"/><path d="M5 6l4 4"/><path d="M15 16l4 4"/>'
  },
  'ui-crown': {
    vb: '0 0 24 24',
    body: '<polygon points="3 18 5 8 10 12 12 6 14 12 19 8 21 18"/>'
  },
  'ui-helmet': {
    vb: '0 0 24 24',
    body: '<path d="M4 14a8 8 0 0 1 16 0v2H4z"/><line x1="3" y1="16" x2="21" y2="16"/>'
  },
  'ui-pack': {
    vb: '0 0 24 24',
    body: '<rect x="6" y="7" width="12" height="13" rx="2"/><path d="M9 7V5a3 3 0 0 1 6 0v2"/><line x1="6" y1="13" x2="18" y2="13"/>'
  },
  'ui-dice': {
    vb: '0 0 24 24',
    body: '<rect x="4" y="4" width="16" height="16" rx="2"/><circle cx="9" cy="9" r="1.1" fill="currentColor"/><circle cx="15" cy="9" r="1.1" fill="currentColor"/><circle cx="12" cy="12" r="1.1" fill="currentColor"/><circle cx="9" cy="15" r="1.1" fill="currentColor"/><circle cx="15" cy="15" r="1.1" fill="currentColor"/>'
  },
  'ui-reset': {
    vb: '0 0 24 24',
    body: '<path d="M4 12a8 8 0 1 0 2.3-5.6L4 8.5"/><polyline points="4 4 4 8.5 8.5 8.5"/>'
  }
};

export function crimsonIconSvg(name) {
  const def = CRIMSON_ICONS[name];
  if (!def) return '';
  if (def.fillOnly) {
    return `<svg xmlns="${SVG_NS}" viewBox="${def.vb}" aria-hidden="true">${def.body}</svg>`;
  }
  return `<svg xmlns="${SVG_NS}" viewBox="${def.vb}" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true">${def.body}</svg>`;
}

export function crimsonIconEl(name, cls = 'zc-icon') {
  const wrap = document.createElement('span');
  wrap.className = cls;
  wrap.setAttribute('aria-hidden', 'true');
  wrap.innerHTML = crimsonIconSvg(name);
  return wrap;
}

export function crimsonPortraitUrl(index) {
  const list = CRIMSON_ART.portraits;
  return list[Math.abs(index | 0) % list.length];
}

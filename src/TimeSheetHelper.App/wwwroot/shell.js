// Navigation shell interop (nav-c contracts §1.2): shortcuts, theme and panel preferences. No dependency.
const THEME_KEY = "tsh.theme";
const PANEL_KEY = "tsh.panel";
// Width in px of the day view's detail panel, set with its splitter ("--detail-w" on <html>; absent = the CSS default).
const DETAIL_KEY = "tsh.detailWidth";
const DETAIL_MIN = 320;
const LIST_MIN = 480;
const DETAIL_STEP = 16;

let listener = null;
let headObserver = null;

// Publishes the height of the sticky shell header as --week-head-h, so sticky page content (the day detail panel) sits right under it.
function observeHeader() {
  const head = document.querySelector(".week-head");
  if (!head || typeof ResizeObserver !== "function") return;
  headObserver = new ResizeObserver(() => {
    document.documentElement.style.setProperty("--week-head-h", `${Math.ceil(head.getBoundingClientRect().height)}px`);
  });
  headObserver.observe(head);
}

function read(key) {
  try {
    return localStorage.getItem(key);
  } catch {
    return null;
  }
}

function write(key, value) {
  try {
    localStorage.setItem(key, value);
  } catch {
    /* storage unavailable: preference kept for the session only */
  }
}

function isEditable(target) {
  if (!(target instanceof Element)) return false;
  if (target.isContentEditable) return true;
  const tag = target.tagName;
  return tag === "INPUT" || tag === "TEXTAREA" || tag === "SELECT";
}

// AltGr (reported as Ctrl+Alt on Windows) types characters such as "[" and "]" on AZERTY/CSA layouts.
function isAltGraph(e) {
  return (e.ctrlKey && e.altKey && !e.metaKey) || (typeof e.getModifierState === "function" && e.getModifierState("AltGraph"));
}

// Alt+digit gives a symbol on some layouts (AZERTY, macOS Option): fall back to the physical key.
function normalizedKey(e) {
  if (isAltGraph(e)) return e.key;
  if (e.altKey) {
    const digit = /^(?:Digit|Numpad)(\d)$/.exec(e.code || "");
    if (digit) return digit[1];
    if (e.code === "KeyT") return "t";
  }
  if ((e.ctrlKey || e.metaKey) && e.code === "KeyB") return "b";
  return e.key;
}

function isShortcutCandidate(e, key) {
  if (isAltGraph(e)) return key === "[" || key === "]";
  if (e.altKey) return /^[1-8]$/.test(key) || key.toLowerCase() === "t";
  if (e.ctrlKey || e.metaKey) return key.toLowerCase() === "b";
  return key === "[" || key === "]";
}

export function init(dotNetRef) {
  dispose();
  listener = (e) => {
    if (e.defaultPrevented || e.isComposing) return;
    const key = normalizedKey(e);
    if (!key || !isShortcutCandidate(e, key)) return;
    const chord = {
      key,
      alt: e.altKey,
      ctrl: e.ctrlKey,
      meta: e.metaKey,
      shift: e.shiftKey,
      inEditableField: isEditable(e.target),
    };
    // The same guards as ShortcutMap.Resolve: when .NET would ignore the key, skip the round trip and keep the browser behaviour.
    const handled = isAltGraph(e) || !e.altKey ? !chord.inEditableField : !(e.ctrlKey || e.metaKey);
    if (!handled) return;
    e.preventDefault();
    dotNetRef.invokeMethodAsync("OnShortcut", chord).catch(() => {
      /* circuit gone */
    });
  };
  document.addEventListener("keydown", listener);
  observeHeader();
  applyStoredDetailWidth();
  document.addEventListener("pointerdown", onSplitterPointerDown);
  document.addEventListener("keydown", onSplitterKeyDown);
  document.addEventListener("dblclick", onSplitterDoubleClick);
  document.addEventListener("focusin", onSplitterFocus);
}

// Splitter between the day list and its detail panel: drag, arrow keys (Maj = larger steps), Home/End, double-click or
// Entrée to go back to the default width. Delegated listeners, so the page can render the splitter at any time, and
// nothing goes through the circuit while dragging.
function splitterOf(target) {
  return target instanceof Element ? target.closest(".splitter[aria-controls]") : null;
}

function splitterPanel(splitter) {
  return document.getElementById(splitter.getAttribute("aria-controls"));
}

function detailBounds(splitter) {
  const body = splitter.parentElement;
  const max = Math.max(DETAIL_MIN, body.clientWidth - splitter.offsetWidth - LIST_MIN);
  return { min: DETAIL_MIN, max };
}

function detailWidth(splitter) {
  const panel = splitterPanel(splitter);
  return panel ? Math.round(panel.getBoundingClientRect().width) : DETAIL_MIN;
}

function describeSplitter(splitter) {
  const { min, max } = detailBounds(splitter);
  const width = detailWidth(splitter);
  splitter.setAttribute("aria-valuemin", String(min));
  splitter.setAttribute("aria-valuemax", String(max));
  splitter.setAttribute("aria-valuenow", String(width));
  splitter.setAttribute("aria-valuetext", `Panneau de détail : ${width} px`);
}

function setDetailWidth(splitter, width) {
  const { min, max } = detailBounds(splitter);
  const clamped = Math.round(Math.min(max, Math.max(min, width)));
  document.documentElement.style.setProperty("--detail-w", `${clamped}px`);
  describeSplitter(splitter);
  return clamped;
}

function resetDetailWidth(splitter) {
  document.documentElement.style.removeProperty("--detail-w");
  try {
    localStorage.removeItem(DETAIL_KEY);
  } catch {
    /* storage unavailable */
  }
  describeSplitter(splitter);
}

function applyStoredDetailWidth() {
  const stored = Number.parseInt(read(DETAIL_KEY) ?? "", 10);
  if (Number.isFinite(stored) && stored >= DETAIL_MIN) {
    document.documentElement.style.setProperty("--detail-w", `${stored}px`);
  }
}

function onSplitterPointerDown(e) {
  const splitter = splitterOf(e.target);
  if (!splitter || e.button !== 0 || !splitterPanel(splitter)) return;
  e.preventDefault();
  const startX = e.clientX;
  const startWidth = detailWidth(splitter);
  let width = startWidth;
  splitter.setPointerCapture(e.pointerId);
  document.documentElement.classList.add("resizing-detail");

  // The panel is on the right: moving the pointer to the left widens it.
  const move = (ev) => {
    width = setDetailWidth(splitter, startWidth + (startX - ev.clientX));
  };
  const end = () => {
    splitter.removeEventListener("pointermove", move);
    splitter.removeEventListener("pointerup", end);
    splitter.removeEventListener("pointercancel", end);
    splitter.removeEventListener("lostpointercapture", end);
    document.documentElement.classList.remove("resizing-detail");
    if (width !== startWidth) write(DETAIL_KEY, String(width));
  };
  splitter.addEventListener("pointermove", move);
  splitter.addEventListener("pointerup", end);
  splitter.addEventListener("pointercancel", end);
  splitter.addEventListener("lostpointercapture", end);
}

function onSplitterKeyDown(e) {
  const splitter = splitterOf(e.target);
  if (!splitter || e.altKey || e.ctrlKey || e.metaKey) return;
  const step = e.shiftKey ? DETAIL_STEP * 4 : DETAIL_STEP;
  const { min, max } = detailBounds(splitter);
  const current = detailWidth(splitter);
  let width;
  switch (e.key) {
    case "ArrowLeft":
      width = current + step;
      break;
    case "ArrowRight":
      width = current - step;
      break;
    case "Home":
      width = min;
      break;
    case "End":
      width = max;
      break;
    case "Enter":
      e.preventDefault();
      resetDetailWidth(splitter);
      return;
    default:
      return;
  }
  e.preventDefault();
  write(DETAIL_KEY, String(setDetailWidth(splitter, width)));
}

function onSplitterDoubleClick(e) {
  const splitter = splitterOf(e.target);
  if (splitter) resetDetailWidth(splitter);
}

function onSplitterFocus(e) {
  const splitter = splitterOf(e.target);
  if (splitter) describeSplitter(splitter);
}

export function getPrefs() {
  const stored = read(THEME_KEY);
  const theme = stored === "light" || stored === "dark" ? stored : "system";
  return { theme, panel: read(PANEL_KEY) !== "0" };
}

export function setTheme(theme) {
  if (theme === "light" || theme === "dark") {
    document.documentElement.dataset.theme = theme;
    write(THEME_KEY, theme);
  } else if (theme === "system") {
    delete document.documentElement.dataset.theme;
    try {
      localStorage.removeItem(THEME_KEY);
    } catch {
      /* storage unavailable */
    }
  }
}

export function setPanel(open) {
  document.documentElement.dataset.panel = open ? "1" : "0";
  write(PANEL_KEY, open ? "1" : "0");
}

const FOCUSABLE = "a[href], button, input, select, textarea, summary, [tabindex]:not([tabindex='-1'])";

let trap = null;

function focusables(root) {
  return Array.from(root.querySelectorAll(FOCUSABLE)).filter(
    (el) => !el.disabled && !el.closest("[inert]") && el.getClientRects().length > 0
  );
}

function releaseTrap() {
  if (trap) document.removeEventListener("keydown", trap, true);
  trap = null;
}

// Locks the page scroll and keeps Tab focus inside the panel while the mobile drawer is open.
export function setDrawerOpen(open) {
  document.documentElement.classList.toggle("drawer-open", !!open);
  releaseTrap();
  if (!open) return;
  trap = (e) => {
    if (e.key !== "Tab" || e.altKey || e.ctrlKey || e.metaKey) return;
    const panel = document.getElementById("panel");
    if (!panel) return;
    const items = focusables(panel);
    if (items.length === 0) return;
    const first = items[0];
    const last = items[items.length - 1];
    const active = document.activeElement;
    if (!panel.contains(active)) {
      e.preventDefault();
      (e.shiftKey ? last : first).focus();
    } else if (e.shiftKey && active === first) {
      e.preventDefault();
      last.focus();
    } else if (!e.shiftKey && active === last) {
      e.preventDefault();
      first.focus();
    }
  };
  document.addEventListener("keydown", trap, true);
}

export function dispose() {
  if (listener) document.removeEventListener("keydown", listener);
  listener = null;
  headObserver?.disconnect();
  headObserver = null;
  document.removeEventListener("pointerdown", onSplitterPointerDown);
  document.removeEventListener("keydown", onSplitterKeyDown);
  document.removeEventListener("dblclick", onSplitterDoubleClick);
  document.removeEventListener("focusin", onSplitterFocus);
  releaseTrap();
}

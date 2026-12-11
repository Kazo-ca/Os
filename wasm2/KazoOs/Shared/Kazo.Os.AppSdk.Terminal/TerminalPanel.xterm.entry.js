// Bundled by build.mjs into wwwroot/xterm/xterm.bundle.js (plus xterm.bundle.css for the
// stylesheet import below). Only TerminalPanel.razor.js imports it: xterm.js stays private to
// the terminal library, which exposes nothing but "write bytes", "focus" and "dispose" to C#.
//
// xterm.js is used exactly as a hardware terminal is (ADR 0061): it renders the bytes the
// shell and its commands write (ECMA-48 control sequences included) and sends back the bytes
// the keyboard produces. Line editing, history, completion and the alternate-screen frames
// are all decided in C# (TerminalPanel, TerminalLineEditor, TerminalInputDecoder).
import { Terminal } from "@xterm/xterm";
import { FitAddon } from "@xterm/addon-fit";
import "@xterm/xterm/css/xterm.css";

// Loaded once per module URL (the browser caches dynamic import()s), so the stylesheet
// injection only ever runs a single time.
const stylesheetHref = new URL("./xterm.bundle.css", import.meta.url).href;
if (!document.querySelector(`link[href="${stylesheetHref}"]`)) {
  const link = document.createElement("link");
  link.rel = "stylesheet";
  link.href = stylesheetHref;
  document.head.appendChild(link);
}

// The 16-colour ANSI palette. Kept close to the legacy terminal's (src/apps/terminal.ts) so
// coloured output looks the same, with Kazo OS's accent green. Background, foreground and
// cursor come from the design tokens of the host element (see themeFor).
const ANSI_PALETTE = {
  black: "#1b2126",
  red: "#ff5c57",
  green: "#42d392",
  yellow: "#f3f99d",
  blue: "#57c7ff",
  magenta: "#ff6ac1",
  cyan: "#9aedfe",
  white: "#e6edf1",
  brightBlack: "#6b7b86",
  brightRed: "#ff8a85",
  brightGreen: "#69ff94",
  brightYellow: "#ffffa5",
  brightBlue: "#8cd9ff",
  brightMagenta: "#ff92df",
  brightCyan: "#c4f7ff",
  brightWhite: "#ffffff"
};

// ADR 0105: the high-contrast palette. Every colour reads at 7:1 or more on the black background
// of the high-contrast layer (black itself stays dim: it is the "invisible" colour of ANSI art).
const HIGH_CONTRAST_PALETTE = {
  black: "#4d4d4d",
  red: "#ff7070",
  green: "#00ff9c",
  yellow: "#ffff00",
  blue: "#66ccff",
  magenta: "#ff8cff",
  cyan: "#00ffff",
  white: "#ffffff",
  brightBlack: "#b3b3b3",
  brightRed: "#ff9e9e",
  brightGreen: "#7dffc9",
  brightYellow: "#ffff80",
  brightBlue: "#99ddff",
  brightMagenta: "#ffb3ff",
  brightCyan: "#80ffff",
  brightWhite: "#ffffff"
};

function cssValue(style, name, fallback) {
  const value = style.getPropertyValue(name).trim();
  return value.length > 0 ? value : fallback;
}

function themeFor(host, highContrast) {
  const style = getComputedStyle(host);
  const accent = cssValue(style, "--kos-accent", "#42d392");
  if (highContrast) {
    return {
      ...HIGH_CONTRAST_PALETTE,
      background: "#000000",
      foreground: "#ffffff",
      cursor: "#ffff00",
      cursorAccent: "#000000",
      selectionBackground: "#ffff00",
      selectionForeground: "#000000",
      scrollbarSliderBackground: "rgba(255, 255, 255, 0.5)",
      scrollbarSliderHoverBackground: "rgba(255, 255, 0, 0.7)",
      scrollbarSliderActiveBackground: "#ffff00"
    };
  }

  return {
    ...ANSI_PALETTE,
    background: cssValue(style, "--kos-bg-base", "#0d1114"),
    foreground: cssValue(style, "--kos-text-primary", "#f4f7f8"),
    cursor: accent,
    cursorAccent: cssValue(style, "--kos-bg-base", "#0d1114"),
    selectionBackground: "rgba(66, 211, 146, 0.3)",
    // xterm.js draws its own scrollbar: tint its slider with the accent.
    scrollbarSliderBackground: "rgba(66, 211, 146, 0.25)",
    scrollbarSliderHoverBackground: "rgba(66, 211, 146, 0.45)",
    scrollbarSliderActiveBackground: "rgba(66, 211, 146, 0.6)"
  };
}

/**
 * Copies the terminal selection through a real `copy` event instead of navigator.clipboard, so the
 * OS clipboard bridge (hostClipboard.js, ADR 0065) sees it like any native copy: the text becomes the
 * Kazo OS clipboard entry (origin GuestNative) and reaches the host only when
 * /etc/kazoos/clipboard.config allows guest-to-host sharing. Writing navigator.clipboard directly
 * would skip both. The capture listener puts the text in the event, the bridge reads it in the bubble
 * phase on window.
 */
function copyAsNativeCopy(text) {
  const fill = (event) => {
    if (event.clipboardData) {
      event.clipboardData.setData("text/plain", text);
      event.preventDefault();
    }
  };

  document.addEventListener("copy", fill, { capture: true, once: true });
  try {
    document.execCommand("copy");
  } catch {
    // No copy event could be raised: nothing is copied, as with a refused native copy.
  } finally {
    document.removeEventListener("copy", fill, { capture: true });
  }
}

/**
 * Browser shortcuts the terminal must leave alone so the surrounding UI still gets them:
 * the console's tab shortcuts (TerminalTabs, ADR 0058 section 4) and the clipboard ones.
 * Returning false from xterm's custom key handler lets the event bubble untouched.
 */
function isHostShortcut(event) {
  if (!event.ctrlKey || event.altKey || event.metaKey) {
    return false;
  }

  const key = event.key.toLowerCase();
  if (event.shiftKey && (key === "t" || key === "w")) {
    return true;
  }

  return !event.shiftKey && (event.key === "PageUp" || event.key === "PageDown");
}

/**
 * Creates an xterm.js terminal inside `host` and wires it to the TerminalPanel .NET object:
 * keyboard bytes go to OnTerminalData, the character-cell size to UpdateTerminalViewport.
 */
export function createTerminal(host, dotNet, options) {
  const style = getComputedStyle(host);
  // ADR 0105: the panel's font size is in rem, so it already carries the text size; the
  // high-contrast palette and the steady cursor come from the session's accessibility preferences.
  const terminal = new Terminal({
    cursorBlink: !options?.reducedMotion,
    cursorStyle: "block",
    fontFamily: style.fontFamily || "monospace",
    fontSize: Number.parseFloat(style.fontSize) || 14,
    lineHeight: 1.2,
    scrollback: options?.scrollback ?? 5000,
    allowProposedApi: false,
    theme: themeFor(host, !!options?.highContrast)
  });
  const fit = new FitAddon();
  terminal.loadAddon(fit);
  terminal.open(host);

  const textarea = terminal.textarea;
  if (textarea) {
    textarea.setAttribute("aria-label", options?.ariaLabel ?? "Terminal command input");
    if (options?.useVirtualKeyboard) {
      // A touch focus must not open the platform keyboard: Kazo OS's own keyboard types.
      textarea.setAttribute("inputmode", "none");
    }
  }

  let disposed = false;
  let lastColumns = 0;
  let lastRows = 0;
  // ADR 0252 §4: while a program owns the keyboard (a full-screen command or a stream), Ctrl+C
  // goes to it even with a selection; Ctrl+Shift+C and Ctrl+Insert still copy.
  let programInput = !!options?.programInput;

  const resize = () => {
    // A hidden panel (an inactive terminal tab) has no size: keep its last viewport.
    if (disposed || host.clientWidth === 0 || host.clientHeight === 0) {
      return;
    }

    try {
      fit.fit();
    } catch {
      return;
    }

    if (terminal.cols !== lastColumns || terminal.rows !== lastRows) {
      lastColumns = terminal.cols;
      lastRows = terminal.rows;
      // Fire-and-forget: a resize can arrive after the .NET side disposed this panel.
      dotNet.invokeMethodAsync("UpdateTerminalViewport", terminal.cols, terminal.rows).catch(() => {});
    }
  };

  const observer = new ResizeObserver(resize);
  observer.observe(host);
  resize();

  terminal.attachCustomKeyEventHandler((event) => {
    if (event.type !== "keydown") {
      return true;
    }

    if (isHostShortcut(event)) {
      return false;
    }

    // Ctrl+Pause (Ctrl+Break, reported as "Cancel" by most browsers) stops the running command:
    // xterm.js sends no data for it, and it never reaches the program (ADR 0252 §4).
    if (event.ctrlKey && (event.key === "Pause" || event.key === "Cancel" || event.code === "Pause")) {
      dotNet.invokeMethodAsync("OnBreak").catch(() => {});
      event.preventDefault();
      return false;
    }

    // Ctrl+Insert copies, as on Windows and in xterm.
    if (event.ctrlKey && !event.shiftKey && !event.altKey && event.key === "Insert") {
      const selection = terminal.getSelection();
      if (selection) {
        copyAsNativeCopy(selection);
      }

      event.preventDefault();
      return false;
    }

    const key = event.key.toLowerCase();
    // Ctrl+C copies when text is selected (and sends ^C otherwise), except while a program owns
    // the keyboard: then it always goes to the program. Ctrl+Shift+C always copies.
    if (event.ctrlKey && !event.altKey && key === "c" && (event.shiftKey || (!programInput && terminal.hasSelection()))) {
      const selection = terminal.getSelection();
      if (selection) {
        copyAsNativeCopy(selection);
      }

      terminal.clearSelection();
      event.preventDefault();
      return false;
    }

    // Ctrl+V / Ctrl+Shift+V: let the browser fire its paste event, which xterm turns into data.
    if (event.ctrlKey && !event.altKey && key === "v") {
      return false;
    }

    return true;
  });

  const dataSubscription = terminal.onData((data) => {
    if (!disposed) {
      dotNet.invokeMethodAsync("OnTerminalData", data).catch(() => {});
    }
  });

  return {
    /**
     * Applies new accessibility preferences (ADR 0105): the font size is re-read from the panel
     * (its rem size follows the text size), then the palette and the cursor; the grid is refitted.
     * Run two frames later so the theme scope's new attributes are already styled.
     */
    applyAccessibility(preferences) {
      if (disposed) {
        return;
      }

      requestAnimationFrame(() => requestAnimationFrame(() => {
        if (disposed) {
          return;
        }

        const current = getComputedStyle(host);
        terminal.options.fontSize = Number.parseFloat(current.fontSize) || 14;
        terminal.options.cursorBlink = !preferences?.reducedMotion;
        terminal.options.theme = themeFor(host, !!preferences?.highContrast);
        resize();
      }));
    },
    write(data) {
      if (!disposed && data) {
        terminal.write(data);
      }
    },
    /** Tells whether a program owns the keyboard (ADR 0252 §4): Ctrl+C then never copies. */
    setProgramInput(active) {
      programInput = !!active;
    },
    /**
     * A program on a stream ended (ADR 0290): once its bytes are parsed, leaves the alternate
     * screen it may have left open and resets the modes it may have turned on, as `reset` would.
     * Resolves with whether the cursor is in the first column.
     */
    leaveProgram() {
      if (disposed) {
        return Promise.resolve(true);
      }

      const atLineStart = () => disposed || terminal.buffer.active.cursorX === 0;
      // What a program may leave on that would break the prompt: mouse reporting (1000, 1002,
      // 1003 and their 1005, 1006, 1015 encodings), bracketed paste (2004), application cursor
      // keys (1) and keypad (ESC >), then a soft reset (DECSTR), colours and a visible cursor.
      const resetModes =
        "\u001b[?1000l\u001b[?1002l\u001b[?1003l\u001b[?1005l\u001b[?1006l\u001b[?1015l" +
        "\u001b[?2004l\u001b[?1l\u001b>\u001b[!p\u001b[0m\u001b[?25h";
      return new Promise((resolve) => {
        terminal.write("", () => {
          if (disposed) {
            resolve(true);
            return;
          }

          const leaveAlternate = terminal.buffer.active.type === "alternate" ? "\u001b[?1049l" : "";
          terminal.write(leaveAlternate + resetModes, () => resolve(atLineStart()));
        });
      });
    },
    focus() {
      if (!disposed) {
        terminal.focus();
      }
    },
    dimensions() {
      return [terminal.cols, terminal.rows];
    },
    dispose() {
      if (disposed) {
        return;
      }

      disposed = true;
      observer.disconnect();
      dataSubscription.dispose();
      terminal.dispose();
    }
  };
}

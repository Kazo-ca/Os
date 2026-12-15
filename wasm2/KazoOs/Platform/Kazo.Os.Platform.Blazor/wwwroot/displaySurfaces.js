// Host side of the detached display surfaces (ADR 0078 §2, doc/en/wasm/dev/detached-display-windows.md).
//
// Only what C# cannot reach lives here: opening a same-origin window of the host browser on an
// empty document, building that document (style sheets mirrored from the desktop, a root for the
// content), moving rendered content in and out, and reporting the window's events (resize, focus,
// close) to DisplaySurfaceService. The window runs no .NET runtime: the main instance renders into
// it, and the JS initializer (Kazo.Os.Platform.Blazor.lib.module.js) mirrors Blazor's event
// listeners onto its document. A secondary screen (ADR 0178 §4) is a surface opened with a
// placement: screens.js chooses its monitor and follows it. An app window shown on the computer's
// desktop (ADR 0294, doc/en/wasm/dev/host-desktop-windows.md) is a surface opened with openHost: at
// the size of the window's content or where it was last time, with the app's icon as favicon, and
// its place reported while it moves. A window shown always on top (ADR 0294 §1) is a surface opened
// with openPip: a Document Picture-in-Picture window, one per tab, placed by the browser.

import * as screens from "./screens.js";

const REGISTRY_KEY = Symbol.for("kazoos.displaySurfaces.documentListeners");
const MIRRORED = "data-kazoos-mirrored";
const GEOMETRY_POLL_MS = 1000;
const surfaces = new Map();
const anchors = new WeakMap();
let unloadHooked = false;

function report(surface, type) {
    const win = surface.window;
    let width = 0;
    let height = 0;
    try {
        width = Math.round(win.innerWidth || 0);
        height = Math.round(win.innerHeight || 0);
    } catch {
        // A closed window has no size.
    }
    surface.dotnet.invokeMethodAsync("OnSurfaceEvent", surface.id, type, width, height).catch(() => { });
}

// Copies the desktop's style sheets (head links and styles, and the <style> elements Blazor
// components render in the body, such as MudBlazor's theme) into the surface, and the root
// element's attributes, so the content looks the same in both windows.
function mirrorStyles(surface) {
    const doc = surface.window.document;
    doc.querySelectorAll(`[${MIRRORED}]`).forEach((node) => node.remove());
    const sources = document.querySelectorAll("link[rel~='stylesheet'], style");
    for (const source of sources) {
        if (source.closest(".kazoos-surface-root")) {
            continue;
        }
        const copy = doc.importNode(source, true);
        copy.setAttribute(MIRRORED, "");
        if (copy.tagName === "LINK") {
            copy.href = source.href;
        }
        doc.head.appendChild(copy);
    }
    for (const name of ["class", "data-theme", "lang", "dir"]) {
        const value = document.documentElement.getAttribute(name);
        if (value === null) {
            doc.documentElement.removeAttribute(name);
        } else {
            doc.documentElement.setAttribute(name, value);
        }
    }
}

function buildDocument(surface, title) {
    const doc = surface.window.document;
    doc.title = title;
    if (!doc.head.querySelector("meta[name='viewport']")) {
        const viewport = doc.createElement("meta");
        viewport.name = "viewport";
        viewport.content = "width=device-width, initial-scale=1";
        doc.head.appendChild(viewport);
    }
    // Relative URLs in the content (images, _content/ assets) resolve as on the desktop.
    const base = doc.createElement("base");
    base.href = document.baseURI;
    doc.head.prepend(base);

    // Runs in the surface's realm: lets the desktop post messages that come from the surface.
    const relay = doc.createElement("script");
    relay.src = new URL("_content/Kazo.Os.Platform.Blazor/displaySurfaceRelay.js", document.baseURI).href;
    surface.relayLoaded = new Promise((resolve) => {
        relay.addEventListener("load", resolve);
        relay.addEventListener("error", resolve);
        setTimeout(resolve, 3000);
    });
    doc.head.appendChild(relay);

    const own = doc.createElement("link");
    own.rel = "stylesheet";
    own.href = new URL("_content/Kazo.Os.Platform.Blazor/displaySurface.css", document.baseURI).href;
    doc.head.appendChild(own);
    mirrorStyles(surface);

    doc.body.className = "kazoos-surface";
    doc.body.setAttribute("data-surface-id", surface.id);
    // Created by the desktop's document, like everything Blazor renders: the content's elements
    // stay objects of the main window, which Blazor's event code expects.
    const root = document.createElement("div");
    root.className = "kazoos-surface-root";
    doc.body.appendChild(root);
    surface.root = root;
}

function watch(surface) {
    const win = surface.window;
    let resizeTimer = null;
    win.addEventListener("resize", () => {
        clearTimeout(resizeTimer);
        resizeTimer = setTimeout(() => report(surface, "resize"), 100);
    });
    win.addEventListener("focus", () => report(surface, "focus"));
    win.addEventListener("blur", () => report(surface, "blur"));

    // The page bridge of an isolated page frame (ADR 0075) posts to its parent window, which is
    // now the surface: hand its messages to the desktop window, where the frame's host listens.
    win.addEventListener("message", (event) => {
        window.dispatchEvent(new MessageEvent("message", {
            data: event.data,
            origin: event.origin,
            source: event.source,
            ports: [...event.ports],
        }));
    });

    // Closing the window, or navigating it away, unloads the surface's document.
    win.addEventListener("pagehide", () => {
        if (surface.ending) {
            return;
        }
        setTimeout(() => end(surface, win.closed ? "closed" : "lost"), 0);
    });
    // A window closed without pagehide (the host process died, some mobile browsers).
    surface.poll = setInterval(() => {
        if (win.closed) {
            end(surface, "closed");
        }
    }, 1000);

    surface.styleObserver = new MutationObserver(() => mirrorStyles(surface));
    surface.styleObserver.observe(document.head, { childList: true, subtree: true, characterData: true });
    surface.themeObserver = new MutationObserver(() => mirrorStyles(surface));
    surface.themeObserver.observe(document.documentElement, { attributes: true });
}

// Gives every mounted element back to its anchor on the desktop, so the renderer can remove it.
function giveBack(surface) {
    if (!surface.root) {
        return;
    }
    for (const element of [...surface.root.children]) {
        const anchor = anchors.get(element);
        if (anchor && anchor.isConnected) {
            anchor.appendChild(element);
        }
    }
}

function end(surface, reason) {
    if (surface.ending) {
        return;
    }
    surface.ending = true;
    dropCloseGuard(surface);
    surfaces.delete(surface.id);
    screens.forget(surface.id);
    clearInterval(surface.poll);
    clearInterval(surface.geometryTimer);
    surface.styleObserver?.disconnect();
    surface.themeObserver?.disconnect();
    giveBack(surface);
    try {
        window[REGISTRY_KEY]?.detach(surface.window.document);
    } catch {
        // The window is gone.
    }
    if (reason === "lost" && !surface.window.closed) {
        // The window shows something else now: it is no longer ours to keep open.
        surface.window.close();
    }
    if (reason !== "closed-by-os") {
        report(surface, reason);
    }
}

function hookUnload() {
    if (unloadHooked) {
        return;
    }
    unloadHooked = true;
    // Closing or reloading the OS closes its surfaces (ADR 0078 §2).
    window.addEventListener("pagehide", () => {
        for (const surface of [...surfaces.values()]) {
            surface.ending = true;
            dropCloseGuard(surface);
            surface.window.close();
        }
        surfaces.clear();
    });
}

export async function open(dotnet, id, title, width, height, placement) {
    // A screen's monitor is chosen before window.open: the permission prompt, if any, needs the
    // user's gesture, which opening the window uses up.
    const plan = placement ? await screens.prepare(placement) : null;
    const place = plan?.features;
    const surface = openWindow(dotnet, id, title, place
        ? `popup=yes,left=${place.left},top=${place.top},width=${place.width},height=${place.height}`
        : `popup=yes,width=${width},height=${height}`);
    if (!surface) {
        return { status: "blocked", width: 0, height: 0 };
    }
    const monitor = plan ? screens.settle(id, surface.window, plan) : null;
    await surface.relayLoaded;
    return { status: "opened", width: Math.round(surface.window.innerWidth || width), height: Math.round(surface.window.innerHeight || height), monitor };
}

// The size of a window's content area on the desktop, or null when it is not shown.
function contentSizeOf(windowId) {
    if (!windowId) {
        return null;
    }
    const host = [...document.querySelectorAll("[data-window-id]")]
        .find((element) => element.getAttribute("data-window-id") === windowId);
    const content = host?.querySelector(".window-content");
    const rect = content?.getBoundingClientRect();
    return rect && rect.width > 0 && rect.height > 0
        ? { width: Math.round(rect.width), height: Math.round(rect.height) }
        : null;
}

/**
 * Opens the window of an app window shown on the computer's desktop (ADR 0294 §3-§5): where it was
 * last time (remembered), else at the size of the app window's content (windowId), else at
 * width × height. Nothing is awaited before window.open, so the user's gesture is still there.
 */
export async function openHost(dotnet, id, title, width, height, windowId, remembered, iconUrl) {
    const size = contentSizeOf(windowId) ?? { width, height };
    const features = remembered
        ? `popup=yes,left=${remembered.left},top=${remembered.top},width=${remembered.width},height=${remembered.height}`
        : `popup=yes,width=${size.width},height=${size.height}`;
    const surface = openWindow(dotnet, id, title, features);
    if (!surface) {
        return { status: "blocked", width: 0, height: 0 };
    }
    surface.host = true;
    setIcon(id, iconUrl);
    followGeometry(surface);
    await surface.relayLoaded;
    return {
        status: "opened",
        width: Math.round(surface.window.innerWidth || size.width),
        height: Math.round(surface.window.innerHeight || size.height),
    };
}

/** Whether the browser has Document Picture-in-Picture (ADR 0294 §1). */
export function supportsPictureInPicture() {
    return typeof window.documentPictureInPicture?.requestWindow === "function";
}

/**
 * Opens the window of an app window shown always on top (ADR 0294 §1): a Document
 * Picture-in-Picture window at the size of the app window's content (windowId), else width × height.
 * The browser places it, may shrink it, and closes the tab's previous one; it has no favicon and
 * its place is not followed. requestWindow is called before anything is awaited, so the user's
 * gesture is still there.
 */
export async function openPip(dotnet, id, title, width, height, windowId) {
    if (!supportsPictureInPicture()) {
        return { status: "unavailable", width: 0, height: 0 };
    }
    const size = contentSizeOf(windowId) ?? { width, height };
    let win = null;
    try {
        win = await window.documentPictureInPicture.requestWindow({ width: size.width, height: size.height });
    } catch {
        // NotAllowedError: no user gesture, or the browser refused (an iframe, a hidden tab).
        win = null;
    }
    if (!win) {
        return { status: "blocked", width: 0, height: 0 };
    }
    const surface = adopt(dotnet, id, title, win);
    surface.host = true;
    surface.pictureInPicture = true;
    await surface.relayLoaded;
    return {
        status: "opened",
        width: Math.round(win.innerWidth || size.width),
        height: Math.round(win.innerHeight || size.height),
    };
}

function openWindow(dotnet, id, title, features) {
    let win = null;
    try {
        win = window.open("", `kazoos-${id}`, features);
    } catch {
        win = null;
    }
    return win ? adopt(dotnet, id, title, win) : null;
}

// Makes an empty same-origin window a surface: its document, its event mirror, its watchers.
function adopt(dotnet, id, title, win) {
    const surface = { id, dotnet, window: win, root: null, ending: false };
    buildDocument(surface, title);
    const registry = window[REGISTRY_KEY];
    if (registry) {
        registry.attach(win.document);
    } else {
        console.warn("[Kazo OS] Display surfaces: the event mirror is not installed; content in detached windows will not react to input.");
    }
    watch(surface);
    surfaces.set(id, surface);
    hookUnload();
    return surface;
}

// The browser has no "window moved" event: the place of a host window is read every second and
// reported when it changed, for screens.config (ADR 0294 §5).
function followGeometry(surface) {
    let last = null;
    const read = () => {
        const win = surface.window;
        if (win.closed) {
            return;
        }
        let geometry;
        try {
            geometry = [Math.round(win.screenX), Math.round(win.screenY), Math.round(win.innerWidth), Math.round(win.innerHeight)];
        } catch {
            return;
        }
        if (!last || geometry.some((value, index) => value !== last[index])) {
            last = geometry;
            surface.dotnet.invokeMethodAsync("OnSurfaceGeometry", surface.id, ...geometry).catch(() => { });
        }
    };
    surface.geometryTimer = setInterval(read, GEOMETRY_POLL_MS);
}

/**
 * Sets the favicon of a surface's document (ADR 0294 §4): the app's icon, or the desktop's own
 * favicon when there is none or the browser cannot load it.
 */
export function setIcon(id, url) {
    const surface = surfaces.get(id);
    if (!surface) {
        return;
    }
    const doc = surface.window.document;
    doc.head.querySelectorAll("link[data-kazoos-icon]").forEach((node) => node.remove());
    const fallback = document.querySelector("link[rel~='icon']")?.href ?? null;
    const add = (href) => {
        if (!href) {
            return null;
        }
        const link = doc.createElement("link");
        link.rel = "icon";
        link.href = href;
        link.setAttribute("data-kazoos-icon", "");
        doc.head.appendChild(link);
        return link;
    };
    if (!url) {
        add(fallback);
        return;
    }
    const href = new URL(url, document.baseURI).href;
    const link = add(href);
    // A format the browser cannot draw keeps the OS favicon instead of none.
    const probe = new Image();
    probe.addEventListener("error", () => {
        if (link.isConnected) {
            link.remove();
            add(fallback);
        }
    });
    probe.src = href;
}

// The content leaves the desktop's ancestors (a theme scope, a window's colours): it keeps their
// inherited look by copying the computed custom properties and text style onto the surface root.
function inheritLook(surface, anchor) {
    if (!(anchor instanceof Element)) {
        return;
    }
    const computed = getComputedStyle(anchor);
    for (let index = 0; index < computed.length; index++) {
        const name = computed[index];
        if (name.startsWith("--")) {
            surface.root.style.setProperty(name, computed.getPropertyValue(name));
        }
    }
    for (const name of ["color", "font-family", "font-size", "line-height"]) {
        surface.root.style.setProperty(name, computed.getPropertyValue(name));
    }
}

export function mount(id, element) {
    const surface = surfaces.get(id);
    if (!surface || !element) {
        return;
    }
    if (!anchors.has(element)) {
        anchors.set(element, element.parentNode);
    }
    inheritLook(surface, anchors.get(element));
    surface.root.appendChild(element);
}

export function unmount(id, element) {
    if (!element) {
        return;
    }
    const anchor = anchors.get(element);
    if (anchor && anchor.isConnected && element.parentNode !== anchor) {
        anchor.appendChild(element);
    }
    anchors.delete(element);
}

export function setTitle(id, title) {
    const surface = surfaces.get(id);
    if (surface) {
        surface.window.document.title = title;
    }
}

/**
 * Asks the browser to confirm before the user closes a surface's window (ADR 0295 §5): the window
 * of an app that restarts to change screen loses what it did not save. The OS closing it never
 * asks: end() takes the guard away first.
 */
export function setCloseGuard(id, on) {
    const surface = surfaces.get(id);
    if (!surface) {
        return;
    }
    dropCloseGuard(surface);
    if (on) {
        surface.closeGuard = (event) => {
            event.preventDefault();
            event.returnValue = "";
        };
        surface.window.addEventListener("beforeunload", surface.closeGuard);
    }
}

function dropCloseGuard(surface) {
    if (!surface.closeGuard) {
        return;
    }
    try {
        surface.window.removeEventListener("beforeunload", surface.closeGuard);
    } catch {
        // The window is gone.
    }
    surface.closeGuard = null;
}

export function focus(id) {
    surfaces.get(id)?.window.focus();
}

export function close(id) {
    const surface = surfaces.get(id);
    if (!surface) {
        return;
    }
    end(surface, "closed-by-os");
    surface.window.close();
}

#!/usr/bin/env bash
# publish-trimmed.sh — trimmed Release publish of the Ecosystem host and its E2E test (ADR 0106 §5,
# ADR 0113).
#
# One command, run from anywhere:
#
#   wasm2/KazoOs/build/publish-trimmed.sh [--skip-build] [--compare]
#
# It publishes OS/Kazo.Os.Ecosystem in Release (PublishTrimmed=true, TrimMode=partial, every
# Kazo OS assembly kept whole), prints the size of the published .wasm files, serves the output
# with a static file server and runs Tests/Kazo.Os.TrimmedPublish.E2E.Tests against it: sign-in,
# every window app of the Start menu, a pipeline in the worker pool, the Intranet and the sample
# Blazor site in the Browser, a reload with no network once the service worker has cached the
# release, a test package installed by kazopkg whose wwwroot/ files and worker scripts load, then
# installed and launched by a direct link ?autolaunch=<appId> (ADR 0258), a Craft app window
# built on the Kazo.Os.AppSdk.Craft module (ADR 0259), and the WebDAV sample drive provider
# installed by kazopkg as a feature, whose drive type mount then knows, then connected by its form
# against a test WebDAV server answered by Playwright, read and written (ADR 0282, ADR 0284), and an
# app window shown on the computer's desktop then always on top (ADR 0294).
# Exit code 0 only when the publish and every test (EXPECTED_TESTS) passed.
#
#   --skip-build      reuse the existing publish and test build
#   --compare         also publish untrimmed (-p:PublishTrimmed=false) and print both sizes
#   --no-cloud-drives publish without the shipped cloud drive connectors (ADR 0282 §5:
#                     -p:KazoOsDropboxDrives=false -p:KazoOsOneDriveDrives=false -p:KazoOsS3Drives=false)
#                     and run the same tests on that OS
#
# Every publish checks Kazo.Os.Platform.CloudDrives: present in _framework by default, absent with
# --no-cloud-drives.
#
# The direct link tests serve the official catalog locally, with the test package signed by a P-256
# key created for the run (openssl): the publish trusts its public half for catalog:official, next to
# the real key (-p:KazoOsAppSigningKeys, ADR 0214 §2). The key stays in the output folder, never in git.
#
# The service worker is only registered off localhost and 127.0.0.1 (index.html), so the offline
# test uses a second server on 127.0.0.2 (a loopback address Chromium treats as secure). Where that
# address cannot be bound, the offline test reports as skipped and the run says so.
#
# Output goes to wasm2/KazoOs/artifacts/publish-trimmed/ (ignored by git). Prerequisites: .NET SDK
# 10, python3, curl, and a Chromium Playwright can launch (in a cloud container,
# /opt/pw-browsers/chromium is used automatically — see doc/en/wasm/dev/building-and-testing.md).

set -uo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
OUT="$ROOT/artifacts/publish-trimmed"
LOGS="$OUT/logs"
HOST_PROJECT="$ROOT/OS/Kazo.Os.Ecosystem/Kazo.Os.Ecosystem.csproj"
TEST_PROJECT="$ROOT/Tests/Kazo.Os.TrimmedPublish.E2E.Tests/Kazo.Os.TrimmedPublish.E2E.Tests.csproj"
CATALOG="$ROOT/OS/Kazo.Os.Ecosystem/obj/Release/net10.0/BuiltInApplications.json"
# ADR 0206: the test package kazopkg installs (Tests/fixtures/installed-app), packed by KazoOsPack.
PACKAGE_PROJECT="$ROOT/Tests/fixtures/installed-app/Kazo.Os.Fixtures.InstalledAssets/Kazo.Os.Fixtures.InstalledAssets.csproj"
PACKAGES="$OUT/kazoos-packages"
# ADR 0258: the run's signing key of the test catalog (private PEM, public base64 SubjectPublicKeyInfo).
SIGNING_KEY="$OUT/test-catalog-signing/key.pem"
SIGNING_PUBLIC="$OUT/test-catalog-signing/public.txt"
# ADR 0259: the Craft test package (Tests/fixtures/craft-app), a window on the OS module Kazo.Os.AppSdk.Craft.
CRAFT_PACKAGE_PROJECT="$ROOT/Tests/fixtures/craft-app/Kazo.Os.Fixtures.CraftApp/Kazo.Os.Fixtures.CraftApp.csproj"
CRAFT_PACKAGES="$OUT/kazoos-packages-craft"
# ADR 0282: the WebDAV sample drive provider (Apps/Samples), a feature kazopkg installs for the machine.
DRIVE_PACKAGE_PROJECT="$ROOT/Apps/Samples/Kazo.Os.Samples.WebDavDrive/Kazo.Os.Samples.WebDavDrive.csproj"
DRIVE_PACKAGES="$OUT/kazoos-packages-drive"

SKIP_BUILD=0
COMPARE=0
CLOUD_DRIVES_ARGS=()
while [[ $# -gt 0 ]]; do
    case "$1" in
        --skip-build) SKIP_BUILD=1 ;;
        --compare) COMPARE=1 ;;
        --no-cloud-drives) CLOUD_DRIVES_ARGS=(-p:KazoOsDropboxDrives=false -p:KazoOsOneDriveDrives=false -p:KazoOsS3Drives=false) ;;
        -h|--help) sed -n '2,28p' "${BASH_SOURCE[0]}" | sed 's/^# \{0,1\}//'; exit 0 ;;
        *) echo "unknown option: $1 (see --help)" >&2; exit 2 ;;
    esac
    shift
done

if [[ -d "$HOME/.dotnet" && ":$PATH:" != *":$HOME/.dotnet:"* ]]; then
    export PATH="$HOME/.dotnet:$PATH"
fi
for tool in dotnet python3 curl setsid openssl; do
    command -v "$tool" >/dev/null || { echo "publish-trimmed: '$tool' not found on PATH" >&2; exit 2; }
done

# Known container workarounds (doc/en/wasm/dev/building-and-testing.md): NuGet audit advisories on build-only
# packages, and the Windows-style local feed path of the windowing sample host.
export NuGetAudit=false
export MSBUILDDISABLENODEREUSE=1
mkdir -p "$ROOT/artifacts/local-nupkg" "$ROOT/Samples/Kazo.Os.Windowing.SampleHost/..\\..\\artifacts\\local-nupkg"
mkdir -p "$LOGS"

log() { echo "[publish-trimmed] $*"; }

SERVER_PIDS=()
stop_servers() {
    for pid in "${SERVER_PIDS[@]}"; do
        kill -TERM -- "-$pid" 2>/dev/null
        wait "$pid" 2>/dev/null
    done
    SERVER_PIDS=()
}
trap stop_servers EXIT
trap 'stop_servers; exit 130' INT TERM

free_port() {
    python3 -c 'import socket,sys; s=socket.socket(); s.bind((sys.argv[1],0)); print(s.getsockname()[1]); s.close()' "${1:-127.0.0.1}"
}

# The SDK converts each assembly to WebCIL incrementally, by timestamp: a publish that follows one
# with the other PublishTrimmed value can reuse the other's converted files (an untrimmed publish
# then ships trimmed assemblies). Each publish here starts from a clean link/convert state.
HOST_OBJ="$ROOT/OS/Kazo.Os.Ecosystem/obj/Release/net10.0"
clean_link_state() { rm -rf "$HOST_OBJ/linked" "$HOST_OBJ/webcil" "$HOST_OBJ/tmp-webcil"; }

# wasm_size DIR — total bytes of the published .wasm files (satellite assemblies included), and of
# their Brotli copies.
wasm_size() {
    python3 - "$1/wwwroot/_framework" <<'PY'
import os, sys
files = [os.path.join(d, n) for d, _, names in os.walk(sys.argv[1]) for n in names]
raw = sum(os.path.getsize(f) for f in files if f.endswith(".wasm"))
br = sum(os.path.getsize(f) for f in files if f.endswith(".wasm.br"))
count = sum(1 for f in files if f.endswith(".wasm"))
print(f"{count} .wasm files, {raw / 1048576:.1f} MiB, {br / 1048576:.1f} MiB Brotli")
PY
}

# Static file server for a published wwwroot, with the MIME types Blazor WebAssembly needs.
STATIC_SERVER="$OUT/static_server.py"
cat >"$STATIC_SERVER" <<'PY'
import functools, http.server, sys
root, port, address = sys.argv[1], int(sys.argv[2]), sys.argv[3]
class Handler(http.server.SimpleHTTPRequestHandler):
    extensions_map = {**http.server.SimpleHTTPRequestHandler.extensions_map,
                      ".wasm": "application/wasm", ".js": "text/javascript", ".mjs": "text/javascript",
                      ".json": "application/json", ".webmanifest": "application/manifest+json",
                      ".dat": "application/octet-stream", ".blat": "application/octet-stream"}
    def end_headers(self):
        self.send_header("Cache-Control", "no-store")
        super().end_headers()
    def log_message(self, fmt, *args):
        sys.stderr.write("%s\n" % (fmt % args))
http.server.ThreadingHTTPServer((address, port), functools.partial(Handler, directory=root)).serve_forever()
PY

# serve ADDRESS PORT LOGFILE — starts the static server and waits until it answers.
serve() {
    local address="$1" port="$2" logfile="$3"
    setsid python3 "$STATIC_SERVER" "$OUT/publish/wwwroot" "$port" "$address" >"$logfile" 2>&1 &
    SERVER_PIDS+=($!)
    for _ in $(seq 1 30); do
        [[ "$(curl -s -o /dev/null -w '%{http_code}' "http://$address:$port/")" == "200" ]] && return 0
        sleep 0.5
    done
    return 1
}

cd "$ROOT" || exit 2

# --------------------------------------------------------------------------------------------------
# 1. Publish and build the test
# --------------------------------------------------------------------------------------------------
if [[ $SKIP_BUILD -eq 0 ]]; then
    log "creating the signing key of the test catalog (ADR 0258)"
    rm -rf "$(dirname "$SIGNING_KEY")"
    mkdir -p "$(dirname "$SIGNING_KEY")"
    if ! openssl ecparam -name prime256v1 -genkey -noout 2>/dev/null | openssl pkcs8 -topk8 -nocrypt -out "$SIGNING_KEY" \
        || ! openssl ec -in "$SIGNING_KEY" -pubout -outform DER 2>/dev/null | base64 -w0 >"$SIGNING_PUBLIC"; then
        log "RESULT: FAIL (signing key of the test catalog)"
        exit 1
    fi
    if [[ $COMPARE -eq 1 ]]; then
        log "publishing OS/Kazo.Os.Ecosystem (Release, untrimmed) for comparison"
        rm -rf "$OUT/publish-untrimmed"
        clean_link_state
        dotnet publish "$HOST_PROJECT" -c Release -p:PublishTrimmed=false -o "$OUT/publish-untrimmed" \
            >"$LOGS/publish-untrimmed.log" 2>&1 || { log "untrimmed publish failed (log: ${LOGS#"$ROOT/"}/publish-untrimmed.log)"; exit 1; }
    fi
    log "publishing OS/Kazo.Os.Ecosystem (Release, trimmed)"
    rm -rf "$OUT/publish"
    clean_link_state
    if ! dotnet publish "$HOST_PROJECT" -c Release -o "$OUT/publish" "${CLOUD_DRIVES_ARGS[@]}" \
        "-p:KazoOsAppSigningKeys=catalog:official=$(cat "$SIGNING_PUBLIC")" >"$LOGS/publish.log" 2>&1; then
        grep -E ' error |error [A-Z]+[0-9]+' "$LOGS/publish.log" | sort -u | head -20 | sed 's/^/    /'
        log "RESULT: FAIL (publish, log: ${LOGS#"$ROOT/"}/publish.log)"
        exit 1
    fi
    # ILLink warnings are errors (TreatWarningsAsErrors); none may be left as a warning either.
    if grep -qE 'warning IL[0-9]+' "$LOGS/publish.log"; then
        grep -E 'warning IL[0-9]+' "$LOGS/publish.log" | sort -u | head -20 | sed 's/^/    /'
        log "RESULT: FAIL (trim warnings in the publish)"
        exit 1
    fi
    # ADR 0282 §5: the connectors' assembly ships exactly when one connector is kept.
    cloud_drives_published=0
    compgen -G "$OUT/publish/wwwroot/_framework/Kazo.Os.Platform.CloudDrives*.wasm" >/dev/null && cloud_drives_published=1
    if [[ ${#CLOUD_DRIVES_ARGS[@]} -gt 0 && $cloud_drives_published -eq 1 ]]; then
        log "RESULT: FAIL (Kazo.Os.Platform.CloudDrives is published although the three connectors are off)"
        exit 1
    elif [[ ${#CLOUD_DRIVES_ARGS[@]} -eq 0 && $cloud_drives_published -eq 0 ]]; then
        log "RESULT: FAIL (Kazo.Os.Platform.CloudDrives is missing from the publish)"
        exit 1
    fi
    log "cloud drive connectors: $([[ $cloud_drives_published -eq 1 ]] && echo "published" || echo "left out (--no-cloud-drives)")"
    log "packing the test package of installed apps (ADR 0206)"
    rm -rf "$PACKAGES"
    if ! dotnet build "$PACKAGE_PROJECT" -c Release -t:KazoOsPack -p:KazoOsApiCheck=true -p:KazoOsPackageOutput="$PACKAGES" >"$LOGS/pack.log" 2>&1; then
        grep -E ' error ' "$LOGS/pack.log" | sort -u | head -20 | sed 's/^/    /'
        log "RESULT: FAIL (test package)"
        exit 1
    fi
    log "packing the Craft test package (ADR 0259)"
    rm -rf "$CRAFT_PACKAGES"
    if ! dotnet build "$CRAFT_PACKAGE_PROJECT" -c Release -t:KazoOsPack -p:KazoOsApiCheck=true -p:KazoOsPackageOutput="$CRAFT_PACKAGES" >"$LOGS/pack-craft.log" 2>&1; then
        grep -E ' error ' "$LOGS/pack-craft.log" | sort -u | head -20 | sed 's/^/    /'
        log "RESULT: FAIL (Craft test package)"
        exit 1
    fi
    log "packing the WebDAV sample drive provider (ADR 0282)"
    rm -rf "$DRIVE_PACKAGES"
    if ! dotnet build "$DRIVE_PACKAGE_PROJECT" -c Release -t:KazoOsPack -p:KazoOsApiCheck=true -p:KazoOsPackageOutput="$DRIVE_PACKAGES" >"$LOGS/pack-drive.log" 2>&1; then
        grep -E ' error ' "$LOGS/pack-drive.log" | sort -u | head -20 | sed 's/^/    /'
        log "RESULT: FAIL (drive provider package)"
        exit 1
    fi
    log "building the test suite"
    if ! dotnet build "$TEST_PROJECT" -c Debug >"$LOGS/build-tests.log" 2>&1; then
        grep -E ' error ' "$LOGS/build-tests.log" | sort -u | head -20 | sed 's/^/    /'
        log "RESULT: FAIL (test build)"
        exit 1
    fi
fi

[[ -s "$SIGNING_KEY" ]] || { log "no signing key in ${SIGNING_KEY#"$ROOT/"}; run without --skip-build"; exit 1; }
[[ -d "$OUT/publish/wwwroot/_framework" ]] || { log "no publish in ${OUT#"$ROOT/"}/publish; run without --skip-build"; exit 1; }
log "trimmed:   $(wasm_size "$OUT/publish")"
if [[ -d "$OUT/publish-untrimmed/wwwroot/_framework" ]]; then
    log "untrimmed: $(wasm_size "$OUT/publish-untrimmed")"
fi

# --------------------------------------------------------------------------------------------------
# 2. Serve and test
# --------------------------------------------------------------------------------------------------
PORT="$(free_port 127.0.0.1)"
serve 127.0.0.1 "$PORT" "$LOGS/server.log" || { log "RESULT: FAIL (static server did not start)"; exit 1; }
PWA_URL=""
if PWA_PORT="$(free_port 127.0.0.2 2>/dev/null)" && serve 127.0.0.2 "$PWA_PORT" "$LOGS/server-pwa.log"; then
    PWA_URL="http://127.0.0.2:$PWA_PORT"
else
    log "127.0.0.2 cannot be bound: the offline test will be skipped"
fi
log "serving on http://127.0.0.1:$PORT${PWA_URL:+ and $PWA_URL}"

KAZOOS_TRIMMED_URL="http://127.0.0.1:$PORT" \
KAZOOS_TRIMMED_PWA_URL="$PWA_URL" \
KAZOOS_TRIMMED_CATALOG="$CATALOG" \
KAZOOS_TRIMMED_ARTIFACTS="$OUT/screenshots" \
KAZOOS_TRIMMED_PACKAGES="$PACKAGES" \
KAZOOS_TRIMMED_SIGNING_KEY="$SIGNING_KEY" \
KAZOOS_TRIMMED_CRAFT_PACKAGES="$CRAFT_PACKAGES" \
KAZOOS_TRIMMED_DRIVE_PACKAGES="$DRIVE_PACKAGES" \
    dotnet test "$TEST_PROJECT" --no-build -c Debug --logger "console;verbosity=detailed" >"$LOGS/tests.log" 2>&1
code=$?
stop_servers
grep -E '^\s*\[(trimmed|chromium)\]' "$LOGS/tests.log" | sed "s/^ */    /"

# A skipped test exits 0 too: require every test to have actually run and passed. Fourteen tests: the
# boot with every app, the offline boot, the window rendered in a worker with its measurements
# (ADR 0133, TrimmedPublishTests.RemoteWindows.cs), the installed app's wwwroot/ files served on
# both addresses (ADR 0206, TrimmedPublishTests.InstalledApps.cs), an installed app's page in an
# iframe on both addresses (ADR 0243, TrimmedPublishTests.InstalledAppPages.cs), the notification bubble
# (ADR 0197, TrimmedPublishTests.Toasts.cs), and the unread notifications dot next to the clock
# (ADR 0196, TrimmedPublishTests.Notifications.cs), the direct link with no account, with an
# account, and for a missing app and a cancel (ADR 0258, TrimmedPublishTests.AppLaunchLink.cs), and
# a Craft app window on the OS module, installed by kazopkg (ADR 0259, TrimmedPublishTests.CraftApps.cs),
# and a drive provider installed by kazopkg as a feature, connected by its form, read and written
# (ADR 0282, TrimmedPublishTests.DriveProviders.cs).
EXPECTED_TESTS=17
if [[ $code -eq 0 ]] && grep -qE "^\s*Passed: +$EXPECTED_TESTS\s*$" "$LOGS/tests.log" && ! grep -qE '^\s*Skipped: +[1-9]' "$LOGS/tests.log"; then
    [[ -z "$PWA_URL" ]] && log "note: the offline test did not run (no 127.0.0.2)"
    log "RESULT: PASS"
    exit 0
fi
grep -E 'Error Message|Assert|Exception|Console errors|console:|page error' -A3 "$LOGS/tests.log" | head -30 | sed "s/^ */    /"
log "RESULT: FAIL (log: ${LOGS#"$ROOT/"}/tests.log, screenshots in ${OUT#"$ROOT/"}/screenshots)"
exit 1

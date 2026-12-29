#!/bin/sh
# Installs SF Ship Export for the current user only (no sudo): the program in ~/.local/bin, its menu
# entry in ~/.local/share/applications, its icons in ~/.local/share/icons/hicolor, and the page that Help, Read Me opens in
# ~/.local/share/sf-ship-export (AppPaths.ReadMe looks there), with the program's documents. Run it from the unpacked folder:
#   ./install.sh              install (or update)
#   ./install.sh --uninstall  remove what it installed (settings, logs and cache are kept)
# Adapted from BejView's install.sh. APP_ID must match the .desktop file name and the app's Wayland app_id.
APP_ID=sf-ship-export
APP_NAME="SF Ship Export"
BINARY=sf-ship-export
DOCS="README.html AGENTS.md CHANGELOG.md DEVELOPMENT.md PRIVACY.md SECURITY.md LICENSE NOTICE"
DOC_FOLDERS="licenses vendor"   # the texts that NOTICE names

set -eu
HERE=$(cd "$(dirname "$0")" && pwd)
BIN_DIR="${XDG_BIN_HOME:-$HOME/.local/bin}"
DATA_DIR="${XDG_DATA_HOME:-$HOME/.local/share}"
APPS_DIR="$DATA_DIR/applications"
ICONS_DIR="$DATA_DIR/icons/hicolor"
PAGE_DIR="$DATA_DIR/$APP_ID"

refresh() {
    # Each is optional: whichever the desktop has picks up the change at once; otherwise it shows after a re-login.
    command -v update-desktop-database >/dev/null 2>&1 && update-desktop-database -q "$APPS_DIR" 2>/dev/null || true
    command -v gtk-update-icon-cache >/dev/null 2>&1 && gtk-update-icon-cache -q -t "$ICONS_DIR" 2>/dev/null || true
    command -v kbuildsycoca6 >/dev/null 2>&1 && kbuildsycoca6 --noincremental >/dev/null 2>&1 || true
    command -v kbuildsycoca5 >/dev/null 2>&1 && kbuildsycoca5 --noincremental >/dev/null 2>&1 || true
}

if [ "${1:-}" = "--uninstall" ]; then
    rm -f "$BIN_DIR/$BINARY" "$APPS_DIR/$APP_ID.desktop"
    rm -f "$ICONS_DIR"/*/apps/"$APP_ID.png"
    for d in $DOCS; do rm -f "$PAGE_DIR/$d"; done
    for d in $DOC_FOLDERS; do rm -rf "${PAGE_DIR:?}/$d"; done
    rmdir "$PAGE_DIR" 2>/dev/null || true
    refresh
    echo "$APP_NAME removed. Its settings, logs and cache are kept; '$BINARY paths' showed where they are"
    echo "(usually ~/.config/$APP_ID and ~/.cache/$APP_ID)."
    exit 0
fi
if [ $# -gt 0 ]; then
    echo "usage: ./install.sh [--uninstall]" >&2
    exit 2
fi

for f in "$BINARY" "$APP_ID.desktop" $DOCS $DOC_FOLDERS; do
    if [ ! -e "$HERE/$f" ]; then
        echo "install.sh: $f is missing next to install.sh ($HERE). Unpack the whole archive and run it from there." >&2
        exit 3
    fi
done

mkdir -p "$BIN_DIR" "$APPS_DIR" "$PAGE_DIR"
install -m 755 "$HERE/$BINARY" "$BIN_DIR/$BINARY"
for d in $DOCS; do install -m 644 "$HERE/$d" "$PAGE_DIR/$d"; done
for d in $DOC_FOLDERS; do cp -R "$HERE/$d" "$PAGE_DIR/"; done
# The menu entry runs the program by its full path, so it works even when ~/.local/bin isn't on PATH.
sed "s|^Exec=$BINARY|Exec=\"$BIN_DIR/$BINARY\"|" "$HERE/$APP_ID.desktop" > "$APPS_DIR/$APP_ID.desktop"
chmod 644 "$APPS_DIR/$APP_ID.desktop"
(cd "$HERE/icons/hicolor" && ls -d */apps) | while read -r folder; do
    mkdir -p "$ICONS_DIR/$folder"
    install -m 644 "$HERE/icons/hicolor/$folder/$APP_ID.png" "$ICONS_DIR/$folder/$APP_ID.png"
done
refresh

echo "$APP_NAME installed:"
echo "  program:    $BIN_DIR/$BINARY"
echo "  menu entry: $APPS_DIR/$APP_ID.desktop"
echo "  icons:      $ICONS_DIR"
echo "  Read Me:    $PAGE_DIR/README.html"
case ":$PATH:" in
    *":$BIN_DIR:"*) echo "Run it from the app menu or type: $BINARY" ;;
    *) echo "Run it from the app menu. To type '$BINARY' in a terminal, add $BIN_DIR to PATH (most desktops do once it exists: log out and in)." ;;
esac
echo "To remove it again: ./install.sh --uninstall (from this folder)"

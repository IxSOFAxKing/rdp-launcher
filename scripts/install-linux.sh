#!/usr/bin/env bash
# Installs or updates RDP Launcher for the current user on Linux (made for CachyOS / Arch + KDE Plasma).
#
#   curl -fsSL https://github.com/IxSOFAxKing/rdp-launcher/releases/latest/download/install-linux.sh | bash
#   or: bash install-linux.sh
#
# Puts the program in ~/.local/bin/rdp-launcher, adds it to the app menu, and checks that
# FreeRDP 3, the keyring tool and KDE's screen tool are installed.
set -euo pipefail

REPO="IxSOFAxKing/rdp-launcher"
ASSET="rdp-launcher-linux-x64"
BIN_DIR="$HOME/.local/bin"
TARGET="$BIN_DIR/rdp-launcher"

mkdir -p "$BIN_DIR"
script_dir="$(cd "$(dirname "${BASH_SOURCE[0]:-$0}")" 2>/dev/null && pwd || echo .)"

if [[ -f "$script_dir/$ASSET" ]]; then
    echo "Using $script_dir/$ASSET"
    cp "$script_dir/$ASSET" "$TARGET.new"
else
    url="https://github.com/$REPO/releases/latest/download/$ASSET"
    echo "Downloading $url"
    curl -fL --progress-bar -o "$TARGET.new" "$url"
fi
chmod 755 "$TARGET.new"
mv -f "$TARGET.new" "$TARGET"
echo "Installed $("$TARGET" --version 2>/dev/null || echo '') to $TARGET"

"$TARGET" --install-desktop || true

# Dependencies
missing=()
command -v sdl-freerdp3 >/dev/null 2>&1 || command -v xfreerdp3 >/dev/null 2>&1 || missing+=("freerdp")
command -v secret-tool >/dev/null 2>&1 || missing+=("libsecret")
command -v notify-send >/dev/null 2>&1 || missing+=("libnotify")
command -v kscreen-doctor >/dev/null 2>&1 || missing+=("libkscreen")

if ((${#missing[@]})); then
    echo
    echo "RDP Launcher needs: ${missing[*]}"
    if command -v pacman >/dev/null 2>&1; then
        read -r -p "Install them now with 'sudo pacman -S --needed ${missing[*]}'? [Y/n] " answer </dev/tty || answer="n"
        if [[ -z "$answer" || "$answer" =~ ^[Yy] ]]; then
            sudo pacman -S --needed "${missing[@]}"
        else
            echo "Install them later with: sudo pacman -S --needed ${missing[*]}"
        fi
    else
        echo "Install them with your package manager (FreeRDP 3, libsecret/secret-tool, libnotify, kscreen)."
    fi
fi

case ":$PATH:" in
    *":$BIN_DIR:"*) ;;
    *) echo; echo "Note: $BIN_DIR isn't on your PATH. The app menu entry works anyway; for the command line add it to PATH." ;;
esac

echo
echo "Done. Open 'RDP Launcher' from your app menu, or run: rdp-launcher"

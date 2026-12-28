#!/usr/bin/env bash
# Builds the ApexRush installers into artifacts/:
#   ApexRush-<version>-linux-amd64.deb     (Debian, Ubuntu, Mint, ...)
#   ApexRush-<version>-win-x64-setup.exe   (Windows 10/11, x64)
# Both bundle the .NET runtime, so nothing else needs to be installed
# (on Linux, the X11 and font libraries come from the system packages listed in Depends).
#
# Requirements: .NET SDK, dpkg-deb (Linux package), Docker (Windows installer, runs Inno Setup).
# Usage: packaging/build-installers.sh [linux|windows]...   (default: both)
set -euo pipefail

repo="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
project="$repo/ApexRush.csproj"
artifacts="$repo/artifacts"
version="$(dotnet msbuild "$project" -getProperty:Version)"
targets=("${@:-linux windows}")
targets=(${targets[*]})

publish() {
    local rid="$1" out="$artifacts/publish/$1"
    echo "==> Publishing $rid"
    rm -rf "$out"
    dotnet publish "$project" -c Release -r "$rid" --self-contained -o "$out" \
        -p:PublishSingleFile=true -p:DebugType=None -p:DebugSymbols=false
}

build_linux() {
    publish linux-x64
    echo "==> Building .deb"
    local root="$artifacts/deb/apexrush"
    rm -rf "$root"
    mkdir -p "$root/DEBIAN" "$root/opt" "$root/usr/bin" "$root/usr/share/applications"

    cp -r "$artifacts/publish/linux-x64" "$root/opt/apexrush"
    ln -s /opt/apexrush/ApexRush "$root/usr/bin/apexrush"
    install -m 644 "$repo/packaging/linux/apexrush.desktop" "$root/usr/share/applications/"
    for icon in "$repo"/packaging/linux/icons/*.png; do
        local size; size="$(basename "$icon" .png)"
        install -D -m 644 "$icon" "$root/usr/share/icons/hicolor/${size}x${size}/apps/apexrush.png"
    done

    cat > "$root/DEBIAN/control" <<CONTROL
Package: apexrush
Version: $version
Architecture: amd64
Maintainer: Felipe <felipejunges@yahoo.com.br>
Section: games
Priority: optional
Installed-Size: $(du -sk "$root" | cut -f1)
Depends: libc6, libgcc-s1, libstdc++6, libx11-6, libxext6, libxrandr2, libxi6, libxcursor1, libice6, libsm6, libfontconfig1, libgl1, libicu78 | libicu76 | libicu74 | libicu72 | libicu70
Recommends: libflite1 | libespeak-ng1
Description: Top-down racing game with Formula 1 style rules
 Race against computer drivers on 17 tracks, with qualifying, pit stops,
 tyres, fuel, changing weather, a safety car and an engineer on the radio.
CONTROL
    # Refresh the menu icon cache when available.
    cat > "$root/DEBIAN/postinst" <<'POSTINST'
#!/bin/sh
set -e
command -v gtk-update-icon-cache >/dev/null && gtk-update-icon-cache -q /usr/share/icons/hicolor || true
POSTINST
    chmod 755 "$root/DEBIAN/postinst"
    # Installed files must not be group/world writable, whatever the local umask.
    chmod -R u+rwX,go+rX,go-w "$root"

    dpkg-deb --root-owner-group --build "$root" "$artifacts/ApexRush-$version-linux-amd64.deb"
}

build_windows() {
    publish win-x64
    echo "==> Building Windows installer (Inno Setup in Docker)"
    docker run --rm -v "$repo:/work" -w /work/packaging/windows amake/innosetup \
        "/DAppVersion=$version" ApexRush.iss
}

mkdir -p "$artifacts"
for target in "${targets[@]}"; do
    case "$target" in
        linux) build_linux ;;
        windows) build_windows ;;
        *) echo "Unknown target: $target (expected linux or windows)" >&2; exit 1 ;;
    esac
done

echo "==> Done:"
ls -lh "$artifacts"/*.deb "$artifacts"/*.exe 2>/dev/null || true

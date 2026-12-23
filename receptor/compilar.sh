#!/usr/bin/env bash
# Compila o receptor AirPlay (UxPlay + tato.patch) e junta as DLLs em ./receptor/pronto.
# Rode no terminal "MSYS2 UCRT64", na pasta do projeto:  bash receptor/compilar.sh
set -euo pipefail
aqui=$(cd "$(dirname "$0")" && pwd); fonte=${UXPLAY:-$HOME/UxPlay-tato}; commit=026f9ba0a59d41002958e32f594c50d4be12c687; p=mingw-w64-ucrt-x86_64
if [ -z "${UXPLAY:-}" ]; then
  pacman -S --needed --noconfirm git $p-{gcc,cmake,ninja,libplist,openssl,gstreamer,gst-plugins-base,gst-plugins-good,gst-plugins-bad}
  [ -d "$fonte" ] || git clone https://github.com/FDH2/UxPlay "$fonte"
  git -C "$fonte" checkout -f "$commit"; git -C "$fonte" apply "$aqui/tato.patch"
fi
# o prefix-map tira do executavel o caminho da pasta de quem compilou
mapa="-ffile-prefix-map=$(cygpath -m "$fonte")=UxPlay"
cmake -G Ninja -S "$fonte" -B "$fonte/build-tato" -DCMAKE_C_FLAGS="$mapa" -DCMAKE_CXX_FLAGS="$mapa" >/dev/null; ninja -C "$fonte/build-tato"
out=$aqui/pronto; rm -rf "$out"; mkdir -p "$out/plugins" "$out/licencas"
cp "$fonte/build-tato/uxplay.exe" /ucrt64/bin/gst-launch-1.0.exe "$out/"
for g in coreelements app playback autodetect typefindfunctions videoparsersbad videoconvertscale videotestsrc d3d11; do cp "/ucrt64/lib/gstreamer-1.0/libgst$g.dll" "$out/plugins/"; done
# ldd ja lista as dependencias das dependencias
ldd "$out"/*.exe "$out"/plugins/*.dll | awk '$3 ~ /^\/ucrt64\/bin\//{print $3}' | sort -u | while read -r d; do cp "$d" "$out/"; done
cp "$fonte/LICENSE" "$out/licencas/UxPlay-GPL-3.0.txt"; cp "$aqui/tato.patch" "$out/licencas/UxPlay-alteracoes.patch"
echo "UxPlay $commit + UxPlay-alteracoes.patch, https://github.com/FDH2/UxPlay" > "$out/licencas/ORIGEM.txt"
for d in "$out"/*.dll "$out"/plugins/*.dll; do b=$(basename "$d"); f=/ucrt64/bin/$b; [ -f "$f" ] || f=/ucrt64/lib/gstreamer-1.0/$b; pacman -Qo "$f" | awk '{print $(NF-1), $NF}'; done | sort -u | while read -r n v; do
  echo "$n $v, https://packages.msys2.org/package/$n" >> "$out/licencas/ORIGEM.txt"
  s=${n#$p-}; [ -d "/ucrt64/share/licenses/$s" ] && cp -rL "/ucrt64/share/licenses/$s" "$out/licencas/$s" || echo "  (licenca de $s: ver a pagina do pacote)" >> "$out/licencas/ORIGEM.txt"
done
du -sh "$out"

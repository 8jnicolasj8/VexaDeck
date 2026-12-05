#!/usr/bin/env bash
# Vuelve a subir los artefactos de dist/ al release v2.0.0 del proyecto.
set -euo pipefail

REPO="8jnicolasj8/VexaDeck"
TAG="v2.0.0"
API="https://api.github.com/repos/$REPO"

cd /d/Archivos/Proyectos_personales/VexaDeck

TOKEN=$(printf 'protocol=https\nhost=github.com\n\n' | GCM_INTERACTIVE=never git credential fill | sed -n 's/^password=//p')
[ -n "$TOKEN" ] || { echo "no token"; exit 1; }
AUTH=(-H "Authorization: Bearer $TOKEN" -H "Accept: application/vnd.github+json")

RID=$(curl -sS "${AUTH[@]}" "$API/releases/tags/$TAG" | tr -d ' \n' | grep -o '"id":[0-9]*' | cut -d: -f2 | head -1)
echo "release id: $RID"

ASSETS=(
  "VexaDeck-2.0.0-portable.zip"
  "VexaDeck-Portable.zip"
  "VexaDeck-Setup-2.0.0.exe"
  "VexaDeck-Setup.exe"
  "VexaDeck-Android-2.0.0.apk"
  "VexaDeck-Android.apk"
  "SHA256SUMS.txt"
)

for name in "${ASSETS[@]}"; do
  [ -f "dist/$name" ] || { echo "falta dist/$name"; exit 1; }
done

list_assets() {
  curl -sS "${AUTH[@]}" "$API/releases/$RID/assets?per_page=100"
}

for name in "${ASSETS[@]}"; do
  id=$(list_assets | tr -d ' \n' | tr '}' '\n' | grep "\"name\":\"$name\"" | grep -o '"id":[0-9]*' | cut -d: -f2 | head -1 || true)
  if [ -n "${id:-}" ]; then
    echo "borrando $name (id $id)"
    curl -sS -o /dev/null -w "%{http_code}\n" -X DELETE "${AUTH[@]}" "$API/releases/assets/$id"
  fi
  echo "subiendo $name ($(stat -c %s "dist/$name") bytes)"
  code=$(curl -sS -o /tmp/upload-"$name".json -w "%{http_code}" \
    -X POST "${AUTH[@]}" \
    -H "Content-Type: application/octet-stream" \
    --data-binary "@dist/$name" \
    "https://uploads.github.com/repos/$REPO/releases/$RID/assets?name=$name")
  state=$(tr -d ' \n' < /tmp/upload-"$name".json | grep -o '"state":"[a-z]*"' || true)
  echo "  -> http $code $state"
  [ "$code" = "201" ] || { echo "fallo $name"; cat /tmp/upload-"$name".json; exit 1; }
done

echo "assets:"
list_assets | tr -d ' \n' | tr '}' '\n' | grep -o '"name":"[^"]*"' | sort

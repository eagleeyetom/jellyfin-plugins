#!/usr/bin/env bash
# Builds HDR Labels and packages it like a catalogue release.
# Usage: ./build.sh            -> output/ (dll, meta.json, zip)
#        ./build.sh install    -> also copy it into a local Jellyfin container (CONTAINER=jellyfin) and print the restart command
set -euo pipefail
cd "$(dirname "$0")"

PROJECT=Jellyfin.Plugin.HdrLabels/Jellyfin.Plugin.HdrLabels.csproj
NAME="HDR Labels"
CONTAINER=${CONTAINER:-jellyfin}
VERSION=$(dotnet msbuild "$PROJECT" -getProperty:Version | tr -d '[:space:]')
ABI=$(sed -n 's/^targetAbi: *//p' build.yaml)

rm -rf output Jellyfin.Plugin.HdrLabels/publish_out
dotnet publish "$PROJECT" -c Release -nologo -v quiet -o Jellyfin.Plugin.HdrLabels/publish_out
mkdir -p output
cp Jellyfin.Plugin.HdrLabels/publish_out/Jellyfin.Plugin.HdrLabels.dll output/
cp Jellyfin.Plugin.HdrLabels/HdrLabels.png output/
rm -rf Jellyfin.Plugin.HdrLabels/publish_out

cat > output/meta.json <<EOF
{
  "category": "General",
  "description": "Names every HDR format of a video in its stream title, for example \"4K HEVC · Dolby Vision 8.1 · HDR10+ · HDR10\" instead of \"4K HEVC Dolby Vision Profile 8.1 (HDR10)\". Only the title is rewritten, in the server responses, so it shows on all clients and playback is not affected.",
  "guid": "991424e1-9333-49c2-9eae-afb1a96e4287",
  "name": "$NAME",
  "overview": "Full HDR format names in video titles and a bitrate quality rating",
  "owner": "eagleeyetom",
  "targetAbi": "$ABI",
  "timestamp": "$(date -u +%Y-%m-%dT%H:%M:%SZ)",
  "version": "$VERSION",
  "status": "Active",
  "autoUpdate": false,
  "assemblies": []
}
EOF
(cd output && zip -q "hdrlabels-$VERSION.zip" Jellyfin.Plugin.HdrLabels.dll meta.json HdrLabels.png)
echo "Built output/ v$VERSION (targetAbi $ABI)"

if [ "${1:-}" = install ]; then
  docker exec "$CONTAINER" sh -c "rm -rf \"/config/plugins/${NAME}_\"*"
  DEST="/config/plugins/${NAME}_${VERSION}"
  docker exec "$CONTAINER" mkdir -p "$DEST"
  docker cp output/Jellyfin.Plugin.HdrLabels.dll "$CONTAINER:$DEST/"
  docker cp output/HdrLabels.png "$CONTAINER:$DEST/"
  # A manually installed plugin shows its icon only when meta.json points to it.
  sed "s#\"assemblies\": \[\]#\"imagePath\": \"$DEST/HdrLabels.png\",\n  \"assemblies\": []#" output/meta.json > output/meta.install.json
  docker cp output/meta.install.json "$CONTAINER:$DEST/meta.json"
  rm -f output/meta.install.json
  echo "Installed to $DEST - restart Jellyfin: docker restart $CONTAINER"
fi

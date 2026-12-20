#!/usr/bin/env bash
set -euo pipefail

tracker_root=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)
cd -- "$tracker_root"
tracker_output=${1:-"$tracker_root/dist/win-x64"}
tracker_dotnet=${DOTNET:-dotnet}
tracker_helper_tag=2024-12-16-windows11
tracker_helper_sum=8740c572a1c000e3b87ffeb1e4c397eae9af3bd4a2abdc3bcffacab4493f8ff5
tracker_license_sum=1b4e6722da7c01b1e615a313060da3c03e8b6e8a666133d27f9f0fa2fd3d10e0
tracker_archive=CodexMultiplet-win-x64.zip
tracker_stage=$(mktemp -d)
trap 'rm -rf -- "$tracker_stage"' EXIT

curl --fail --silent --show-error --location --retry 2 \
    "https://github.com/Ciantic/VirtualDesktopAccessor/releases/download/$tracker_helper_tag/VirtualDesktopAccessor.dll" \
    -o "$tracker_stage/VirtualDesktopAccessor.dll"
printf '%s  %s\n' "$tracker_helper_sum" "$tracker_stage/VirtualDesktopAccessor.dll" | sha256sum --check --status
curl --fail --silent --show-error --location --retry 2 \
    'https://raw.githubusercontent.com/Ciantic/VirtualDesktopAccessor/aac8fc6e33178ae74eaaa55c0c5d88f73c7dea8b/LICENSE.txt' \
    -o "$tracker_stage/VirtualDesktopAccessor.LICENSE.txt"
printf '%s  %s\n' "$tracker_license_sum" "$tracker_stage/VirtualDesktopAccessor.LICENSE.txt" | sha256sum --check --status

"$tracker_dotnet" publish "$tracker_root/src/CodexMultiplet.csproj" \
    --configuration Release --runtime win-x64 --self-contained true \
    --output "$tracker_stage/app" --artifacts-path "$tracker_stage/artifacts" \
    -p:DebugSymbols=false -p:DebugType=None -p:ContinuousIntegrationBuild=true \
    -p:IncludeSourceRevisionInInformationalVersion=false -p:PathMap="$tracker_root=/_/"
cp -- "$tracker_stage"/VirtualDesktopAccessor.dll "$tracker_stage"/VirtualDesktopAccessor.LICENSE.txt \
    "$tracker_root/LICENSE" "$tracker_root/README.md" "$tracker_stage/app/"
mkdir -- "$tracker_stage/app/docs"
cp -- "$tracker_root/docs/"{development.md,guide.md,jump.gif,light.png,dark.png} "$tracker_stage/app/docs/"
python3 "$tracker_root/scripts/package_release.py" "$tracker_root" "$tracker_stage" "$tracker_archive" "$tracker_output"
(
    cd -- "$tracker_stage"
    sha256sum -- "$tracker_archive" > "$tracker_archive.sha256"
)

tracker_archive_dir=$(dirname -- "$tracker_output")
cp -- "$tracker_stage/$tracker_archive" "$tracker_stage/$tracker_archive.sha256" "$tracker_archive_dir/"
(
    cd -- "$tracker_archive_dir"
    sha256sum --check -- "$tracker_archive.sha256"
)
printf 'Windows app published to %s\nArchive: %s/%s\n' "$tracker_output" "$tracker_archive_dir" "$tracker_archive"

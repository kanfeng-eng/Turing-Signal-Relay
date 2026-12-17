#!/usr/bin/env bash
# Builds only a new output directory. It does not start, deploy or migrate.
set -euo pipefail
if [[ $# != 2 ]]; then echo 'Usage: bash deploy/build-release.sh NEW_OUTPUT TRUSTED_BUILT_WEBGL_OBSERVER' >&2; exit 2; fi
root=$(cd "$(dirname "$0")/.." && pwd -P)
python3 "$root/tests/verify_webroot.py"
python3 "$root/tests/verify_worker_inputs.py"
out=$1
observer=$(realpath -- "$2")
if [[ -e "$out" || -L "$out" ]]; then echo 'Output must not exist' >&2; exit 2; fi
if [[ ! -f "$observer/observer-config.json" || ! -f "$observer/index.html" || ! -d "$observer/Build" ]]; then
  echo 'Rebuild the pinned observer source first and supply the built observer directory' >&2; exit 2
fi
if [[ -n $(find "$observer" -type l -print -quit) ]]; then echo 'Observer symlinks are prohibited' >&2; exit 2; fi
version=$(dotnet --list-runtimes | awk '$1=="Microsoft.AspNetCore.App" && $2~/^10\.0\.[0-9]+$/ {split($2,t,"."); if(t[3]>=16) print $2}')
core=$(dotnet --list-runtimes | awk '$1=="Microsoft.NETCore.App" && $2~/^10\.0\.[0-9]+$/ {split($2,t,"."); if(t[3]>=16) print $2}')
if [[ -z "$version" || -z "$core" ]]; then echo 'Patched .NET and ASP.NET Core runtimes 10.0.16+ in 10.0 series required' >&2; exit 2; fi
for pattern in '*.wasm.gz' '*.data.gz' '*.loader.js' '*.framework.js.gz'; do
  if [[ -z $(find "$observer/Build" -maxdepth 1 -type f -name "$pattern" -print -quit) ]]; then
    echo "Missing WebGL artifact matching $pattern" >&2; exit 2
  fi
done
mkdir -- "$out"
out=$(cd "$out" && pwd -P)
cd "$root"
for component in Platform Worker; do
  project="server/$component/$component.csproj"
  if [[ $component == Platform ]]; then part=platform; else part=worker; fi
  dotnet restore "$project" -r linux-x64 --locked-mode -p:NuGetAuditMode=all -warnaserror:NU1900,NU1901,NU1902,NU1903,NU1904,NU1905
  dotnet publish "$project" --no-restore -c Release -r linux-x64 --self-contained false -o "$out/$part"
done
cmp "$out/platform/Evaluation.dll" "$out/worker/Evaluation.dll"
install -d "$out/platform/wwwroot/observer" "$out/sdk"
web="$out/platform/wwwroot/observer"
for f in index.html observer-config.json observer.css observer.js; do
  [[ -f "$observer/$f" ]] || { echo "Missing $f" >&2; exit 2; }
  install -m 0644 "$observer/$f" "$web/$f"
done
install -d "$web/Build"
while IFS= read -r -d '' file; do
  install -m 0644 "$file" "$web/Build/${file##*/}"
done < <(find "$observer/Build" -maxdepth 1 -type f \( -name '*.wasm.gz' -o -name '*.data.gz' -o -name '*.loader.js' -o -name '*.framework.js.gz' \) -print0)
if [[ -d "$observer/ThirdParty" ]]; then
  install -d "$web/ThirdParty"
  while IFS= read -r -d '' file; do
    install -m 0644 "$file" "$web/ThirdParty/${file##*/}"
  done < <(find "$observer/ThirdParty" -maxdepth 1 -type f \( -name '*.md' -o -name '*.txt' -o -name '*.json' \) -print0)
fi
python3 tests/verify_webroot.py "$out/platform/wwwroot" --observer
for input in fixtures/protocol/relay-full-config.json fixtures/world/map-v1.json; do
  install -D -m 0644 "$input" "$out/$input"
done
python3 tests/verify_worker_inputs.py "$out"
cp -R sdk/cpp "$out/sdk/cpp"
(
  cd "$out"
  find . -type f ! -name SHA256SUMS -print0 | LC_ALL=C sort -z | xargs -0 sha256sum > SHA256SUMS
  sha256sum -c --quiet SHA256SUMS
)
printf 'Built %s; not deployed\n' "$out"

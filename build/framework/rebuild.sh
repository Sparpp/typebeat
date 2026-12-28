#!/usr/bin/env bash
#
# Rebuilds the osu-framework package the game restores from build/framework/packages: the upstream
# release at a tag, with every patch in build/framework/patches applied in file name order, packed
# as ppy.osu.Framework at a version ppy never publishes. See build/framework/README.md.
#
# USAGE (from anywhere; Git Bash on Windows works too)
#   build/framework/rebuild.sh          the next revision at the release the game is on now
#                                       (after adding, removing or changing a patch)
#   build/framework/rebuild.sh <tag>    move to another osu-framework release, e.g. 2026.1222.0
#
# Every run makes a NEW version, never a rebuild of an old one: NuGet caches a package by id and
# version, so a machine that restored the old bytes would never see the new ones.
#
# It writes the package, framework-package.json (what the package was built from, which
# FrameworkPackageTest holds the patches to), the ppy.osu.Framework version in
# typebeat.Game/typebeat.Game.csproj and the ppy.osu.Framework.Android version in
# typebeat.Android.props. Commit them together. Nothing is pushed or published.
#
# ENVIRONMENT
#   FRAMEWORK_REPO   where osu-framework is fetched from (default https://github.com/ppy/osu-framework)
#   DOTNET           the dotnet to run (default: the one on PATH, or C:\Program Files\dotnet\dotnet.exe
#                    when the one on PATH finds no SDK, as the Microsoft Store stub does)

set -euo pipefail
export LC_ALL=C

here=$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)
root=$(cd "$here/../.." && pwd)
manifest="$here/framework-package.json"
game_csproj="$root/typebeat.Game/typebeat.Game.csproj"
android_props="$root/typebeat.Android.props"
repo="${FRAMEWORK_REPO:-https://github.com/ppy/osu-framework}"

fail() { echo "rebuild.sh: $*" >&2; exit 1; }

# dotnet.exe is a Windows program: hand it Windows paths when running under Git Bash.
native_path() {
    if command -v cygpath > /dev/null 2>&1; then cygpath -m "$1"; else printf '%s' "$1"; fi
}

sha256() {
    if command -v sha256sum > /dev/null 2>&1; then
        sha256sum "$1" | cut -d ' ' -f 1
    else
        shasum -a 256 "$1" | cut -d ' ' -f 1
    fi
}

manifest_value() {
    [ -f "$manifest" ] || return 0
    sed -n "s/^  \"$1\": \"\\([^\"]*\\)\",\$/\\1/p" "$manifest" | tr -d '\r'
}

if [ -n "${DOTNET:-}" ]; then
    dotnet=$DOTNET
elif command -v dotnet > /dev/null 2>&1 && [ -n "$(dotnet --list-sdks 2>/dev/null)" ]; then
    dotnet=dotnet
elif [ -x "/c/Program Files/dotnet/dotnet.exe" ]; then
    dotnet="/c/Program Files/dotnet/dotnet.exe"
else
    fail "no dotnet SDK found (set DOTNET)"
fi

previous_tag=$(manifest_value upstreamTag)
previous_commit=$(manifest_value upstreamCommit)
previous_version=$(manifest_value version)
previous_package=$(manifest_value package)

tag="${1:-$previous_tag}"
[ -n "$tag" ] || fail "no framework-package.json yet, so give the osu-framework tag to build"
[[ "$tag" =~ ^([0-9]+\.[0-9]+\.)([0-9]+)$ ]] || fail "'$tag' is not an osu-framework release tag (yyyy.Mdd.r)"

# The base is the release with its last part raised by one, and the -typebeat.N suffix keeps it apart
# from anything ppy publishes even if ppy ever ships that number. N counts the builds at one release.
base="${BASH_REMATCH[1]}$((10#${BASH_REMATCH[2]} + 1))"
revision=1
if [ "$tag" = "$previous_tag" ]; then
    [[ "$previous_version" =~ -typebeat\.([0-9]+)$ ]] || fail "cannot read the revision from '$previous_version'"
    revision=$((10#${BASH_REMATCH[1]} + 1))
fi
version="$base-typebeat.$revision"
package_name="ppy.osu.Framework.$version.nupkg"
[ ! -e "$here/packages/$package_name" ] || fail "$package_name already exists; a rebuild needs a new version"

shopt -s nullglob
patches=("$here"/patches/*.patch)
shopt -u nullglob
[ ${#patches[@]} -gt 0 ] || fail "no patches in $here/patches"

work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT
src="$work/osu-framework"

echo "Fetching osu-framework $tag from $repo"
git -c core.autocrlf=false -c advice.detachedHead=false clone --quiet --depth 1 --branch "$tag" "$repo" "$src"
commit=$(git -C "$src" rev-parse HEAD)
if [ "$tag" = "$previous_tag" ] && [ -n "$previous_commit" ] && [ "$commit" != "$previous_commit" ]; then
    fail "tag $tag is now $commit but the last build used $previous_commit; check upstream before going on"
fi

patch_list="$work/patches.sha256"
: > "$patch_list"
for p in "${patches[@]}"; do
    echo "Applying $(basename "$p")"
    git -C "$src" apply "$(native_path "$p")"
    printf '%s  %s\n' "$(sha256 "$p")" "$(basename "$p")" >> "$patch_list"
done
patch_set=$(sha256 "$patch_list")

echo "Packing ppy.osu.Framework $version"
description="osu!framework $tag (${commit:0:12}) with the patches in build/framework of github.com/Sparpp/typebeat. Patch set sha256 $patch_set."
"$dotnet" pack "$(native_path "$src/osu.Framework/osu.Framework.csproj")" -c Release --nologo -v quiet \
    "-p:Version=$version" -p:GenerateDocumentationFile=true -p:ContinuousIntegrationBuild=true \
    "-p:Description=$description" -o "$(native_path "$work/out")"

built="$work/out/$package_name"
[ -f "$built" ] || fail "dotnet pack did not produce $package_name"

if [ -n "$previous_package" ] && [ -f "$here/$previous_package" ]; then
    rm -f "$here/$previous_package"
fi
mkdir -p "$here/packages"
cp "$built" "$here/packages/$package_name"

{
    printf '{\n'
    printf '  "upstreamTag": "%s",\n' "$tag"
    printf '  "upstreamCommit": "%s",\n' "$commit"
    printf '  "version": "%s",\n' "$version"
    printf '  "package": "packages/%s",\n' "$package_name"
    printf '  "packageSha256": "%s",\n' "$(sha256 "$here/packages/$package_name")"
    printf '  "patchSetSha256": "%s",\n' "$patch_set"
    printf '  "patches": {\n'
    count=0
    while read -r hash name; do
        count=$((count + 1))
        separator=','
        [ "$count" -lt "${#patches[@]}" ] || separator=''
        printf '    "%s": "%s"%s\n' "$name" "$hash" "$separator"
    done < "$patch_list"
    printf '  }\n'
    printf '}\n'
} > "$manifest"

# Only the version attribute changes, so the files keep their line endings.
sed -i.bak -E "s#(<PackageReference Include=\"ppy\.osu\.Framework\" Version=\")[^\"]*(\")#\\1$version\\2#" "$game_csproj"
sed -i.bak -E "s#(<PackageReference Include=\"ppy\.osu\.Framework\.Android\" Version=\")[^\"]*(\")#\\1$tag\\2#" "$android_props"
rm -f "$game_csproj.bak" "$android_props.bak"
grep -q "Include=\"ppy.osu.Framework\" Version=\"$version\"" "$game_csproj" || fail "could not set the version in $game_csproj"
grep -q "Include=\"ppy.osu.Framework.Android\" Version=\"$tag\"" "$android_props" || fail "could not set the version in $android_props"

echo
echo "Built packages/$package_name from osu-framework $tag ($commit)."
echo "Commit build/framework, typebeat.Game/typebeat.Game.csproj and typebeat.Android.props together."
if [ -n "$previous_tag" ] && [ "$tag" != "$previous_tag" ]; then
    echo "The release changed from $previous_tag: the web repo's browser build pins its own osu-framework (src/Typebeat.Play/upstream.json)."
fi

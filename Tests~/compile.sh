#!/bin/sh
# Compiles the package and its demo against an installed editor, the way Unity
# does (C# 9 on .NET Standard 2.1). The tests can't tell whether the real engine
# has all that the SDK uses; this can, and needs no Unity licence:
#
#   Tests~/compile.sh ~/Unity/Hub/Editor/6000.6.12f1
set -eu
data="$1/Editor/Data"
cd "$(dirname "$0")/.."

sdk="$(dotnet --list-sdks | tail -1 | sed 's/^\([^ ]*\) \[\(.*\)\]$/\2\/\1/')"
out="$(mktemp -d)"
trap 'rm -rf "$out"' EXIT
set --
for dll in "$data"/Managed/UnityEngine/UnityEngine*.dll "$data"/Managed/UnityEngine/Unity.Scripting.dll \
	"$data"/NetStandard/ref/2.1.0/netstandard.dll "$data"/NetStandard/compat/2.1.0/shims/*/*.dll; do
	if [ -f "$dll" ]; then set -- "$@" "-r:$dll"; fi
done

compile() {
	name="$1"
	shift
	dotnet "$sdk/Roslyn/bincore/csc.dll" -nologo -noconfig -nostdlib -langversion:9 -warnaserror -target:library "-out:$out/$name.dll" "$@"
}
# shellcheck disable=SC2046 # no spaces in these paths
compile SideQuest.Sdk "$@" $(find Runtime -name '*.cs')
compile SideQuest.Sdk.WebGL "$@" -define:UNITY_WEBGL $(find Runtime -name '*.cs')
compile Demo "$@" "-r:$out/SideQuest.Sdk.dll" 'Samples~/Demo/SideQuestDemo.cs'
echo "The package compiles."

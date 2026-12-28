#!/bin/sh

# Run this script to use a local copy of osu-framework rather than fetching it from nuget.
# It expects the osu-framework directory to be at the same level as the osu directory
# The game uses switches that build/framework/patches add, so apply those to the local copy first
# (git apply <game>/build/framework/patches/*.patch); see build/framework/README.md.
#
# https://github.com/ppy/osu-framework/wiki/Testing-local-framework-checkout-with-other-projects

GAME_CSPROJ="typebeat.Game/typebeat.Game.csproj"
ANDROID_PROPS="typebeat.Android.props"
IOS_PROPS="osu.iOS.props"
SLN="typebeat.sln"

dotnet remove $GAME_CSPROJ reference ppy.osu.Framework
dotnet remove $ANDROID_PROPS reference ppy.osu.Framework.Android
dotnet remove $IOS_PROPS reference ppy.osu.Framework.iOS

dotnet sln $SLN add ../osu-framework/osu.Framework/osu.Framework.csproj \
    ../osu-framework/osu.Framework.NativeLibs/osu.Framework.NativeLibs.csproj \
    ../osu-framework/osu.Framework.Android/osu.Framework.Android.csproj \
    ../osu-framework/osu.Framework.iOS/osu.Framework.iOS.csproj

dotnet add $GAME_CSPROJ reference ../osu-framework/osu.Framework/osu.Framework.csproj
dotnet add $ANDROID_PROPS reference ../osu-framework/osu.Framework.Android/osu.Framework.Android.csproj
dotnet add $IOS_PROPS reference ../osu-framework/osu.Framework.iOS/osu.Framework.iOS.csproj

# workaround for dotnet add not inserting $(MSBuildThisFileDirectory) on props files
sed -i.bak 's:"..\\osu-framework:"$(MSBuildThisFileDirectory)..\\osu-framework:g' ./typebeat.Android.props && rm typebeat.Android.props.bak
sed -i.bak 's:"..\\osu-framework:"$(MSBuildThisFileDirectory)..\\osu-framework:g' ./osu.iOS.props && rm osu.iOS.props.bak

# needed because iOS framework nupkg includes a set of properties to work around certain issues during building,
# and those get ignored when referencing framework via project, threfore we have to manually include it via props reference.
sed -i.bak '/<\/Project>/i\
  <Import Project=\"$(MSBuildThisFileDirectory)../osu-framework/osu.Framework.iOS.props\"/>\
' ./osu.iOS.props && rm osu.iOS.props.bak

tmp=$(mktemp)

jq '.solution.projects += ["../osu-framework/osu.Framework/osu.Framework.csproj", "../osu-framework/osu.Framework.NativeLibs/osu.Framework.NativeLibs.csproj"]' typebeat.Desktop.slnf > $tmp
mv -f $tmp typebeat.Desktop.slnf

jq '.solution.projects += ["../osu-framework/osu.Framework/osu.Framework.csproj", "../osu-framework/osu.Framework.NativeLibs/osu.Framework.NativeLibs.csproj", "../osu-framework/osu.Framework.Android/osu.Framework.Android.csproj"]' typebeat.Android.slnf > $tmp
mv -f $tmp typebeat.Android.slnf

jq '.solution.projects += ["../osu-framework/osu.Framework/osu.Framework.csproj", "../osu-framework/osu.Framework.NativeLibs/osu.Framework.NativeLibs.csproj", "../osu-framework/osu.Framework.iOS/osu.Framework.iOS.csproj"]' osu.iOS.slnf > $tmp
mv -f $tmp osu.iOS.slnf

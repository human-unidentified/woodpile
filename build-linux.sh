#!/usr/bin/env sh
set -e
cd "$(dirname "$0")"
dotnet publish src/Woodpile.App/Woodpile.App.csproj -c Release -r linux-x64 -o output/linux-x64 --nologo
echo "Output: $(pwd)/output/linux-x64"

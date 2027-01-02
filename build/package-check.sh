#!/bin/bash
# Packs Databento.Client and runs tests/PackageCheck against the packed file.
#
#   build/package-check.sh                         pack, then check on every installed target framework
#   build/package-check.sh --package-dir <dir>     check an already packed .nupkg in <dir> (no pack)
#   build/package-check.sh --framework net8.0      check one framework only (repeatable)
#   build/package-check.sh --write-expected        rewrite tests/PackageCheck/Data/expected.txt
#   build/package-check.sh --network net10.0       on that one framework, also call the Historical and Live
#                                                  APIs; needs DATABENTO_API_KEY and makes three small requests
#
# Works in Git Bash on Windows and in bash on Linux. Needs no API key and no network
# beyond restoring NuGet packages.

set -euo pipefail

ROOT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
CHECK_DIR="$ROOT_DIR/tests/PackageCheck"
SOURCE_DIR="$ROOT_DIR/artifacts/package-check"
PACKAGE_DIR=""
WRITE_EXPECTED=false
NETWORK_FRAMEWORK=""
FRAMEWORKS=()

while [[ $# -gt 0 ]]; do
    case $1 in
        --package-dir) PACKAGE_DIR="$2"; shift 2 ;;
        --framework) FRAMEWORKS+=("$2"); shift 2 ;;
        --write-expected) WRITE_EXPECTED=true; shift ;;
        --network) NETWORK_FRAMEWORK="$2"; shift 2 ;;
        *) echo "Unknown option: $1" >&2; exit 2 ;;
    esac
done

if [[ ! -f "$CHECK_DIR/PackageCheck.csproj" ]]; then
    echo "Cannot find tests/PackageCheck under $ROOT_DIR" >&2
    exit 2
fi

# Start from nothing: no old packed file, no cached copy, no earlier build output.
rm -rf "${SOURCE_DIR:?}" "${CHECK_DIR:?}/.packages" "${CHECK_DIR:?}/bin" "${CHECK_DIR:?}/obj"
mkdir -p "$SOURCE_DIR"

if [[ -n "$PACKAGE_DIR" ]]; then
    cp "$PACKAGE_DIR"/Databento.Client.*.nupkg "$SOURCE_DIR/"
else
    echo "== Packing Databento.Client"
    dotnet pack "$ROOT_DIR/src/Databento.Client/Databento.Client.csproj" -c Release -o "$SOURCE_DIR" --nologo -v quiet -clp:ErrorsOnly
fi

PACKAGE="$(ls "$SOURCE_DIR"/Databento.Client.*.nupkg | head -n 1)"
VERSION="$(basename "$PACKAGE" .nupkg)"
VERSION="${VERSION#Databento.Client.}"
echo "== Package: $(basename "$PACKAGE") ($(wc -c < "$PACKAGE") bytes)"

if [[ ${#FRAMEWORKS[@]} -eq 0 ]]; then
    # Every target framework whose runtime is installed on this machine.
    for major in 8 9 10 11; do
        if dotnet --list-runtimes | grep -q "^Microsoft.NETCore.App $major\."; then
            FRAMEWORKS+=("net$major.0")
        else
            echo "== Skipping net$major.0: the .NET $major runtime is not installed"
        fi
    done
fi

cd "$CHECK_DIR"
STATUS=0
for framework in "${FRAMEWORKS[@]}"; do
    echo
    echo "== $framework"
    # TargetFrameworks is narrowed to the one being checked so that an SDK older than the
    # newest target (for example the .NET 10 SDK) can still check the frameworks it supports.
    dotnet build -c Release -p:TargetFrameworks="$framework" -p:DatabentoClientVersion="$VERSION" --nologo -v quiet -clp:ErrorsOnly
    if [[ "$WRITE_EXPECTED" == true ]]; then
        dotnet "bin/Release/$framework/PackageCheck.dll" --write-expected "$CHECK_DIR/Data/expected.txt"
        exit $?
    fi
    APP_ARGS=()
    if [[ "$framework" == "$NETWORK_FRAMEWORK" ]]; then
        APP_ARGS=(--network)
    fi
    dotnet "bin/Release/$framework/PackageCheck.dll" ${APP_ARGS[@]+"${APP_ARGS[@]}"} || STATUS=1
done

echo
if [[ $STATUS -eq 0 ]]; then
    echo "Package check passed: ${FRAMEWORKS[*]}"
else
    echo "Package check FAILED" >&2
fi
exit $STATUS

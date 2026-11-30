#!/usr/bin/env bash
# Build the native library and the complete .NET solution (Linux/macOS).

set -euo pipefail

CONFIGURATION="Release"
SKIP_NATIVE=false

usage() {
    cat <<'EOF'
Usage: ./build/build-all.sh [options]

Options:
  -c, --configuration CONFIGURATION  Build configuration: Debug or Release (default: Release)
      --skip-native                  Skip the native CMake build and build only the .NET solution
  -h, --help                         Show this help
EOF
}

while (($# > 0)); do
    case "$1" in
        -c|--configuration)
            if (($# < 2)); then
                echo "Error: $1 requires Debug or Release." >&2
                usage >&2
                exit 2
            fi
            CONFIGURATION="$2"
            shift 2
            ;;
        --skip-native)
            SKIP_NATIVE=true
            shift
            ;;
        -h|--help)
            usage
            exit 0
            ;;
        *)
            echo "Error: unknown option: $1" >&2
            usage >&2
            exit 2
            ;;
    esac
done

if [[ "$CONFIGURATION" != "Debug" && "$CONFIGURATION" != "Release" ]]; then
    echo "Error: configuration must be Debug or Release, got '$CONFIGURATION'." >&2
    exit 2
fi

SCRIPT_DIR="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)"
ROOT_DIR="$(dirname -- "$SCRIPT_DIR")"

printf '%s\n' '========================================' \
    'Building databento-dotnet solution' \
    "Configuration: $CONFIGURATION" \
    '========================================'

if [[ "$SKIP_NATIVE" == false ]]; then
    printf '\n%s\n' '[1/2] Building native library...'
    "$SCRIPT_DIR/build-native.sh" --configuration "$CONFIGURATION"
else
    printf '\n%s\n' '[1/2] Skipping native build'
fi

printf '\n%s\n' '[2/2] Building .NET solution...'
(
    cd "$ROOT_DIR"
    dotnet build databento-dotnet.sln --configuration "$CONFIGURATION"
)

printf '\n%s\n' '========================================' \
    'Full solution build completed!' \
    '========================================'

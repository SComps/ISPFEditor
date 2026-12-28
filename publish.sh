#!/usr/bin/env bash
# Publishes Native AOT single-file 64-bit native executables for ISPFEditor.
# Supported 64-bit targets: linux-x64, linux-arm64 (aarch64), win-x64. No 32-bit builds.
#
# Note: PublishAot=true inherently compiles to a single standalone native binary
# (PublishSingleFile is mutually exclusive with PublishAot).
# On Linux, defaults to linux-x64 and linux-arm64.
#
# Usage:
#   ./publish.sh
#   ./publish.sh --skip-tests
#   ./publish.sh linux-x64
#   ./publish.sh linux-arm64

set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
SOLUTION="$SCRIPT_DIR/ISPFEditor.slnx"
PROJECT="$SCRIPT_DIR/src/ISPFEditor/ISPFEditor.vbproj"
OUTPUT_ROOT="$SCRIPT_DIR/artifacts"
CONFIGURATION="Release"
SKIP_TESTS=0
TARGETS=()

for arg in "$@"; do
    case "$arg" in
        --skip-tests)
            SKIP_TESTS=1
            ;;
        --debug)
            CONFIGURATION="Debug"
            ;;
        win-x64|linux-x64|linux-arm64)
            TARGETS+=("$arg")
            ;;
        *)
            echo "Unknown argument or unsupported target: $arg" >&2
            echo "Supported 64-bit targets: linux-x64, linux-arm64, win-x64" >&2
            exit 1
            ;;
    esac
done

if [ ${#TARGETS[@]} -eq 0 ]; then
    ARCH="$(uname -m)"
    if [ "$ARCH" = "aarch64" ] || [ "$ARCH" = "arm64" ]; then
        TARGETS=("linux-arm64")
    else
        TARGETS=("linux-x64" "linux-arm64")
    fi
fi

echo "=== ISPFEditor 64-bit Native AOT Single-File Publish ==="
echo "Configuration : $CONFIGURATION"
echo "Targets       : ${TARGETS[*]}"
echo "Output        : $OUTPUT_ROOT"
echo ""

if [ "$SKIP_TESTS" -eq 0 ]; then
    echo "Running unit tests..."
    dotnet test "$SOLUTION" -c "$CONFIGURATION"
    echo ""
fi

for rid in "${TARGETS[@]}"; do
    out_dir="$OUTPUT_ROOT/$rid"
    rm -rf "$out_dir"
    echo "Publishing Native AOT single-file binary for $rid..."
    dotnet publish "$PROJECT" \
        -c "$CONFIGURATION" \
        -r "$rid" \
        -p:PublishAot=true \
        -p:IlcOptimizationPreference=Size \
        -p:StripSymbols=true \
        -p:DebugType=None \
        -p:DebugSymbols=false \
        -o "$out_dir"
done

echo ""
echo "=== Native AOT Publish Summary ==="
for rid in "${TARGETS[@]}"; do
    if [[ "$rid" == win-* ]]; then
        bin="$OUTPUT_ROOT/$rid/ISPFEditor.exe"
    else
        bin="$OUTPUT_ROOT/$rid/ISPFEditor"
    fi
    if [ -f "$bin" ]; then
        size="$(du -h "$bin" | cut -f1)"
        printf "  %-12s -> %s (%s)\n" "$rid" "$bin" "$size"
    fi
done

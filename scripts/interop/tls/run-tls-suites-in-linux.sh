#!/usr/bin/env sh
# Runs the RPC-with-TLS suites inside a Linux .NET SDK container.
#
# The .NET TLS stack on macOS does not offer TLS 1.3 to SslStream, and RFC 9289 forbids earlier versions, so the
# handshake cases in RpcTlsSuites skip on macOS. This script copies the repository into a throwaway Linux container
# (OpenSSL, TLS 1.3) and runs the suites there. The container is named onfs-tls-suites-<pid> and removed afterwards;
# nothing is written back to the working tree.
#
# Usage: scripts/interop/tls/run-tls-suites-in-linux.sh [suite ...]
# Default suites: RpcTlsSuites SinglePortSuites ServerIdentitySuites
set -eu

repo_root=$(CDPATH= cd -- "$(dirname -- "$0")/../../.." && pwd)
image=${OPENNFS_TLS_TEST_IMAGE:-mcr.microsoft.com/dotnet/sdk:10.0}
name="onfs-tls-suites-$$"

if [ "$#" -eq 0 ]; then
  set -- RpcTlsSuites SinglePortSuites ServerIdentitySuites
fi

suite_args=""
for suite in "$@"; do
  suite_args="$suite_args --suite $suite"
done

cleanup() {
  docker rm --force "$name" >/dev/null 2>&1 || true
}
trap cleanup EXIT INT TERM

docker run --name "$name" \
  --volume "$repo_root:/repo:ro" \
  --env DOTNET_CLI_TELEMETRY_OPTOUT=1 \
  --env DOTNET_NOLOGO=1 \
  "$image" \
  sh -c "mkdir -p /work && cd /repo && tar --exclude='./src/*/bin' --exclude='./src/*/obj' --exclude='./.git' --exclude='./artifacts' -cf - . | tar -C /work -xf - && cd /work/src && dotnet run --project Test.Automated -c Release -f net10.0 --$suite_args"

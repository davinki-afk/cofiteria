#!/bin/sh
set -eu

if [ "$#" -ne 2 ]; then
    echo "Usage: $0 /path/to/extracted-openssl-source /path/to/output" >&2
    exit 2
fi

source_dir=$(cd "$1" && pwd)
mkdir -p "$2"
output_dir=$(cd "$2" && pwd)
build_dir=$(mktemp -d)
trap 'rm -rf "$build_dir"' EXIT
cross_prefix=${CROSS_COMPILE:-i686-w64-mingw32-}

cd "$build_dir"
perl "$source_dir/Configure" mingw shared \
    --cross-compile-prefix="$cross_prefix" \
    --prefix=/smallweb-openssl --openssldir=/smallweb-openssl/ssl \
    no-apps no-tests no-docs no-async no-engine no-dso no-module no-quic no-autoload-config \
    -D_WIN32_WINNT=0x0501 -static-libgcc \
    -Wl,--major-subsystem-version,5,--minor-subsystem-version,1 \
    -Wl,--major-os-version,5,--minor-os-version,1
make -j "${BUILD_JOBS:-4}" build_libs
for dll in libssl-3.dll libcrypto-3.dll; do
    "${cross_prefix}strip" --strip-unneeded "$dll" -o "$output_dir/$dll"
done
cp "$source_dir/LICENSE.txt" "$output_dir/OpenSSL-LICENSE.txt"

#!/usr/bin/env bash
# Digest of the files of a volume mounted at /volume (event archive, key ring): "<files> <sha256 of
# the sorted sha256sum of every file>".
set -euo pipefail

cd /volume
find . -type f -print0 | LC_ALL=C sort -z | xargs -0 -r sha256sum > /tmp/sums
echo "$(wc -l < /tmp/sums) $(sha256sum < /tmp/sums | cut -d' ' -f1)"

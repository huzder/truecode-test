#!/usr/bin/env sh
set -eu

git config submodule.recurse true
git config fetch.recurseSubmodules on-demand
git submodule update --init --recursive

echo "Submodules are configured for recursive fetch/pull/checkout/merge."

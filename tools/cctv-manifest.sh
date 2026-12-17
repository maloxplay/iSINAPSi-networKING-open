#!/usr/bin/env bash
# SPDX-License-Identifier: GPL-3.0-only
# iSINAPSi | networKING · rigenera il manifesto sha256 del database TVCC (da lanciare dopo ogni modifica di data/cctv-templates.json).
set -euo pipefail
cd "$(dirname "$0")/../data"
sha256sum cctv-templates.json > cctv-templates.json.sha256
echo OK

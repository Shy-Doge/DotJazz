#!/usr/bin/env bash
#
# install-linux-hid.sh
#
# Grants browser (WebHID) access to the keyboards and mice DotJazz supports
# on Linux by installing a udev rule that hands /dev/hidraw* nodes to the
# active desktop session.
#
# Why this is needed:
#   On Linux, /dev/hidraw* nodes are owned by root by default. Chromium's
#   WebHID implementation opens these nodes directly, so without a udev
#   rule granting broader access, navigator.hid.requestDevice() will find
#   the device but every open() call will fail with NotAllowedError.
#   This is a browser/OS-level restriction, not something a website can
#   work around from JavaScript alone.
#
# Usage:
#   curl -sSL https://raw.githubusercontent.com/Shy-Doge/DotJazz/main/DotJazz.Blazor/install-linux-hid.sh | sudo bash
#   or
#   sudo bash install-linux-hid.sh
#
set -euo pipefail

# 70-dotjazz.rules, not 99-: udev evaluates rules files in name order, and
# 73-seat-late.rules is where seat handling turns TAG+="uaccess" into the
# ACL on the node. A file that sorts after it would tag too late to matter.
RULE_FILE="/etc/udev/rules.d/70-dotjazz.rules"

if [[ "${EUID}" -ne 0 ]]; then
    echo "This script needs to write to /etc/udev/rules.d and reload udev, so it must be run with sudo."
    echo "Try: curl -sSL https://raw.githubusercontent.com/Shy-Doge/DotJazz/main/DotJazz.Blazor/install-linux-hid.sh | sudo bash"
    exit 1
fi

echo "Installing udev rule for HID access (DotJazz devices)..."

# One hidraw line per supported vendor id, mirroring UdevRules.Text():
#   320f AJAZZ AK820            0c45 AJAZZ AK980 Pro / AK35I / F75 Max
#   258a AULA F99 (wired)       3554 AULA F99 2.4G dongle / Attack Shark mice
# TAG+="uaccess" (not MODE="0666"): grants the active local login session
# rw access via a logind ACL instead of opening every matching device to
# every user and daemon on the machine. Deliberately no SUBSYSTEM=="usb"
# line: that would widen 0666 across the whole device, interfaces the
# browser never touches included, for every product of the vendor.
# Add vendor ids here as new models are confirmed.
cat > "${RULE_FILE}" << 'EOF'
# DotJazz - grants the active desktop session (WebHID) access to supported
# keyboards and mice. Installed by install-linux-hid.sh -
# https://github.com/Shy-Doge/DotJazz
SUBSYSTEM=="hidraw", ATTRS{idVendor}=="320f", TAG+="uaccess"
SUBSYSTEM=="hidraw", ATTRS{idVendor}=="0c45", TAG+="uaccess"
SUBSYSTEM=="hidraw", ATTRS{idVendor}=="258a", TAG+="uaccess"
SUBSYSTEM=="hidraw", ATTRS{idVendor}=="3554", TAG+="uaccess"
EOF

chmod 644 "${RULE_FILE}"

# Older versions of this script wrote a 99-dotjazz-ajazz-keyboards.rules with
# a broad SUBSYSTEM=="usb" 0666 line; drop it so it can't keep the old, wider
# permissions alive next to the new rule.
rm -f /etc/udev/rules.d/99-dotjazz-ajazz-keyboards.rules

echo "Rule written to ${RULE_FILE}"
echo "Reloading udev..."

udevadm control --reload-rules
udevadm trigger

echo ""
echo "Done. Please UNPLUG and REPLUG your keyboard (a rule reload alone"
echo "does not always re-apply permissions to devices already attached),"
echo "then reload the webpage and try connecting again."

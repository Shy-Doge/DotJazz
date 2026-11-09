#!/usr/bin/env bash
#
# install-linux-hid.sh
#
# Grants browser (WebHID) access to Ajazz keyboards on Linux by installing
# a udev rule that opens up the relevant /dev/hidraw* device nodes.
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
#   curl -sSL https://yourdomain.com/install-linux-hid.sh | sudo bash
#   or
#   sudo bash install-linux-hid.sh
#
set -euo pipefail

RULE_FILE="/etc/udev/rules.d/99-dotjazz-ajazz-keyboards.rules"

if [[ "${EUID}" -ne 0 ]]; then
    echo "This script needs to write to /etc/udev/rules.d and reload udev, so it must be run with sudo."
    echo "Try: curl -sSL https://yourdomain.com/install-linux-hid.sh | sudo bash"
    exit 1
fi

echo "Installing udev rule for Ajazz keyboard HID access..."

# Known Ajazz vendor ID (SONiX-based controller) and product IDs.
# idProduct entries here cover: AK980 Pro (wired), AK980 Pro (alt PID seen
# on some units), and the AK980 Pro 2.4G dongle. Add more idProduct lines
# as new models/variants are confirmed - vendor ID stays 0c45 for all of them.
cat > "${RULE_FILE}" << 'EOF'
# DotJazz - grants browser (WebHID) read-write access to Ajazz keyboards.
# Installed by install-linux-hid.sh - https://github.com/YOUR_ORG/YOUR_REPO
SUBSYSTEM=="hidraw", ATTRS{idVendor}=="0c45", ATTRS{idProduct}=="8009", MODE="0666"
SUBSYSTEM=="hidraw", ATTRS{idVendor}=="0c45", ATTRS{idProduct}=="800a", MODE="0666"
SUBSYSTEM=="hidraw", ATTRS{idVendor}=="0c45", ATTRS{idProduct}=="fefe", MODE="0666"
SUBSYSTEM=="usb",    ATTRS{idVendor}=="0c45", MODE="0666"
EOF

chmod 644 "${RULE_FILE}"

echo "Rule written to ${RULE_FILE}"
echo "Reloading udev..."

udevadm control --reload-rules
udevadm trigger

echo ""
echo "Done. Please UNPLUG and REPLUG your keyboard (a rule reload alone"
echo "does not always re-apply permissions to devices already attached),"
echo "then reload the webpage and try connecting again."

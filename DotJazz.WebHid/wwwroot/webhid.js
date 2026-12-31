// Wraps a native HIDDevice with the methods DotJazz.WebHid's C# classes call
// via IJSObjectReference. One wrapper instance is created per device and its
// JS-side object reference is handed back to .NET (Blazor keeps it alive on
// the JS side and lets C# call methods on it directly).
function wrapDevice(device, ordinal = 0) {
    // Input reports arrive as events, but ReadAsync (which has no native
    // WebHID equivalent) subscribes only AFTER the paired write completes —
    // and devices like the ControlHub mice answer within a few ms, often
    // before that interop round-trip lands. So reports that arrive with no
    // listener waiting must be QUEUED (like the kernel's hidraw queue), not
    // dropped; a single "last report" slot loses them and every transaction
    // times out even though the device answered perfectly.
    let pendingResolvers = [];
    const reportQueue = [];
    // Largest payload (report ID excluded) this device's interrupt-OUT
    // endpoint accepts. 0 = unknown; learned lazily — Chrome (checked on
    // 159) exposes no maxOutputReportSize, but a too-large sendReport fails
    // with NotAllowedError without touching the wire, so the first failed
    // write teaches us the real limit (see sendReport/probeMaxOutput).
    let maxPayload = 0;

    const onInputReport = (event) => {
        // Native HID reads include the report ID as byte 0; WebHID hands the
        // payload to event.data and the ID to event.reportId separately.
        // Re-add the ID (when the device uses one) so Core sees the same
        // buffer layout on both backends.
        const payload = new Uint8Array(event.data.buffer);
        const report = event.reportId
            ? new Uint8Array([event.reportId, ...payload])
            : payload;
        const resolvers = pendingResolvers;
        pendingResolvers = [];
        // Trace config-channel traffic (ControlHub etc.) the way feature
        // reports are traced above; pointer nodes would flood the console.
        if (window.WebHid?.logReports && event.reportId &&
            device.collections?.some(c => c.usagePage >= 0xFF00)) {
            console.log(`[webhid] input(id=${event.reportId}):`,
                Array.from(report, b => b.toString(16).padStart(2, '0')).join(' '));
        }
        if (resolvers.length) resolvers.forEach(r => r(report));
        else if (reportQueue.length < 64) reportQueue.push(report);
    };
    device.addEventListener('inputreport', onInputReport);

    return {
        describe() {
            console.log('collections:', device.collections.map(c => ({
                usagePage: c.usagePage.toString(16),
                usage: c.usage.toString(16)
            })));
            return {
                vendorId: device.vendorId,
                productId: device.productId,
                // A single HIDDevice can declare multiple top-level
                // collections in one report descriptor (e.g. a standard
                // 0x01 keyboard collection alongside a vendor-specific
                // config collection). Prefer a vendor-defined usage page
                // (0xFF00-0xFFFF) since that's what config-channel devices
                // like AjazzKeyboard actually match against — falling back
                // to the first collection only if none is vendor-defined.
                usagePage: device.collections?.find(c => c.usagePage >= 0xFF00)?.usagePage
                    ?? device.collections?.[0]?.usagePage
                    ?? 0,
                // Every collection page: the AULA 2.4G dongle declares FF04
                // AND FF02 and the protocol one (FF02) need not be first —
                // registry matching must see them all, not just "a" page.
                usagePages: (device.collections ?? []).map(c => c.usagePage),
                productName: device.productName,
                // WebHID has no device paths — synthesize one. The ordinal is
                // the device's index in the enumeration that produced it: a
                // multi-interface dongle (AK980 2.4G) exposes several nodes
                // with IDENTICAL vid/pid/name/usage metadata, and without a
                // discriminator Core cannot tell "the other interface" from
                // "myself". Ordinals are stable within a session; if a
                // reconnect reorders them the worst case is a redundant
                // probe, which Core handles (see Ak980Wireless.OpenAuxStreamAsync).
                devicePath: `${device.vendorId}:${device.productId}:${device.productName}#${ordinal}`,
                maxOutputPayload: maxPayload,
            };
        },

        async open() {
            // Re-arm the input listener too: close() unhooks it, and a
            // wrapper that gets reopened — or a stream that shares its
            // native device with a probe which closed first — would
            // otherwise never hear input reports again. Registering the
            // same function twice is a DOM no-op.
            device.addEventListener('inputreport', onInputReport);
            if (!device.opened) await device.open();
        },

        async sendReport(reportId, data) {
            try {
                await device.sendReport(reportId, new Uint8Array(data));
            } catch (e) {
                // An oversized write reaching this point is a BUG, not
                // something to paper over: silently trimming (as this used
                // to) drops bytes that every later ACK then blames on the
                // device. The one caller with a smaller pipe — the AK980
                // 2.4G vendor interface — trims its frames itself in
                // Ak980Wireless.WriteAsync.
                console.error(`[webhid] sendReport(id=${reportId}, ${data.length} bytes) FAILED:`, e);
                throw e;
            }
        },

        // Writes a zero report of decreasing size and reports the first one
        // accepted. Used to identify the AK980 dongle's 33-byte transaction
        // interface among identical-looking WebHID nodes; the zero frames
        // are inert (the dongle ACKs or echoes them).
        async probeMaxOutput() {
            if (maxPayload) return maxPayload;
            for (const size of [64, 32, 16]) {
                try {
                    await device.sendReport(0, new Uint8Array(size));
                    maxPayload = size;
                    return size;
                } catch (e) {
                    if (e.name !== 'NotAllowedError') throw e;
                }
            }
            return 0;
        },

        async sendFeatureReport(reportId, data) {
            if (window.WebHid?.logReports) {
                console.log(`[webhid] setFeature(${reportId}):`,
                    Array.from(data, b => b.toString(16).padStart(2, '0')).join(' '));
            }
            try {
                await device.sendFeatureReport(reportId, new Uint8Array(data));
            } catch (e) {
                console.error(`[webhid] sendFeatureReport(id=${reportId}) FAILED:`, e);
                throw e;
            }
        },

        async receiveFeatureReport(reportId) {
            try {
                const view = await device.receiveFeatureReport(reportId);
                const bytes = new Uint8Array(view.buffer);
                if (window.WebHid?.logReports) {
                    console.log(`[webhid] getFeature(${reportId}):`,
                        Array.from(bytes, b => b.toString(16).padStart(2, '0')).join(' '));
                }
                return bytes;
            } catch (e) {
                // Core swallows ACK failures (same as native HID timeouts), so
                // without this log a device that never answers GET_REPORT is
                // invisible — which makes protocol bugs impossible to diagnose.
                console.warn(`[webhid] receiveFeatureReport(id=${reportId}) failed:`, e);
                throw e;
            }
        },

        // timeoutMs: how long to wait for the next inputreport event before
        // giving up and returning null (Core treats a null the same as the
        // timeouts it already tolerates on native HID — but see the splice
        // below: a stale resolver must not survive to eat the next report).
        receiveReport(timeoutMs) {
            return new Promise((resolve) => {
                // A report that arrived before anyone asked (device answered
                // faster than the write→read interop hop) is already queued —
                // hand it over immediately.
                if (reportQueue.length) {
                    // MUST stay a Uint8Array: Blazor's JSON interop marshals
                    // byte[] from typed arrays only (a plain number array
                    // throws "unexpected byte array" on deserialize).
                    resolve(reportQueue.shift());
                    return;
                }
                let settled = false;
                const resolver = (data) => {
                    if (settled) return;
                    settled = true;
                    clearTimeout(timer);
                    resolve(data);
                };
                const timer = setTimeout(() => {
                    if (settled) return;
                    settled = true;
                    // Remove ourselves: a resolver left behind would be
                    // resolved-and-discarded by the NEXT inputreport (the
                    // event handler clears the whole array), swallowing that
                    // report instead of queueing it for the next ReadAsync.
                    const i = pendingResolvers.indexOf(resolver);
                    if (i >= 0) pendingResolvers.splice(i, 1);
                    resolve(null);
                }, timeoutMs);

                pendingResolvers.push(resolver);
            });
        },

        async close() {
            // Unhook the input listener (every reconnect wrapped the device
            // again and the old listener piled up, queueing reports nobody
            // would ever read) and drop anything still buffered.
            device.removeEventListener('inputreport', onInputReport);
            pendingResolvers.splice(0).forEach(r => r(null));
            reportQueue.length = 0;
            if (device.opened) await device.close();
        },
    };
}

// Blazor's JS interop only auto-tracks a JS object as an IJSObjectReference
// when it's the single, top-level return value of an interop call. Returning
// a plain array of wrapped-device objects (e.g. `devices.map(wrapDevice)`)
// breaks: Blazor tries to JSON-deserialize each array element looking for
// the internal `__jsObjectId` marker, doesn't find it on our plain objects,
// and throws "Required property __jsObjectId not found."
//
// The fix: return ONE object (a "device list") that itself gets tracked
// correctly as a single IJSObjectReference, and expose getLength()/get(i)
// so the C# side can pull each device out individually — each single
// device returned by get(i) is, in turn, a single top-level return value
// and gets tracked correctly too.
function wrapDeviceList(devices) {
    const wrapped = devices.map((d, i) => wrapDevice(d, i));
    return {
        getLength() {
            return wrapped.length;
        },
        get(index) {
            return wrapped[index];
        },
    };
}

window.WebHid = {
    // Opt-in trace: enable from the DevTools console with `WebHid.logReports = true`.
    // Logs every feature report written/read so protocol issues on real
    // hardware are visible without a serial sniffer. Off by default — a GIF
    // upload floods the console with hundreds of frames per second.
    logReports: false,

    isSupported() {
        return 'hid' in navigator;
    },

    async getDevices() {
        const devices = await navigator.hid.getDevices();
        return wrapDeviceList(devices);
    },

    async requestDevice(filters) {        // Per the WebHID spec and Chrome's actual implementation, an empty
        // filters array (not an array with an empty object!) is what shows
        // all connected devices in the chooser. Chrome rejects a filter
        // object with zero properties ("A filter must provide a property
        // to filter by"), even though the spec text says it should match
        // anything — so don't synthesize [{}] when no VID/PID is known.
        // Accept an array of filters, a single filter object (defensive —
        // Blazor params-spread mishaps) or nothing (= show all devices).
        const effectiveFilters = Array.isArray(filters) ? filters : (filters ? [filters] : []);
        // MUST be called synchronously from a real user gesture on the .NET
        // side (no prior `await` in the click handler) or the browser denies
        // the permission prompt with "must be handling a user gesture".
        const devices = await navigator.hid.requestDevice({ filters: effectiveFilters });
        return wrapDeviceList(devices);
    },
};
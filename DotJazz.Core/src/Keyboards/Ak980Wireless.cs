using DotJazz.Core.Enums;
using DotJazz.Core.Hid;
using DotJazz.Core.Utils;

namespace DotJazz.Core.Keyboards;

public sealed class Ak980Wireless : AjazzKeyboard
{
    public override ushort VendorId     => 0x0C45;
    public override ushort ProductId    => 0xFEFE;
    public override ushort UsagePage    => 0xFF60;
    public override ushort AuxUsagePage => 0xFF60; // was missing 'override' — CS0114 warning

    protected override int WriteDelay { get; } = 36;

    public override CommunicationFormat CommunicationFormat => CommunicationFormat.Standard;

    // Settings switch to the radio's category frames as soon as ANY open
    // stream is the 33-byte vendor pipe. Which node that is (primary or
    // aux) depends on enumeration order at connect time, so decide it in
    // OpenAuxStreamAsync rather than inferring it from StreamAux != null:
    // wired-style 04-frames sent on the vendor pipe are unknown
    // categories and reset the keyboard.
    private bool _vendorPipe;
    public override bool UseCategoryProtocol => _vendorPipe;

    // No GifUpload on the radio: 33-byte category frames can't carry LCD
    // images at usable rates — confirmed against the vendor app, which
    // cannot upload GIFs in 2.4 G mode either. Wired Ak980 keeps it.
    public override KeyboardFeatures Features =>
        KeyboardFeatures.Rgb | KeyboardFeatures.TimeSync |
        KeyboardFeatures.ResponseLevel | KeyboardFeatures.Battery |
        KeyboardFeatures.KeyRemap | KeyboardFeatures.Macros |
        KeyboardFeatures.SystemToggles | KeyboardFeatures.FnSwitch;

    public override string Manufacturer => "AJAZZ";
    public override string Name         => "AK980 Pro (Wireless)";
    // The 2.4 G dongle's product string is "AJAZZ AK980 PRO 2.4G" (and the
    // wired side "AJAZZ AK980 PRO") — match on the model, not our label.
    public override string? ProductNameMatch => "AK980 Pro";
    public override int KeyboardSize    => 100;
    public override ScreenInfo? Screen  => new(240, 135, 140);

    public Ak980Wireless(IHidStream stream) : base(stream) { }

    public override async Task<IHidStream?> OpenAuxStreamAsync(IEnumerable<IHidDevice> candidates, CancellationToken ct = default)
    {
        // The 2.4G dongle exposes TWO 0xFF60/0x0061 WebHID nodes with byte-
        // identical metadata (vid/pid/name/usage all equal). Only the
        // 33-byte one (the interface the vendor's config.xml names MI_03)
        // reaches the keyboard: the 64-byte pipe answers every request
        // with a canned [0f 01 01 11 …] dongle ACK and nothing else —
        // verified by kernel capture and against the vendor binary (its
        // stream classifier registers the 33-byte interface only; the
        // 64-byte one matches neither expected report size). Distinguish
        // them by probing the OUT payload limit: 32 vs 64 bytes.
        // The registry may have landed us on either node (enumeration
        // order is not stable across reconnects). If the primary IS the
        // 33-byte vendor pipe, no aux is needed at all.
        try
        {
            if (await Stream.GetMaxOutputPayloadAsync(ct) == 32)
            {
                _vendorPipe = true;
                return null;
            }
        }
        catch { }

        foreach (var d in candidates.Where(d =>
            d.UsagePage == AuxUsagePage && d.DevicePath != Stream.DevicePath))
        {
            IHidStream aux;
            try { aux = await d.OpenAsync(ct); }
            catch (Exception ex)
            {
                Console.WriteLine($"[Ak980Wireless] aux candidate {d.DevicePath} failed to open: {ex.Message}");
                continue;
            }
            aux.ReadTimeout = 500;
            int size;
            try { size = await aux.GetMaxOutputPayloadAsync(ct); }
            catch { size = 0; }
            if (size is > 0 and <= 32)
            {
                _vendorPipe = true;
                return aux;
            }
            await aux.DisposeAsync();
        }
        return null;
    }

    // Everything the vendor sends in 2.4G mode — START/SAVE/FINISH control
    // frames, effect commands, battery queries — goes through its 33-byte
    // stream, so route ALL of this device's traffic to the aux interface
    // when we have it (writes are trimmed to the wire frame by the stream;
    // see webhid.js sendReport). Without the aux node (granted alone) the
    // dongle-local fallback keeps connects working, replies stay ACK-only.
    //
    // The vendor's transaction helper (FUN_0044f5f0) stamps a byte sum of
    // the request at buf[32] on EVERY frame before writing 33 bytes; the
    // firmware drops frames whose byte-32 sum doesn't match. Commands built
    // by StandardProtocol never fill it in, so stamp it on the way out here
    // (idempotent: buf[32] is excluded from its own sum, retries are safe).
    public override async Task WriteAsync(byte[] buf, CancellationToken ct = default)
    {
        // The vendor paces every radio write (its stream object sleeps the
        // configured inter-command delay — 36 ms per config.xml — before
        // each frame); unsolicited bursts trip the firmware watchdog.
        if (WriteDelay > 0)
            await Task.Delay(WriteDelay, ct);
        var target = StreamAux ?? Stream;
        if ((_vendorPipe || StreamAux is not null) && buf.Length >= 33)
        {
            byte sum = 0;
            for (int i = 0; i < buf.Length && i < 65; i++)
                if (i != 32) sum += buf[i];
            buf[32] = sum;
            // The transaction interface is a 33-byte (ID + 32 data) pipe:
            // send EXACTLY the frame. Native HID happened to split the
            // oversized 65-byte buffer into this frame plus an inert zero
            // one, and the WebHID layer used to silently trim — both worked
            // by accident. WebHID now refuses oversized writes instead
            // (see webhid.js), so the trim belongs here where the frame
            // layout is known.
            if (buf.Length > 33) buf = buf[..33];
        }
        await target.WriteAsync(buf, ct);
    }
    public override Task<int> ReadAsync(byte[] buf, CancellationToken ct = default)     => (StreamAux ?? Stream).ReadAsync(buf, ct);
    public override Task WriteRawAsync(byte[] buf, CancellationToken ct = default)      => (StreamAux ?? Stream).WriteAsync(buf, ct);
    public override Task<int> ReadInterruptAsync(byte[] buf, CancellationToken ct = default) => (StreamAux ?? Stream).ReadAsync(buf, ct);

    /// <summary>
    /// Battery query as reversed from the vendor app (FUN_004358c0): request
    /// frame [00] [20 01 00 … 00 csum] — plain byte sum at buffer byte 32,
    /// the last byte of the 33-byte wire frame — and the keyboard answers
    /// [20 01 00 PERCENT …] echoing the command bytes. It only answers while
    /// awake and linked on 2.4 G (verified live: replies interleave with
    /// keystrokes; a sleeping keyboard answers nothing, so callers keep the
    /// last reading). The dongle's 64-byte pipe is NOT part of this — it ACKs
    /// every write with a canned [0f 01 01 11 …]; transactions belong on the
    /// 33-byte interface (see OpenAuxStreamAsync), matching the vendor, whose
    /// generic transaction helper likewise retries the whole write+read.
    /// The vendor only polls in 2.4G mode; wired, the board charges.
    /// </summary>
    public override async Task<int?> ReadBatteryAsync(CancellationToken ct = default)
    {
        var req = new byte[65];
        req[1] = 0x20;   // power category
        req[2] = 0x01;   // battery sub-command
                         // checksum byte 32 is stamped by WriteAsync above

        var buf = new byte[65];
        for (int attempt = 0; attempt < 8; attempt++)
        {
            await WriteAsync(req, ct);
            try { await ReadAsync(buf, ct); }
            catch { return null; }         // nobody home (dongle gone)
            if (buf[0] == 0x20 && buf[1] == 0x01 && buf[2] == 0x00 && buf[3] != 0)
                return Math.Min((int)buf[3], 100);
            await Task.Delay(10, ct);
        }
        return null;   // no matching reply — keyboard asleep or not on 2.4 G
    }
}
using DotJazz.Core.Enums;
using DotJazz.Core.Hid;
using DotJazz.Core.Keyboards;
using DotJazz.Core.Utils;
using Xunit;

namespace DotJazz.Core.Tests;

/// <summary>
/// Model-command-driven class selection (KeyboardRegistry.TryOpenAsync):
/// when several registered models share a USB id, the board's model answer
/// picks the class — enumeration order must not decide, or adding a second
/// model is a coin flip ("Russian roulette"). A silent board opens the
/// first candidate unverified; write-side gates still apply.
/// </summary>
public class RegistryProbeTests
{
    // ── fakes ───────────────────────────────────────────────────────────────

    private sealed class FakeDevice(ushort vid, IHidStream stream, ushort[]? pages = null) : IHidDevice
    {
        public ushort VendorId { get; } = vid;
        public ushort ProductId { get; } = 0xF999;
        public ushort ReleaseNumber { get; } = 1;
        public string DevicePath { get; } = $"fake:{vid:X4}";
        public ushort UsagePage { get; } = 0xFF00;
        // Real-world lesson: the AULA 2.4G dongle reports FF04 first, FF02
        // (the protocol collection) second, consumer third.
        public IReadOnlyList<ushort> UsagePages { get; } = pages ?? [0xFF00];
        public string ProductName { get; } = "SHARED ID BOARD";
        public int MaxOutputReportLength { get; } = 64;
        public Task<IHidStream> OpenAsync(CancellationToken ct = default) => Task.FromResult(stream);
    }

    private sealed class FakeEnumerator : IDeviceEnumerator
    {
        public Task<IReadOnlyList<IHidDevice>> GetDevicesAsync(CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<IHidDevice>>([]);
        public Task<IReadOnlyList<IHidDevice>> GetDevicesAsync(ushort vid, ushort pid, CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<IHidDevice>>([]);
    }

    /// <summary>Minimal SinoWealth model: identity is scripted, everything
    /// else is a stub — the registry only exercises the probe.</summary>
    private sealed class ProbedSino(
        IHidStream stream, ushort vid, byte[] expected, Func<byte[]> modelAnswer)
        : SinoWealthKeyboard(stream)
    {
        public int Probes;

        public override ushort VendorId { get; } = vid;
        public override ushort ProductId => 0xF999;
        public override ushort UsagePage => 0xFF00;
        public override KeyboardFeatures Features => KeyboardFeatures.Rgb;
        public override string Manufacturer => "Test";
        public override string Name => "ProbedSino";
        public override int KeyboardSize => 61;

        protected override byte[] ExpectedPsd { get; } = expected;

        protected override byte ReadPerKeyCmd => 0x42;
        protected override byte WritePerKeyCmd => 0x02;

        protected override Task<byte[]> ReadModelAsync(CancellationToken ct)
        {
            Probes++;
            return Task.FromResult(modelAnswer());
        }

        protected override Task<byte[]> ReadBlockAsync(byte readCmd, int arg, int size, CancellationToken ct)
            => Task.FromResult(new byte[size]);
        protected override Task WriteBlockAsync(byte writeCmd, int arg, byte[] data, CancellationToken ct)
            => Task.CompletedTask;
        protected override Task WriteMacrosAsync(byte[] image, CancellationToken ct)
            => Task.CompletedTask;

        protected override byte ReadConfigCmd => 0x84;
        protected override byte WriteConfigCmd => 0x04;
        protected override byte ReadPaletteCmd => 0x8A;
        protected override byte WritePaletteCmd => 0x0A;
        protected override byte ReadMatrixCmd => 0x83;
        protected override byte WriteMatrixCmd => 0x03;
    }

    private static readonly byte[] PsdA = [1, 2, 3, 4, 5, 0xA0];
    private static readonly byte[] PsdB = [1, 2, 3, 4, 5, 0xB0];

    // ── tests ───────────────────────────────────────────────────────────────

    [Fact]
    public async Task SharedId_SelectsTheClassTheBoardConfirms_EvenWhenRegisteredLast()
    {
        var vid = (ushort)0xF001;
        var stream = new FakeHidStream();
        ProbedSino? a = null, b = null;
        KeyboardRegistry.Register(new(vid, 0xF999, 0xFF00, s => a = new(s, vid, PsdA, () => PsdB)));
        KeyboardRegistry.Register(new(vid, 0xF999, 0xFF00, s => b = new(s, vid, PsdB, () => PsdB)));

        var kb = await KeyboardRegistry.TryOpenAsync(new FakeDevice(vid, stream), new FakeEnumerator());

        Assert.Same(b, kb);          // the board's answer picked the class
        Assert.NotNull(a);           // the wrong candidate opened, probed, stepped aside
        Assert.Equal(1, a!.Probes);
    }

    [Fact]
    public async Task SharedId_FirstConfirmation_ShortCircuits()
    {
        var vid = (ushort)0xF002;
        var stream = new FakeHidStream();
        ProbedSino? a = null, b = null;
        KeyboardRegistry.Register(new(vid, 0xF999, 0xFF00, s => a = new(s, vid, PsdB, () => PsdB)));
        KeyboardRegistry.Register(new(vid, 0xF999, 0xFF00, s => b = new(s, vid, PsdA, () => PsdB)));

        var kb = await KeyboardRegistry.TryOpenAsync(new FakeDevice(vid, stream), new FakeEnumerator());

        Assert.Same(a, kb);
        Assert.Null(b);              // never opened: confirmation found before it
    }

    [Fact]
    public async Task SharedId_SilentBoard_OpensFirstCandidateUnverified()
    {
        var vid = (ushort)0xF003;
        var stream = new FakeHidStream();
        ProbedSino? a = null, b = null;
        Func<byte[]> deaf = () => throw new TimeoutException("nobody home");
        KeyboardRegistry.Register(new(vid, 0xF999, 0xFF00, s => a = new(s, vid, PsdA, deaf)));
        KeyboardRegistry.Register(new(vid, 0xF999, 0xFF00, s => b = new(s, vid, PsdB, deaf)));

        var kb = await KeyboardRegistry.TryOpenAsync(new FakeDevice(vid, stream), new FakeEnumerator());

        Assert.Same(a, kb);          // visible and usable for cosmetic writes
        Assert.Null(b);              // silence stops the probe loop, not burns every timeout
        Assert.Equal(1, a!.Probes);
    }

    [Fact]
    public async Task SharedId_AllMismatched_StillOpensFirstNotNothing()
    {
        // An unregistered variant must surface as "refused, here are its
        // bytes" (the write-side check), not as "device not supported".
        var vid = (ushort)0xF004;
        var stream = new FakeHidStream();
        ProbedSino? a = null, b = null;
        var unknown = new byte[] { 9, 9, 9, 9, 9, 0x99 };
        KeyboardRegistry.Register(new(vid, 0xF999, 0xFF00, s => a = new(s, vid, PsdA, () => unknown)));
        KeyboardRegistry.Register(new(vid, 0xF999, 0xFF00, s => b = new(s, vid, PsdB, () => unknown)));

        var kb = await KeyboardRegistry.TryOpenAsync(new FakeDevice(vid, stream), new FakeEnumerator());

        Assert.NotNull(kb);
        Assert.Same(a, kb);
        Assert.Equal(1, a!.Probes);  // both probed
        Assert.Equal(1, b!.Probes);
    }

    [Fact]
    public async Task LoneCandidate_IsNotProbed_AtOpen()
    {
        // Unique-id behavior (and today's single-F99 reality): no extra
        // traffic at connect; the first write still runs the check.
        var vid = (ushort)0xF005;
        var stream = new FakeHidStream();
        ProbedSino? a = null;
        KeyboardRegistry.Register(new(vid, 0xF999, 0xFF00, s => a = new(s, vid, PsdA, () => PsdB)));

        var kb = await KeyboardRegistry.TryOpenAsync(new FakeDevice(vid, stream), new FakeEnumerator());

        Assert.Same(a, kb);
        Assert.Equal(0, a!.Probes);  // no probe happened
    }

    [Fact]
    public async Task MultiCollectionDevice_MatchesOnAnyOfItsPages()
    {
        // Regression: the AULA 2.4G dongle exposes [FF04, FF02, consumer] —
        // the protocol page is NOT first, and matching only "a" page used to
        // reject the very keyboard the page describes.
        var vid = (ushort)0xF006;
        var stream = new FakeHidStream();
        ProbedSino? a = null;
        KeyboardRegistry.Register(new(vid, 0xF999, 0xFF02, s => a = new(s, vid, PsdA, () => PsdA)));

        var kb = await KeyboardRegistry.TryOpenAsync(
            new FakeDevice(vid, stream, [0xFF04, 0xFF02, 0x000C]), new FakeEnumerator());

        Assert.Same(a, kb);          // FF02 found among the pages → accepted
    }

    [Fact]
    public async Task MultiCollectionDevice_RejectedWhenNoPageMatches()
    {
        var vid = (ushort)0xF007;
        var stream = new FakeHidStream();
        KeyboardRegistry.Register(new(vid, 0xF999, 0xFF02, s => new ProbedSino(s, vid, PsdA, () => PsdA)));

        var kb = await KeyboardRegistry.TryOpenAsync(
            new FakeDevice(vid, stream, [0xFF04, 0x000C]), new FakeEnumerator());

        Assert.Null(kb);             // FF04 alone is not FF02 — still someone else's device
    }
}

/// <summary>ProbeModelAsync semantics on the real F99 wireless class.</summary>
public class SinoProbeTests
{
    private static readonly byte[] F99Psd = [0x03, 0x00, 0x00, 0x00, 0x00, 0xA4];

    [Fact]
    public async Task Probe_MarkVerified_TheFirstWriteDoesNotReread()
    {
        var stream = new FakeHidStream();
        stream.AutoRespond = w =>
        {
            if (w.Length == 19 && w[0] == 0x05 && (w[3] & 0x0F) == 0)
            {
                var f = new byte[20];
                f[0] = 0x13; f[1] = 0x05; f[2] = 1; f[4] = 14;
                F99Psd.CopyTo(f, 5);
                byte sum = 0;
                for (int i = 0; i < 19; i++) sum += f[i];
                f[19] = sum;
                return f;
            }
            return (byte[])w.Clone();
        };
        var kb = new AulaF99Wireless(stream);

        Assert.Equal(ModelProbeResult.Matched, await kb.ProbeModelAsync());

        await kb.SendSinoMacrosAsync(new Core.Utils.KeyboardMacro?[10]);
        // probe + no re-check: exactly one model command on the wire
        Assert.Equal(1, stream.ReportWrites.Count(
            r => r.Data.Length == 19 && r.Data[0] == 0x05 && (r.Data[3] & 0x0F) == 0));
    }

    [Fact]
    public async Task Probe_SilentBoard_ReturnsSilent_NotThrow()
    {
        var kb = new AulaF99Wireless(new FakeHidStream());   // nobody answers
        Assert.Equal(ModelProbeResult.Silent, await kb.ProbeModelAsync());
    }

    [Fact]
    public async Task Probe_WrongModel_ReturnsMismatched()
    {
        var stream = new FakeHidStream();
        stream.AutoRespond = w =>
        {
            var f = new byte[20];
            f[0] = 0x13; f[1] = w[0]; f[2] = 1; f[4] = 14;
            byte[] wrong = [3, 0, 0, 0, 0, 0xA5];
            wrong.CopyTo(f, 5);
            byte sum = 0;
            for (int i = 0; i < 19; i++) sum += f[i];
            f[19] = sum;
            return f;
        };
        var kb = new AulaF99Wireless(stream);
        Assert.Equal(ModelProbeResult.Mismatched, await kb.ProbeModelAsync());
    }
}

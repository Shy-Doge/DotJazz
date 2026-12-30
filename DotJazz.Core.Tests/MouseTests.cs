using DotJazz.Core;
using DotJazz.Core.Mice;
using DotJazz.Core.Protocols;
using Xunit;

namespace DotJazz.Core.Tests;

/// <summary>
/// ControlHub mouse wire behaviour: the invariant that the mouse keeps a
/// left click, and that a macro save writes the flash slot BEFORE binding
/// the button (a failed macro write must not leave the button firing a
/// stale or empty slot).
/// </summary>
public class MouseTests
{
    /// <summary>
    /// ControlHub echo: every reply is the request packet with the report ID
    /// prefixed (ReadReplyAsync matches on the echoed command byte, and for
    /// flash reads on the echoed arg — an identity echo satisfies both, with
    /// payload bytes zero, i.e. a blank config image).
    /// </summary>
    private static (FakeHidStream Stream, List<(byte Cmd, ushort Arg)> Requests) NewMouseWire()
    {
        var requests = new List<(byte, ushort)>();
        var stream = new FakeHidStream
        {
            AutoRespond = req =>
            {
                requests.Add((req[0], (ushort)(req[2] << 8 | req[3])));
                var reply = new byte[17];
                reply[0] = ControlHubProtocol.ReportId;
                req.AsSpan(0, 16).CopyTo(reply.AsSpan(1));
                return reply;
            },
        };
        return (stream, requests);
    }

    [Fact]
    public async Task ReadConfig_LoadsBlankImage()
    {
        var (stream, requests) = NewMouseWire();
        var mouse = new AttackSharkR11Ultra(stream);

        Assert.True(await mouse.ReadConfigAsync());
        Assert.NotNull(mouse.Settings);
        // 256 flash bytes read in 10-byte chunks.
        Assert.Equal(26, requests.Count(r => r.Cmd == (byte)ControlHubProtocol.Cmd.ReadFlashData));
    }

    [Fact]
    public async Task SetMacroAsync_WritesFlashSlot_BeforeBindingButton()
    {
        var (stream, requests) = NewMouseWire();
        var mouse = new AttackSharkR11Ultra(stream);
        var macro = new MouseMacro("burst", 3, [new MouseMacroStep(true, 1, 0x04, 10)]);
        ushort slot = (ushort)(MouseSettings.Off.Macro + 2 * MouseMacroCodec.SlotSize);

        Assert.True(await mouse.SetMacroAsync(2, macro));

        var flashWrites = requests
            .Where(r => r.Cmd == (byte)ControlHubProtocol.Cmd.WriteFlashData)
            .ToList();
        var binding = flashWrites[^1];
        Assert.Equal((ushort)(MouseSettings.Off.KeyFunction + 2 * 4), binding.Arg);   // bind lands last
        Assert.Contains(slot, flashWrites.Select(r => r.Arg));                         // slot data first
        Assert.True(flashWrites.IndexOf(flashWrites.First(w => w.Arg == slot))
                  < flashWrites.Count - 1);
    }

    [Fact]
    public async Task SetKeyFunction_MovesTheOnlyLeftClickFreely()
    {
        var (stream, _) = NewMouseWire();
        var mouse = new AttackSharkR11Ultra(stream);
        Assert.True(await mouse.ReadConfigAsync());

        // No keep-a-left-click guard: button 0 may take any action even
        // while it holds the only left mapping (Clear all remaps is the
        // recovery path), and any other button may hold left instead.
        Assert.True(await mouse.SetKeyFunctionAsync(0, new MouseKeyFunction(MouseKeyType.DpiSwitch, 0x0100)));
        Assert.True(await mouse.SetKeyFunctionAsync(3, new MouseKeyFunction(MouseKeyType.MouseKey, 0x0100)));

        // The vendor's own rule survives: button 0 can never be disabled.
        await Assert.ThrowsAsync<ArgumentException>(
            () => mouse.SetKeyFunctionAsync(0, new MouseKeyFunction(MouseKeyType.Disable, 0)));
        // Disabling any other button is fine.
        Assert.True(await mouse.SetKeyFunctionAsync(2, new MouseKeyFunction(MouseKeyType.Disable, 0)));

        // Escape hatch still restores everything.
        Assert.True(await mouse.ClearKeyFunctionsAsync());
        for (int i = 0; i < 5; i++)
            Assert.Equal((ushort)(0x0100 << i), mouse.Settings!.KeyFunctions[i].Param);
    }

    [Fact]
    public async Task SetKeyFunction_MacroBindingIsUnrestricted()
    {
        var (stream, _) = NewMouseWire();
        var mouse = new AttackSharkR11Ultra(stream);
        Assert.True(await mouse.ReadConfigAsync());

        // Binding the button that holds the only left click to a macro is
        // now an ordinary write.
        Assert.True(await mouse.SetKeyFunctionAsync(0, new MouseKeyFunction(MouseKeyType.Macro, 0x0003)));
    }

    [Fact]
    public async Task ClearKeyFunctions_RestoresFactory_EvenWithLeftClickParked()
    {
        var (stream, requests) = NewMouseWire();
        var mouse = new AttackSharkR11Ultra(stream);
        Assert.True(await mouse.ReadConfigAsync());
        var left = new MouseKeyFunction(MouseKeyType.MouseKey, 0x0100);

        // Park the left click on button 1 and move button 0 away.
        Assert.True(await mouse.SetKeyFunctionAsync(1, left));
        Assert.True(await mouse.SetKeyFunctionAsync(0, new MouseKeyFunction(MouseKeyType.MouseKey, 0x0200)));

        // Clearing restores every factory mapping, button 0's Left Button
        // landing first.
        Assert.True(await mouse.ClearKeyFunctionsAsync());

        for (int i = 0; i < 5; i++)
        {
            var f = mouse.Settings!.KeyFunctions[i];
            Assert.Equal(MouseKeyType.MouseKey, f.Type);
            Assert.Equal((ushort)(0x0100 << i), f.Param);
        }
        // 7 writes hit the KeyFunction region: the 2 park moves above plus
        // the 5-record factory restore.
        Assert.Equal(7, requests.Count(r =>
            r.Cmd == (byte)ControlHubProtocol.Cmd.WriteFlashData &&
            r.Arg >= MouseSettings.Off.KeyFunction &&
            r.Arg < MouseSettings.Off.KeyFunction + 5 * 4));
    }
}

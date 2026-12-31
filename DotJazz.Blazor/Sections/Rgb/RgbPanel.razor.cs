using DotJazz.Blazor.Shared;
using DotJazz.Core.Enums;
using DotJazz.Core.Keyboards;
using DotJazz.Core.Utils;
using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;

namespace DotJazz.Blazor.Sections;

/// <summary>
/// RGB effects panel: effect picker, colour, speed, brightness, direction.
/// The draft selection lives on the session (the page accent and the deck
/// preview read the same values); this module owns the controls, the
/// protocol-filtered effect list and the DOM-pumped colour drag.
/// </summary>
public partial class RgbPanel : IDisposable
{
    /// <summary>Raised after a settings-relevant change; Home wires ScheduleSave.</summary>
    [Parameter] public Action? OnChanged { get; set; }

    protected override void OnInitialized() => Session.Changed += OnSessionChanged;

    public void Dispose() => Session.Changed -= OnSessionChanged;

    private void OnSessionChanged() => InvokeAsync(StateHasChanged);

    // Every effect either protocol family can encode. Entries the connected
    // keyboard's protocol can't write (RgbConfig.GetEffectCode → null) are
    // hidden — e.g. Standard keyboards have no Wave/Reaction code, and sending
    // them used to write effect byte 0, which the keyboard silently ignores.
    //
    // Protocol is the only filter we can honour. Firmware is the remaining
    // unknown: a board may lack an effect its protocol encodes (the AK980 has
    // no Tilt/Shuttle), and nothing on the wire reports it, so the panel states
    // that instead of pretending the list is per-model.
    //
    // Labels are the vendor's own, taken from the official effect list — which
    // runs in wire-code order, so the Standard block below is that list verbatim.
    // The third column overrides the label on SinoWealth keyboards, where the
    // vendor's table (text.xml) names the same codes differently — most loudly
    // effect 3: "Rainbow" there, "Spectrum" here and on Ajazz.
    private static readonly (string Label, Effect Effect, string? SinoLabel)[] EffectChoices =
    [
        // Standard family: AK980, AK980 Wireless, AK35i, F75 Max
        ("Static", Effect.Static, "Fixed on"),
        ("SingleOn", Effect.SingleOn, null),
        ("SingleOff", Effect.SingleOff, null),
        ("Glittering", Effect.Glittering, null),
        ("Falling", Effect.Falling, null),
        ("Colourful", Effect.Colourful, null),
        ("Breath", Effect.Breath, "Respire"),
        ("Spectrum", Effect.Spectrum, "Rainbow"),
        ("Outward", Effect.Outward, null),
        ("Scrolling", Effect.Scrolling, null),
        ("Rolling", Effect.Rolling, null),
        ("Rotating", Effect.Rotating, null),
        ("Explode", Effect.Explode, null),
        ("Launch", Effect.Launch, null),
        ("Ripples", Effect.Ripples, "Ripples shining"),
        ("Flowing", Effect.Flowing, null),
        ("Pulsating", Effect.Pulsating, null),
        ("Tilt", Effect.Tilt, null),
        ("Shuttle", Effect.Shuttle, null),
        ("LED Off", Effect.LedOff, "Off"),

        // Direct family: AK820. No vendor list found for this family, so these
        // keep the names derived from the captures.
        ("Corrugated", Effect.Corrugated, null),
        ("Cloud", Effect.Cloud, null),
        ("Serpentine", Effect.Serpentine, null),
        ("Reactive (per key)", Effect.Reaction, "Reaction"),
        ("Traverse", Effect.Traverse, null),
        ("Stars", Effect.Stars, "Stars twinkle"),
        ("Flowers", Effect.Flowers, null),
        ("Roll", Effect.Roll, null),
        ("Wave", Effect.Wave, "Sine wave"),
        ("Cartoon", Effect.Cartoon, null),
        ("Rain", Effect.Rain, "Raindrops"),
        ("Scan", Effect.Scan, null),
        ("Surmount", Effect.Surmount, null),
        ("Speed", Effect.Speed, null),
        ("TEST6", Effect.Test6, null),

        // SinoWealth "010C" family: AULA F99 (wired + 2.4 G dongle). The
        // shared names above re-appear on its codes; these are the ones only
        // this family has (codes 4, 10, 11, 15-17), named verbatim as the
        // vendor names them (Flash_away, Retro_snake, … → spaced).
        ("Flash away", Effect.FlashAway, null),
        ("Retro snake", Effect.RetroSnake, null),
        ("Neon stream", Effect.NeonStream, null),
        ("Rotating windmill", Effect.Windmill, null),
        ("Colorful waterfall", Effect.Waterfall, null),
        ("Blossoming", Effect.Blossoming, null),
        ("Self-define", Effect.SelfDefine, "Self-define"),   // per-key colours, SinoWealth only
    ];

    // Filtered by protocol, then ordered by the wire code so the dropdown walks
    // the connected keyboard's own effect table — which is the sequence its
    // vendor software and manual use. OrderBy is stable, so Static and Breath
    // (both code 5 on Direct) keep the order they are declared in above.
    private IEnumerable<(string Label, Effect Effect)> AvailableEffects
    {
        get
        {
            if (Session.Keyboard is not { } kb)
                return EffectChoices.Select(c => (c.Label, c.Effect));
            var sino = kb.CommunicationFormat == CommunicationFormat.SinoWealth;
            return EffectChoices
                .Select(c => (Label: Display(c, sino), c.Effect, Code: RgbConfig.GetEffectCode(c.Effect, kb.CommunicationFormat)))
                .Where(c => c.Code is not null)
                .OrderBy(c => c.Code)
                .Select(c => (c.Label, c.Effect));
        }
    }

    private static string Display((string Label, Effect Effect, string? SinoLabel) c, bool sino)
        => sino && c.SinoLabel is not null ? c.SinoLabel : c.Label;

    private string CurrentEffectLabel
    {
        get
        {
            var sino = Session.Keyboard?.CommunicationFormat == CommunicationFormat.SinoWealth;
            var c = EffectChoices.FirstOrDefault(c => c.Effect == Session.DraftEffect);
            return c.Label is not null ? Display(c, sino) : "Static";
        }
    }

    private void OnEffectPicked(Effect effect)
    {
        Session.EffectMenuOpen = false;
        if (effect == Session.DraftEffect) return;
        Session.DraftEffect = effect;
        Session.SyncRgbFromDraft();
        OnChanged?.Invoke();
        _ = Session.ApplyRgbAsync();
    }

    // Color input fires oninput dozens of times per drag. A full Blazor
    // re-render per event (120-key preview + :root accent + glow recomputes)
    // is what lagged, so the pump pushes the new color straight to the DOM
    // via JS at ~12fps and never re-renders; session state still advances so
    // the next "real" render (device apply, effect switch…) stays consistent.
    private string _pendingHex = "";
    private bool _colorPumpRunning;

    // A tasteful shortcut row so most picks are one click and the native
    // dialog is only opened for bespoke colours. Same handler either way.
    private static readonly string[] PresetColors =
    [
        "#ffffff", "#ff3b30", "#ff9f0a", "#ffd60a", "#30d158",
        "#00c7be", "#0a84ff", "#5e5ce6", "#bf5af2", "#ff2d55",
    ];

    // The ring sits on the preset only in solid mode and only when the live
    // hex matches; in rainbow mode the ring is on the rainbow disc instead.
    private string PresetActive(string hex) =>
        !Session.DraftRainbow &&
        string.Equals(hex, Session.DraftHex, StringComparison.OrdinalIgnoreCase) ? "active" : "";

    // The custom square earns the ring only when the live colour is genuinely
    // bespoke (not a preset, not rainbow) — otherwise a preset or rainbow
    // already owns the ring and the square just mirrors the colour.
    private bool CustomActive() =>
        !Session.DraftRainbow &&
        !PresetColors.Any(p => string.Equals(p, Session.DraftHex, StringComparison.OrdinalIgnoreCase));

    private void OnColorChanged(ChangeEventArgs e)
    {
        // Picking a concrete hex leaves Rainbow mode.
        if (Session.DraftRainbow) Session.DraftRainbow = false;
        _pendingHex = e.Value?.ToString() ?? _pendingHex;
        if (_colorPumpRunning) return;
        _ = ColorPumpAsync();
    }

    private void PickPreset(string hex)
    {
        bool wasRainbow = Session.DraftRainbow;
        Session.DraftRainbow = false;
        _pendingHex = hex;
        if (!wasRainbow && string.Equals(hex, Session.DraftHex, StringComparison.OrdinalIgnoreCase))
            return;   // already the live colour
        Session.DraftHex = hex;
        Session.SyncRgbFromDraft();
        OnChanged?.Invoke();
        _ = Session.ApplyRgbAsync();
    }

    // The pump pushes the newest color straight to the DOM; persistence waits
    // for the drag to settle (the device write is debounced inside
    // ScheduleApplyRgb), so a 60 Hz drag costs neither storage nor board.
    private async Task ColorPumpAsync()
    {
        _colorPumpRunning = true;
        try
        {
            while (_pendingHex != Session.DraftHex)
            {
                Session.DraftHex = _pendingHex;
                Session.Rgb.Color = Color.Parse(Session.DraftHex);
                // In self-define the hex is only a brush: the board changes
                // when a key is painted, not while the brush colour is being
                // dragged — pushing the (unchanged) plane on every tick just
                // floods a heavy multi-packet write.
                if (Session.DraftEffect != Effect.SelfDefine)
                    Session.ScheduleApplyRgb();
                try
                {
                    await JS.InvokeVoidAsync("DotJazzTheme.apply",
                        Session.ThemeAccent, Session.ThemeAccentDim, Session.DraftHex,
                        Session.KeyGlowRgba, Session.DraftHex.ToUpperInvariant());
                }
                catch (JSException) { return; }   // circuit gone; a real render will resync
                await Task.Delay(80);
            }
        }
        finally { _colorPumpRunning = false; }
        OnChanged?.Invoke();   // settled: persist the final colour once
    }

    private void OnSpeedChanged(int v)
    {
        // Slider reads left→right as slow→fast; the Speed enum counts the
        // other way (Fastest = 0).
        Session.Rgb.Speed = (Speed)(5 - v);
        Session.ScheduleApplyRgb();
        OnChanged?.Invoke();
    }

    private void OnBrightnessChanged(int v)
    {
        Session.Rgb.Brightness = (Brightness)v;
        Session.ScheduleApplyRgb();
        OnChanged?.Invoke();
    }

    // Direction picker — this protocol only knows left/right (see field hint).
    // The labels are the buttons' tooltip/accessible name; what shows is the
    // glyph below.
    private static readonly (string Label, Direction Dir)[] DirectionModes =
        [("Left to right", Direction.LeftToRight), ("Right to left", Direction.RightToLeft)];

    // Segmented.Glyph for the direction picker: the shared chevron, turned to
    // point the way (-90° reads "›", flipped +90° reads "‹"; see .dir-glyph).
    private static RenderFragment DirectionGlyph(Direction dir) => builder =>
    {
        builder.OpenElement(0, "span");
        builder.AddAttribute(1, "class", dir == Direction.RightToLeft ? "dir-glyph flip" : "dir-glyph");
        builder.OpenComponent<Chevron>(2);
        builder.CloseComponent();
        builder.CloseElement();
    };

    private void SetDirection(Direction dir)
    {
        Session.Rgb.Direction = dir;
        OnChanged?.Invoke();
        _ = Session.ApplyRgbAsync();
    }

    // ── Rainbow colour + self-define paint ─────────────────────────────────

    private void OnRainbowClicked()
    {
        Session.DraftRainbow = !Session.DraftRainbow;
        Session.SyncRgbFromDraft();
        OnChanged?.Invoke();
        _ = Session.ApplyRgbAsync();
    }

    private void OnFillAllClicked()
    {
        Session.FillSelfDefine(Session.PickedRgb);
        OnChanged?.Invoke();
    }

    private void OnClearAllClicked()
    {
        Session.FillSelfDefine(0);
        OnChanged?.Invoke();
    }
}

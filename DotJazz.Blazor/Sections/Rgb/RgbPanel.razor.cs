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
    private static readonly (string Label, Effect Effect)[] EffectChoices =
    [
        // Standard family: AK980, AK980 Wireless, AK35i, F75 Max
        ("Static", Effect.Static),
        ("SingleOn", Effect.SingleOn),
        ("SingleOff", Effect.SingleOff),
        ("Glittering", Effect.Glittering),
        ("Falling", Effect.Falling),
        ("Colourful", Effect.Colourful),
        ("Breath", Effect.Breath),
        ("Spectrum", Effect.Spectrum),
        ("Outward", Effect.Outward),
        ("Scrolling", Effect.Scrolling),
        ("Rolling", Effect.Rolling),
        ("Rotating", Effect.Rotating),
        ("Explode", Effect.Explode),
        ("Launch", Effect.Launch),
        ("Ripples", Effect.Ripples),
        ("Flowing", Effect.Flowing),
        ("Pulsating", Effect.Pulsating),
        ("Tilt", Effect.Tilt),
        ("Shuttle", Effect.Shuttle),
        ("LED Off", Effect.LedOff),

        // Direct family: AK820. No vendor list found for this family, so these
        // keep the names derived from the captures.
        ("Corrugated", Effect.Corrugated),
        ("Cloud", Effect.Cloud),
        ("Serpentine", Effect.Serpentine),
        ("Reactive (per key)", Effect.Reaction),
        ("Traverse", Effect.Traverse),
        ("Stars", Effect.Stars),
        ("Flowers", Effect.Flowers),
        ("Roll", Effect.Roll),
        ("Wave", Effect.Wave),
        ("Cartoon", Effect.Cartoon),
        ("Rain", Effect.Rain),
        ("Scan", Effect.Scan),
        ("Surmount", Effect.Surmount),
        ("Speed", Effect.Speed),
        ("TEST6", Effect.Test6),

        // SinoWealth "010C" family: AULA F99 (wired + 2.4 G dongle). The
        // shared names above re-appear on its codes (Static 1, Breath 2,
        // Spectrum 3, Ripples 7, Stars 8, Reaction 12, Wave 13, Rain 5);
        // these are the ones only this family has (codes 4, 10, 11, 15-17).
        ("Flash away", Effect.FlashAway),
        ("Retro snake", Effect.RetroSnake),
        ("Neon stream", Effect.NeonStream),
        ("Rotating windmill", Effect.Windmill),
        ("Colorful waterfall", Effect.Waterfall),
        ("Blossoming", Effect.Blossoming),
    ];

    // Filtered by protocol, then ordered by the wire code so the dropdown walks
    // the connected keyboard's own effect table — which is the sequence its
    // vendor software and manual use. OrderBy is stable, so Static and Breath
    // (both code 5 on Direct) keep the order they are declared in above.
    private IEnumerable<(string Label, Effect Effect)> AvailableEffects
    {
        get
        {
            if (Session.Keyboard is not { } kb) return EffectChoices;
            return EffectChoices
                .Select(c => (c.Label, c.Effect, Code: RgbConfig.GetEffectCode(c.Effect, kb.CommunicationFormat)))
                .Where(c => c.Code is not null)
                .OrderBy(c => c.Code)
                .Select(c => (c.Label, c.Effect));
        }
    }

    private string CurrentEffectLabel =>
        EffectChoices.FirstOrDefault(c => c.Effect == Session.DraftEffect).Label ?? "Static";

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

    private void OnColorChanged(ChangeEventArgs e)
    {
        _pendingHex = e.Value?.ToString() ?? _pendingHex;
        OnChanged?.Invoke();   // debounced; the pump settles DraftHex before the write
        if (_colorPumpRunning) return;
        _ = ColorPumpAsync();
    }

    private async Task ColorPumpAsync()
    {
        _colorPumpRunning = true;
        while (_pendingHex != Session.DraftHex)
        {
            Session.DraftHex = _pendingHex;
            Session.Rgb.Color = Color.Parse(Session.DraftHex);
            Session.ScheduleApplyRgb();
            try
            {
                await JS.InvokeVoidAsync("DotJazzTheme.apply",
                    Session.ThemeAccent, Session.ThemeAccentDim, Session.DraftHex,
                    Session.KeyGlowRgba, Session.DraftHex.ToUpperInvariant());
            }
            catch (JSException) { break; }   // circuit gone; a real render will resync
            await Task.Delay(80);
        }
        _colorPumpRunning = false;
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
}

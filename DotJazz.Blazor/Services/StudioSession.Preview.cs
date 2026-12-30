using DotJazz.Core.Enums;
using DotJazz.Core.Keyboards;
using DotJazz.Core.Utils;

namespace DotJazz.Blazor.Services;

// Derived presentation state: the RGB draft the picker edits and the page
// accent / on-keyboard preview styling folded out of it. Kept here rather
// than in the page so the RGB panel module, the page accent, the on-keyboard
// preview and the settings snapshot all read one truth. Rgb is the wire-facing
// config ApplyRgbAsync sends; Draft* are what the user has picked, folded into
// Rgb by SyncRgbFromDraft before a send.
public sealed partial class StudioSession
{
    // Brand red, not the template blue this started as: the accent follows the
    // selection even while disconnected, so a first-time visitor sees their
    // restored colour across the whole UI.
    public const string BrandRed = "#e10600";

    private Effect _draftEffect = Effect.Static;
    public Effect DraftEffect
    {
        get => _draftEffect;
        set { if (_draftEffect == value) return; _draftEffect = value; NotifyChanged(); }
    }

    // Plain setter: the colour pump writes this ~12×/s while dragging and must
    // NOT re-render the page — it pushes the accent/preview straight to the DOM
    // via JS instead. Discrete changes that do need a repaint (effect pick,
    // restore) run inside a component handler that re-renders anyway.
    public string DraftHex { get; set; } = BrandRed;

    // The effect dropdown's open flag. Home's deck-key click clears it (the
    // board sits outside the dropdown's backdrop); the parent re-render that
    // click triggers carries the change back into the module, so no event.
    public bool EffectMenuOpen { get; set; }

    /// <summary>Fold the picked effect/colour into the wire Rgb config. Spectrum
    /// and Colourful go out white (or the Direct rainbow bit) so the picked hex
    /// doesn't tint a multi-colour effect.</summary>
    public void SyncRgbFromDraft()
    {
        Rgb.Effect = DraftEffect;
        Rgb.Color = DraftEffect switch
        {
            // Direct encodes rainbow as a colour bit, SinoWealth as palette slot 7.
            Effect.Spectrum when Keyboard?.CommunicationFormat
                is CommunicationFormat.Direct or CommunicationFormat.SinoWealth
                => Color.Rainbow,
            Effect.Spectrum or Effect.Colourful => Color.White,
            _ => Color.Parse(DraftHex),
        };
    }

    // ---- Derived styling: page accent + on-keyboard preview ----
    // Effects the picked colour does not apply to: Spectrum is a rainbow,
    // Colourful chooses a hue per key, LED Off has no light. They keep the brand
    // accent and are not fed --key-color in the preview. One property so the
    // three cannot drift apart.
    public bool HasPickedColor => DraftEffect is not (Effect.Spectrum or Effect.Colourful or Effect.LedOff);

    // The selected effect colour, always — the selection is the selection
    // whether or not a keyboard is plugged in. No-single-colour effects stay brand red.
    public string ThemeAccent => HasPickedColor ? DraftHex : BrandRed;
    public string ThemeAccentDim => ScaleHex(ThemeAccent, 0.45);

    public string EffectPreviewClass => IsConnected
        ? DraftEffect switch
        {
            Effect.Spectrum  => "fx-spectrum",
            Effect.Breath    => "fx-breath",
            Effect.Wave      => "fx-wave",
            Effect.Ripples   => "fx-ripple",
            Effect.SingleOn  => "fx-single-on",
            Effect.SingleOff => "fx-single-off",
            Effect.Glittering => "fx-glitter",
            Effect.Falling    => "fx-falling",
            Effect.Colourful  => "fx-colourful",
            Effect.Outward    => "fx-outward",
            Effect.Scrolling  => "fx-scrolling",
            Effect.Rolling    => "fx-rolling",
            Effect.Rotating   => "fx-rotating",
            Effect.Explode    => "fx-explode",
            Effect.Launch     => "fx-launch",
            Effect.Flowing    => "fx-flowing",
            Effect.Pulsating  => "fx-pulsating",
            Effect.Tilt       => "fx-tilt",
            Effect.Shuttle    => "fx-shuttle",
            _               => "fx-static",
        }
        : "";

    // The sweep direction the keyboard was told to use. Directional effects run
    // their phase gradient backwards under it; radial ones ignore it.
    public string DirectionClass =>
        IsConnected && Rgb.Direction == Direction.RightToLeft ? "fx-rev" : "";

    public string EffectPreviewStyle
    {
        get
        {
            if (!IsConnected) return "";
            // LED Off: no colour and no halo. Leaving --key-color unset makes the
            // legends fall back to plain ink, which is what the board shows.
            if (DraftEffect == Effect.LedOff) return "--key-glow:0";
            var step = (int)Rgb.Speed;
            var secs = 0.8 + step * 0.9;                              // 0.8s … 5.3s
            var color = HasPickedColor ? $"--key-color:{DraftHex}; --key-glow-color:{KeyGlowRgba}; " : "";
            // --fx-step carries the raw slider index alongside the derived base. The
            // base suits looping effects, but a press-triggered one like Ripples has a
            // much narrower natural range (its ring crawled at 5.3s), so it maps the
            // index itself rather than reverse-engineering this formula.
            return $"{color}--key-glow:{Glow:F2}; --fx-speed:{secs:F1}s; --fx-step:{step}";
        }
    }

    // Preview glow strength: brightness 0…5 → 0.12…1.0 (5 = the hardware's 100% step).
    public double Glow => 0.12 + (int)Rgb.Brightness * 0.176;

    // rgba() glow color for the key box/text-shadow, so CSS needs no color-mix()
    // per key when the accent changes.
    public string KeyGlowRgba => ToRgba(DraftHex, Glow);

    private static string ToRgba(string hex, double alpha)
    {
        try
        {
            var r = Convert.ToByte(hex.Substring(1, 2), 16);
            var g = Convert.ToByte(hex.Substring(3, 2), 16);
            var b = Convert.ToByte(hex.Substring(5, 2), 16);
            return $"rgba({r},{g},{b},{alpha:F2})";
        }
        catch { return "transparent"; }
    }

    private static string ScaleHex(string hex, double f)
    {
        try
        {
            var r = (byte)(Convert.ToByte(hex.Substring(1, 2), 16) * f);
            var g = (byte)(Convert.ToByte(hex.Substring(3, 2), 16) * f);
            var b = (byte)(Convert.ToByte(hex.Substring(5, 2), 16) * f);
            return $"#{r:x2}{g:x2}{b:x2}";
        }
        catch { return hex; }
    }
}

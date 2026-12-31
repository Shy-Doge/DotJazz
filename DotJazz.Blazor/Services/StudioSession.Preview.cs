using DotJazz.Core.Enums;
using DotJazz.Core.Keyboards;
using DotJazz.Core.Utils;
using DotJazz.Blazor.Models;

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

    /// <summary>The Rainbow swatch: cycles hues instead of one hex (the
    /// vendor's "RGB color"). Survives effect changes — pick Rolling after
    /// Static and the rainbow keeps rolling.</summary>
    public bool DraftRainbow { get; set; }

    // ── Self-define (SinoWealth per-key colours) ───────────────────────────
    //
    // The paint map: matrix/LED number (KB.ini led index) → packed 0xRRGGBB.
    // Keys absent are off. The board is the source of truth — connect reads
    // it back (best effort) — but edits persist so the picker shows the same
    // picture before the next connect.
    public Dictionary<int, int> SelfDefineColors { get; } = [];

    /// <summary>The picker's hex as packed 0xRRGGBB (the self-define brush).</summary>
    public int PickedRgb
    {
        get
        {
            var h = DraftHex;
            return h.Length == 7 && h[0] == '#'
                && int.TryParse(h[1..], System.Globalization.NumberStyles.HexNumber, null, out var v) ? v : 0;
        }
    }

    /// <summary>Paint one key (packed 0xRRGGBB; 0 turns it off) and push the
    /// whole block — the family has no incremental per-key write.</summary>
    public void PaintSelfDefineKey(int led, int rgb)
    {
        if (rgb == 0) SelfDefineColors.Remove(led);
        else SelfDefineColors[led] = rgb;
        SyncRgbFromDraft();
        _ = ApplyRgbAsync();
    }

    /// <summary>Fill every key of the connected board with one colour.</summary>
    public void FillSelfDefine(int rgb)
    {
        SelfDefineColors.Clear();
        if (rgb != 0)
            foreach (var k in PreviewKeys) SelfDefineColors[k] = rgb;
        SyncRgbFromDraft();
        _ = ApplyRgbAsync();
    }

    /// <summary>LED numbers of the connected board's keys (paint targets).</summary>
    private IEnumerable<int> PreviewKeys
        => PreviewRows.SelectMany(r => r).OfType<KeyDef>().Select(k => k.KeyIndex).Where(i => i is not null).Select(i => i!.Value).Distinct();

    /// <summary>The deck the preview shows: the F99 gets its true layout
    /// (KB.ini geometry + led indices — the only numbering its per-key
    /// block and matrix understand); everyone else the generic deck.</summary>
    public List<List<KeyDef>> PreviewRows
        => Keyboard is AulaF99 or AulaF99Wireless ? AulaF99Layout.Rows : KeyboardLayout.Rows;

    // The effect dropdown's open flag. Home's deck-key click clears it (the
    // board sits outside the dropdown's backdrop); the parent re-render that
    // click triggers carries the change back into the module, so no event.
    public bool EffectMenuOpen { get; set; }

    /// <summary>Fold the picked effect/colour into the wire Rgb config. Spectrum
    /// and Colourful go out white (or the Direct rainbow bit) so the picked hex
    /// doesn't tint a multi-colour effect. The explicit Rainbow swatch wins
    /// over the hex for every single-colour effect — the vendor's "RGB color":
    /// Rolling + rainbow = the left-to-right rainbow the vendor's own app
    /// shows (Standard colorful byte, Direct colour bit, SinoWealth slot 7).</summary>
    public void SyncRgbFromDraft()
    {
        Rgb.Effect = DraftEffect;
        Rgb.Color = DraftRainbow && HasPickedColor
            ? Color.Rainbow
            : DraftEffect switch
            {
                // Direct encodes rainbow as a colour bit, SinoWealth as palette slot 7.
                Effect.Spectrum when Keyboard?.CommunicationFormat
                    is CommunicationFormat.Direct or CommunicationFormat.SinoWealth
                    => Color.Rainbow,
                Effect.Spectrum or Effect.Colourful => Color.White,
                _ => Color.Parse(DraftHex),
            };
        // Self-define carries its own colour source: the paint map, rebuilt
        // into the family's three-plane block on every change.
        Rgb.PerKey = DraftEffect == Effect.SelfDefine && Keyboard is SinoWealthKeyboard
            ? SinoWealthKeyboard.BuildSelfDefinePlane(SelfDefineColors)
            : null;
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
    // The accent as one prebuilt string so #theme-vars renders a single text
    // node — the pump (DotJazzTheme.apply) rewrites that same node in place
    // during a colour drag and Blazor must keep its reference.
    public string ThemeVars =>
        $":root{{ --steel:{ThemeAccent}; --steel-dim:{ThemeAccentDim}; --accent:{ThemeAccent}; }}";

    public string EffectPreviewClass => IsConnected
        // Self-define lights statically per key — each key's colour rides
        // inline on its button (KeyPreview's KeyStyle callback), not here.
        // The Rainbow swatch layers the Spectrum hue cycle on whatever the
        // effect's own animation is: Rolling + rainbow previews as a
        // rainbow sweeping left to right, exactly like the board.
        ? DraftEffect == Effect.SelfDefine ? "fx-static"
        : EffectFxClass(DraftEffect) + (DraftRainbow && HasPickedColor ? " fx-spectrum" : "")
        : "";

    private static string EffectFxClass(Effect draft) => draft switch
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
    };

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
            // Rainbow's hue-rotate can only sweep from a saturated base —
            // white would stay white — so the preview paints the Spectrum
            // red base and lets the cycle supply the rest of the wheel.
            var hex = DraftRainbow && HasPickedColor ? "#f55" : DraftHex;
            var color = HasPickedColor ? $"--key-color:{hex}; --key-glow-color:{ToRgba(hex, Glow)}; " : "";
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

    public static string ToRgba(string hex, double alpha)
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

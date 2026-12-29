namespace DotJazz.Core.Mice;

/// <summary>
/// One macro step: a key/mouse-button press or release, followed (after it)
/// by DelayAfterMs of idle. The wire puts the gap on the PRECEDING step
/// (vendor records it that way from live key timing), so a step's delay is
/// the pause before the NEXT one runs.
/// </summary>
/// <param name="Press">true = press, false = release.</param>
/// <param name="KeyType">wire key class: 0 modifier bit, 1 key (HID usage), 4 mouse button, 7 app menu.</param>
/// <param name="Value">modifier bit / HID usage / mouse button bit (1 L, 2 R, 4 M, 8 back, 16 fwd).</param>
public readonly record struct MouseMacroStep(bool Press, byte KeyType, ushort Value, ushort DelayAfterMs);

/// <summary>
/// A mouse macro: the per-button 384-byte flash slot at 768 + 384*button
/// (name + steps + checksum) plus the loop mode that lives in the button's
/// KeyFunction record (param = button index &lt;&lt; 8 | loop).
/// </summary>
public sealed record MouseMacro(string Name, int Loop, MouseMacroStep[] Steps)
{
    // Loop mode wire values (vendor cycleTimes); everything else is a count.
    public const int LoopUntilPressed = 253;    // until this button is pressed again
    public const int LoopUntilReleased = 254;   // until this button is released
    public const int LoopUntilAny = 255;        // until any other button is pressed

    public bool IsEmpty => Name.Length == 0 && Steps.Length == 0;
}

/// <summary>
/// Encode/decode of one macro slot. Layout (vendor `_g`/`Sg`):
/// [0] name byte length (1..30), [1..30] UTF-8 name, [31] step count (0..70),
/// steps at [32+i*5]: [status&lt;&lt;6|keyType, value lo, value hi, delay hi, delay lo]
/// (value little-endian, delay big-endian), then checksum so that
/// sum([31..csum]) &amp; 255 == 85. Empty/blank slots decode to an empty macro.
/// </summary>
public static class MouseMacroCodec
{
    public const int SlotSize = 384;
    public const int MaxNameBytes = 30;
    public const int MaxSteps = 70;

    public static MouseMacro Decode(byte[] slot)
    {
        var name = "";
        int nameLen = slot[0];
        if (nameLen is >= 1 and <= MaxNameBytes)
            name = System.Text.Encoding.UTF8.GetString(slot, 1, nameLen).TrimEnd('\0', (char)0xFF);

        int count = slot[31];
        var steps = new System.Collections.Generic.List<MouseMacroStep>();
        if (count <= MaxSteps)
            for (int i = 0; i < count; i++)
            {
                int o = 32 + i * 5;
                byte flags = slot[o];
                bool press = (flags >> 6) != 2;                     // 1<<6 press, 2<<6 release
                byte type = (byte)(flags & 0x0F);
                ushort value = (ushort)(slot[o + 1] | (slot[o + 2] << 8));
                ushort delay = (ushort)((slot[o + 3] << 8) | slot[o + 4]);
                steps.Add(new MouseMacroStep(press, type, value, delay));
            }
        return new MouseMacro(name, 0, [.. steps]);
    }

    /// <summary>Encode name + steps into the slot-prefix the vendor writes
    /// (33 + 5*n bytes, 0xFF padded, checksum last). Loop mode is not here —
    /// it travels in the KeyFunction record.</summary>
    public static byte[] Encode(MouseMacro macro)
    {
        var nameBytes = System.Text.Encoding.UTF8.GetBytes(
            TrimToBytes(macro.Name, MaxNameBytes));
        int n = Math.Min(macro.Steps.Length, MaxSteps);
        var r = new byte[33 + n * 5];
        Array.Fill(r, (byte)0xFF);
        r[0] = (byte)nameBytes.Length;
        nameBytes.CopyTo(r, 1);
        r[31] = (byte)n;

        int sum = r[31];
        for (int i = 0; i < n; i++)
        {
            var s = macro.Steps[i];
            int o = 32 + i * 5;
            r[o] = (byte)(((s.Press ? 1 : 2) << 6) | (s.KeyType & 0x0F));
            r[o + 1] = (byte)(s.Value & 0xFF);
            r[o + 2] = (byte)(s.Value >> 8);
            r[o + 3] = (byte)(s.DelayAfterMs >> 8);
            r[o + 4] = (byte)(s.DelayAfterMs & 0xFF);
            sum += r[o] + r[o + 1] + r[o + 2] + r[o + 3] + r[o + 4];
        }
        r[32 + n * 5] = (byte)((85 - (sum & 0xFF)) & 0xFF);
        return r;
    }

    /// <summary>UTF-8 safe truncation to at most maxBytes (vendor stores ≤30).</summary>
    public static string TrimToBytes(string s, int maxBytes)
    {
        if (System.Text.Encoding.UTF8.GetByteCount(s) <= maxBytes) return s;
        var sb = new System.Text.StringBuilder();
        int used = 0;
        foreach (var ch in s)
        {
            int len = System.Text.Encoding.UTF8.GetByteCount(ch.ToString());
            if (used + len > maxBytes) break;
            sb.Append(ch);
            used += len;
        }
        return sb.ToString();
    }
}

/// <summary>
/// Macro step key names, from the vendor's key table (type 0 = HID modifier
/// bit, 1 = HID usage, 4 = mouse button bit, 7 = app menu). Used to render
/// recorded steps and to label unassigned codes.
/// </summary>
public static class MouseMacroKeys
{
    private static readonly System.Collections.Generic.Dictionary<(byte, ushort), string> Labels = Parse(
        "0:2|L Shift;0:32|R Shift;0:1|L Ctrl;0:8|L Win;0:4|L Alt;0:64|R Alt;0:128|R Win;0:16|R Ctrl;1:41|Esc;1:58|F1;1:59|F2;1:60|F3;1:61|F4;1:62|F5;1:63|F6;1:64|F7;1:65|F8;1:66|F9;1:67|F10;1:68|F11;1:69|F12;1:53|`;1:30|1;1:31|2;1:32|3;1:33|4;1:34|5;1:35|6;1:36|7;1:37|8;1:38|9;1:39|0;1:45|-;1:46|+;1:42|←;1:43|Tab;1:20|Q;1:26|W;1:8|E;1:21|R;1:23|T;1:28|Y;1:24|U;1:12|I;1:18|O;1:19|P;1:47|[;1:48|];1:49||;1:57|CapsLock;1:4|A;1:22|S;1:7|D;1:9|F;1:10|G;1:11|H;1:13|J;1:14|K;1:15|L;1:51|:;1:52|';1:40|Enter;1:29|Z;1:27|X;1:6|C;1:25|V;1:5|B;1:17|N;1:16|M;1:54|,;1:55|.;1:56|/;1:44|Space;1:70|Screen;1:71|Scroll;1:72|Pause;1:73|Insert;1:74|Home;1:75|PageUp;1:76|Del;1:77|End;1:78|PageDn;1:82|↑;1:80|←;1:81|↓;1:79|→;1:83|NumLock;1:84|Num/;1:85|Num*;1:86|Num-;1:87|Num+;1:99|Num.;1:88|Enter;1:89|Num1;1:90|Num2;1:91|Num3;1:92|Num4;1:93|Num5;1:94|Num6;1:95|Num7;1:96|Num8;1:97|Num9;1:98|Num0;1:101|Apps;1:137|K14 |    ¥;1:135|K56 -\\ろ;1:138|K132 変換;1:139|K131 無変換;1:136|Roma 力夕力ナ;1:100|K45;1:50|K42;1:145|K150 한사;1:144|151 한/영 かな;1:133|K107;7:1|Menu");

    public static string Label(byte type, ushort value)
    {
        if (Labels.TryGetValue((type, value), out var name)) return name;
        return type switch
        {
            4 => value switch
            {
                0x01 => "L Button", 0x02 => "R Button", 0x04 => "M Button",
                0x08 => "Back", 0x10 => "Forward",
                _ => $"Mouse 0x{value:x}",
            },
            7 => "Menu",
            0 => $"Mod 0x{value:x}",
            _ => $"Key {value}",
        };
    }

    private static System.Collections.Generic.Dictionary<(byte, ushort), string> Parse(string table)
    {
        var d = new System.Collections.Generic.Dictionary<(byte, ushort), string>();
        foreach (var entry in table.Split(';'))
        {
            var parts = entry.Split('|');
            var key = parts[0].Split(':');
            d[(byte.Parse(key[0]), ushort.Parse(key[1]))] = parts[1];
        }
        return d;
    }
}

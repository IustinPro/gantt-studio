using System.Globalization;

namespace GanttStudio.Core.Model;

/// <summary>
/// Platform-neutral sRGB colour with alpha. Used by the model, themes and renderer
/// so that no UI framework types leak into the domain.
/// </summary>
public readonly record struct RgbColor(byte R, byte G, byte B, byte A = 255)
{
    public static readonly RgbColor White = new(255, 255, 255);
    public static readonly RgbColor Black = new(0, 0, 0);
    public static readonly RgbColor Transparent = new(0, 0, 0, 0);

    public static RgbColor FromHex(string hex) =>
        TryParse(hex, out var c) ? c : throw new FormatException($"'{hex}' is not a valid colour. Use #RRGGBB or #AARRGGBB.");

    public static bool TryParse(string? text, out RgbColor color)
    {
        color = default;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var s = text.Trim();
        if (s.StartsWith('#')) s = s[1..];
        if (s.Length == 3)
            s = string.Concat(s[0], s[0], s[1], s[1], s[2], s[2]);
        if (s.Length != 6 && s.Length != 8) return false;
        if (!uint.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var v)) return false;
        color = s.Length == 6
            ? new RgbColor((byte)(v >> 16), (byte)(v >> 8), (byte)v)
            : new RgbColor((byte)(v >> 16), (byte)(v >> 8), (byte)v, (byte)(v >> 24));
        return true;
    }

    public string ToHex() => A == 255 ? $"#{R:X2}{G:X2}{B:X2}" : $"#{A:X2}{R:X2}{G:X2}{B:X2}";

    public override string ToString() => ToHex();

    public RgbColor WithAlpha(byte alpha) => this with { A = alpha };

    public RgbColor WithOpacity(double opacity) => this with { A = (byte)Math.Clamp(Math.Round(A * opacity), 0, 255) };

    /// <summary>Linear interpolation towards <paramref name="other"/> (amount 0..1).</summary>
    public RgbColor Mix(RgbColor other, double amount)
    {
        amount = Math.Clamp(amount, 0, 1);
        static byte L(byte a, byte b, double t) => (byte)Math.Round(a + (b - a) * t);
        return new RgbColor(L(R, other.R, amount), L(G, other.G, amount), L(B, other.B, amount), L(A, other.A, amount));
    }

    public RgbColor Lighten(double amount) => Mix(White with { A = A }, amount);
    public RgbColor Darken(double amount) => Mix(Black with { A = A }, amount);

    /// <summary>WCAG relative luminance (0 = black, 1 = white).</summary>
    public double Luminance
    {
        get
        {
            static double Ch(byte c)
            {
                var v = c / 255.0;
                return v <= 0.03928 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
            }
            return 0.2126 * Ch(R) + 0.7152 * Ch(G) + 0.0722 * Ch(B);
        }
    }

    public bool IsDark => Luminance < 0.36;

    /// <summary>Returns black or white, whichever reads better on top of this colour.</summary>
    public RgbColor ContrastingText(RgbColor dark, RgbColor light) =>
        ContrastRatio(this, dark) >= ContrastRatio(this, light) ? dark : light;

    public static double ContrastRatio(RgbColor a, RgbColor b)
    {
        var l1 = a.Luminance; var l2 = b.Luminance;
        if (l1 < l2) (l1, l2) = (l2, l1);
        return (l1 + 0.05) / (l2 + 0.05);
    }
}

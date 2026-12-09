using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace ERP.Helpers;

/// <summary>
/// Provides barcode format validation, internal Code 128 generation,
/// and standards-compliant SVG rendering without generating random EAN-13/GTIN identifiers.
/// </summary>
public static class BarcodeHelper
{
    public const string TypeCode128 = "Code 128";
    public const string TypeEan13 = "EAN-13";
    public const string TypeUpcA = "UPC-A";
    public const string TypeCode39 = "Code 39";
    public const string TypeQrCode = "QR Code";

    public static readonly string[] SupportedTypes =
    {
        TypeCode128,
        TypeEan13,
        TypeUpcA,
        TypeCode39,
        TypeQrCode
    };

    public static string NormalizeBarcodeType(string? barcodeType)
    {
        if (string.IsNullOrWhiteSpace(barcodeType))
            return TypeCode128;

        return barcodeType.Trim().ToUpperInvariant() switch
        {
            "CODE 128" or "CODE128" or "CODE-128" => TypeCode128,
            "EAN-13" or "EAN13" or "EAN 13" => TypeEan13,
            "UPC-A" or "UPCA" or "UPC" or "UPC A" => TypeUpcA,
            "CODE 39" or "CODE39" or "CODE-39" => TypeCode39,
            "QR CODE" or "QRCODE" or "QR" => TypeQrCode,
            _ => barcodeType.Trim()
        };
    }

    public static string NormalizeBarcodeValue(string? value)
    {
        return (value ?? string.Empty).Trim();
    }

    public static (bool IsValid, string? ErrorMessage) ValidateBarcode(string? value, string? barcodeType)
    {
        var normalizedValue = NormalizeBarcodeValue(value);
        var normalizedType = NormalizeBarcodeType(barcodeType);

        if (string.IsNullOrWhiteSpace(normalizedValue))
            return (false, "Barcode value is required.");

        if (normalizedValue.Length > 100)
            return (false, "Barcode value cannot exceed 100 characters.");

        if (!SupportedTypes.Contains(normalizedType, StringComparer.OrdinalIgnoreCase))
            return (false, $"Unsupported barcode type '{barcodeType}'. Allowed types: {string.Join(", ", SupportedTypes)}.");

        switch (normalizedType)
        {
            case TypeEan13:
                if (!Regex.IsMatch(normalizedValue, @"^\d{13}$"))
                    return (false, "EAN-13 barcode must contain exactly 13 numeric digits.");
                if (!IsValidEan13CheckDigit(normalizedValue))
                    return (false, "EAN-13 check digit is invalid. Please verify the manufacturer barcode.");
                break;

            case TypeUpcA:
                if (!Regex.IsMatch(normalizedValue, @"^\d{12}$"))
                    return (false, "UPC-A barcode must contain exactly 12 numeric digits.");
                if (!IsValidUpcACheckDigit(normalizedValue))
                    return (false, "UPC-A check digit is invalid. Please verify the manufacturer barcode.");
                break;

            case TypeCode128:
                if (normalizedValue.Length < 2 || normalizedValue.Length > 80)
                    return (false, "Code 128 barcode must be between 2 and 80 characters.");
                if (normalizedValue.Any(c => c < 32 || c > 126))
                    return (false, "Code 128 supports printable ASCII characters only.");
                break;

            case TypeCode39:
                var upper = normalizedValue.ToUpperInvariant();
                if (upper.Length > 50)
                    return (false, "Code 39 barcode cannot exceed 50 characters.");
                if (!Regex.IsMatch(upper, @"^[0-9A-Z\-\.\ \$\/\+\%]+$"))
                    return (false, "Code 39 supports uppercase A-Z, 0-9, space, and - . $ / + % characters only.");
                break;

            case TypeQrCode:
                if (normalizedValue.Length > 100)
                    return (false, "QR Code value cannot exceed 100 characters.");
                break;
        }

        return (true, null);
    }

    public static bool IsValidEan13CheckDigit(string digits13)
    {
        if (string.IsNullOrEmpty(digits13) || digits13.Length != 13 || !digits13.All(char.IsDigit))
            return false;

        int sum = 0;
        for (int i = 0; i < 12; i++)
        {
            int d = digits13[i] - '0';
            sum += (i % 2 == 0) ? d : d * 3;
        }
        int expectedCheck = (10 - (sum % 10)) % 10;
        return (digits13[12] - '0') == expectedCheck;
    }

    public static bool IsValidUpcACheckDigit(string digits12)
    {
        if (string.IsNullOrEmpty(digits12) || digits12.Length != 12 || !digits12.All(char.IsDigit))
            return false;

        int sum = 0;
        for (int i = 0; i < 11; i++)
        {
            int d = digits12[i] - '0';
            sum += (i % 2 == 0) ? d * 3 : d;
        }
        int expectedCheck = (10 - (sum % 10)) % 10;
        return (digits12[11] - '0') == expectedCheck;
    }

    /// <summary>
    /// Builds an internal Code 128 candidate string from prefix, product code, and optional sequence suffix.
    /// Never produces random GTIN/EAN-13 identifiers.
    /// </summary>
    public static string BuildInternalCode128Candidate(string? prefix, string? productCode, int sequenceNumber = 0)
    {
        var cleanPrefix = Regex.Replace((prefix ?? "PRD").Trim().ToUpperInvariant(), @"[^A-Z0-9\-]", "");
        if (string.IsNullOrEmpty(cleanPrefix)) cleanPrefix = "PRD";

        var cleanCode = Regex.Replace((productCode ?? string.Empty).Trim().ToUpperInvariant(), @"[^A-Z0-9\-]", "");

        string candidate;
        if (!string.IsNullOrEmpty(cleanCode) && sequenceNumber <= 0)
        {
            candidate = $"{cleanPrefix}{cleanCode}";
        }
        else if (!string.IsNullOrEmpty(cleanCode))
        {
            candidate = $"{cleanPrefix}{cleanCode}-{sequenceNumber:D2}";
        }
        else
        {
            var seq = sequenceNumber > 0 ? sequenceNumber : 1;
            candidate = $"{cleanPrefix}-{seq:D6}";
        }

        return candidate.Length > 50 ? candidate[..50] : candidate;
    }

    // --- Code 128B Encoding Table (module widths for symbols 0..106) ---
    private static readonly string[] Code128Patterns =
    {
        "212222","222122","222221","121223","121322","131222","122213","122312","132212","221213",
        "221312","231212","112232","122132","122231","113222","123122","123221","223211","221132",
        "221231","213212","223112","312131","311222","321122","321221","312212","322112","322211",
        "212123","212321","232121","111323","131123","131321","112313","132113","132311","211313",
        "231113","231311","112133","112331","132131","113123","113321","133121","313121","211331",
        "231131","213113","213311","213131","311123","311321","331121","312113","312311","332111",
        "314111","221411","431111","111224","111422","121124","121421","141122","141221","112214",
        "112412","122114","122411","142112","142211","241211","221114","413111","241112","134111",
        "111242","121142","121241","114212","124112","124211","411212","421112","421211","212141",
        "214121","412121","111143","111341","131141","114113","114311","411113","411311","113141",
        "114131","311141","411131","211412","211214","211232","2331112"
    };

    private static readonly string[] EanL = { "0001101", "0011001", "0010011", "0111101", "0100011", "0110001", "0101111", "0111011", "0110111", "0001011" };
    private static readonly string[] EanG = { "0100111", "0110011", "0011011", "0100001", "0011101", "0111001", "0000101", "0010001", "0001001", "0010111" };
    private static readonly string[] EanR = { "1110010", "1100110", "1101100", "1000010", "1011100", "1001110", "1010000", "1000100", "1001000", "1110100" };
    private static readonly string[] Ean13Parity = { "LLLLLL", "LLGLGG", "LLGGLG", "LLGGGL", "LGLLGG", "LGGLLG", "LGGGLL", "LGLGLG", "LGLGGL", "LGGLGL" };

    private static readonly Dictionary<char, string> Code39Patterns = new()
    {
        ['0'] = "nnnwwnwnn", ['1'] = "wnnwnnnnw", ['2'] = "nnwwnnnnw", ['3'] = "wnwwnnnnn",
        ['4'] = "nnnwwnnnw", ['5'] = "wnnwwnnnn", ['6'] = "nnwwwnnnn", ['7'] = "nnnwnnwnw",
        ['8'] = "wnnwnnwnn", ['9'] = "nnwwnnwnn", ['A'] = "wnnnnwnnw", ['B'] = "nnwnnwnnw",
        ['C'] = "wnwnnwnnn", ['D'] = "nnnnwwnnw", ['E'] = "wnnnwwnnn", ['F'] = "nnwnwwnnn",
        ['G'] = "nnnnnwwnw", ['H'] = "wnnnnwwnn", ['I'] = "nnwnnwwnn", ['J'] = "nnnnwwwnn",
        ['K'] = "wnnnnnnww", ['L'] = "nnwnnnnww", ['M'] = "wnwnnnnwn", ['N'] = "nnnnwnnww",
        ['O'] = "wnnnwnnwn", ['P'] = "nnwnwnnwn", ['Q'] = "nnnnnnwww", ['R'] = "wnnnnnwwn",
        ['S'] = "nnwnnnwwn", ['T'] = "nnnnwnwwn", ['U'] = "wwnnnnnnw", ['V'] = "nwwnnnnnw",
        ['W'] = "wwwnnnnnn", ['X'] = "nwnnwnnnw", ['Y'] = "wwnnwnnnn", ['Z'] = "nwwnwnnnn",
        ['-'] = "nwnnnnwnw", ['.'] = "wwnnnnwnn", [' '] = "nwwnnnwnn", ['$'] = "nwnwnwnnn",
        ['/'] = "nwnwnnnwn", ['+'] = "nwnnnwnwn", ['%'] = "nnnwnwnwn", ['*'] = "nwnnwnwnn"
    };

    /// <summary>
    /// Generates a self-contained SVG string for 1D linear barcodes (Code 128, EAN-13, UPC-A, Code 39).
    /// </summary>
    public static string RenderBarcodeSvg(string value, string? barcodeType = TypeCode128, int height = 56, bool showText = true)
    {
        var normalizedValue = NormalizeBarcodeValue(value);
        var normalizedType = NormalizeBarcodeType(barcodeType);

        if (string.IsNullOrEmpty(normalizedValue))
            return string.Empty;

        string bits;
        if (normalizedType == TypeEan13 && Regex.IsMatch(normalizedValue, @"^\d{13}$"))
        {
            bits = EncodeEan13Bits(normalizedValue);
        }
        else if (normalizedType == TypeUpcA && Regex.IsMatch(normalizedValue, @"^\d{12}$"))
        {
            bits = EncodeUpcABits(normalizedValue);
        }
        else if (normalizedType == TypeCode39 && Regex.IsMatch(normalizedValue.ToUpperInvariant(), @"^[0-9A-Z\-\.\ \$\/\+\%]+$"))
        {
            bits = EncodeCode39Bits(normalizedValue.ToUpperInvariant());
        }
        else
        {
            bits = EncodeCode128BBits(normalizedValue);
        }

        const int quietZone = 10;
        int totalModules = bits.Length + quietZone * 2;
        int barHeight = Math.Max(28, height);
        int textArea = showText ? 16 : 0;
        int svgHeight = barHeight + textArea + 4;

        var sb = new StringBuilder();
        sb.Append($"<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 {totalModules} {svgHeight}\" width=\"100%\" height=\"{svgHeight}\" shape-rendering=\"crispEdges\" role=\"img\" aria-label=\"{WebUtility.HtmlEncode(normalizedValue)}\">");
        sb.Append($"<rect x=\"0\" y=\"0\" width=\"{totalModules}\" height=\"{svgHeight}\" fill=\"#ffffff\" />");

        int i = 0;
        while (i < bits.Length)
        {
            if (bits[i] == '1')
            {
                int runStart = i;
                while (i < bits.Length && bits[i] == '1') i++;
                int runWidth = i - runStart;
                sb.Append($"<rect x=\"{quietZone + runStart}\" y=\"2\" width=\"{runWidth}\" height=\"{barHeight}\" fill=\"#000000\" />");
            }
            else
            {
                i++;
            }
        }

        if (showText)
        {
            var encodedText = WebUtility.HtmlEncode(normalizedValue);
            sb.Append($"<text x=\"{totalModules / 2.0:0.##}\" y=\"{barHeight + 14}\" text-anchor=\"middle\" font-family=\"monospace\" font-size=\"11\" font-weight=\"600\" fill=\"#0f172a\">{encodedText}</text>");
        }

        sb.Append("</svg>");
        return sb.ToString();
    }

    private static string EncodeCode128BBits(string value)
    {
        var codes = new List<int> { 104 }; // Start Code B
        int checksum = 104;
        int position = 1;

        foreach (char ch in value)
        {
            int c = ch - 32;
            if (c < 0 || c > 94) c = 0; // space fallback for out-of-range
            codes.Add(c);
            checksum += c * position;
            position++;
        }

        codes.Add(checksum % 103);
        codes.Add(106); // Stop

        var bits = new StringBuilder();
        foreach (int code in codes)
        {
            string pattern = Code128Patterns[code];
            bool isBar = true;
            foreach (char wChar in pattern)
            {
                int w = wChar - '0';
                bits.Append(isBar ? '1' : '0', w);
                isBar = !isBar;
            }
        }
        return bits.ToString();
    }

    private static string EncodeEan13Bits(string digits13)
    {
        var bits = new StringBuilder("101");
        int firstDigit = digits13[0] - '0';
        string parity = Ean13Parity[firstDigit];

        for (int i = 1; i <= 6; i++)
        {
            int d = digits13[i] - '0';
            bits.Append(parity[i - 1] == 'L' ? EanL[d] : EanG[d]);
        }

        bits.Append("01010");

        for (int i = 7; i <= 12; i++)
        {
            int d = digits13[i] - '0';
            bits.Append(EanR[d]);
        }

        bits.Append("101");
        return bits.ToString();
    }

    private static string EncodeUpcABits(string digits12)
    {
        var bits = new StringBuilder("101");
        for (int i = 0; i < 6; i++)
        {
            bits.Append(EanL[digits12[i] - '0']);
        }
        bits.Append("01010");
        for (int i = 6; i < 12; i++)
        {
            bits.Append(EanR[digits12[i] - '0']);
        }
        bits.Append("101");
        return bits.ToString();
    }

    private static string EncodeCode39Bits(string value)
    {
        var full = $"*{value}*";
        var bits = new StringBuilder();
        for (int idx = 0; idx < full.Length; idx++)
        {
            if (!Code39Patterns.TryGetValue(full[idx], out var pattern))
                pattern = Code39Patterns[' '];

            for (int p = 0; p < pattern.Length; p++)
            {
                int width = pattern[p] == 'w' ? 3 : 1;
                char module = (p % 2 == 0) ? '1' : '0';
                bits.Append(module, width);
            }
            if (idx < full.Length - 1)
                bits.Append('0'); // inter-character narrow gap
        }
        return bits.ToString();
    }
}

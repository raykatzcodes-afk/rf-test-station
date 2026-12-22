using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using QRCoder;

namespace Labels;

/// <summary>Draws a label design as SVG, with one drawing unit per millimetre.</summary>
public static partial class LabelSvg
{
    public static string Draw(Label design, LabelData data)
    {
        var svg = new StringBuilder();
        void Add(FormattableString markup) => svg.Append(markup.ToString(CultureInfo.InvariantCulture));

        Add($"<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 {design.WidthMm} {design.HeightMm}\" width=\"{design.WidthMm}mm\" height=\"{design.HeightMm}mm\">");
        Add($"<rect width=\"100%\" height=\"100%\" rx=\"1.5\" fill=\"white\" stroke=\"black\" stroke-width=\"0.2\"/>");
        foreach (var line in design.Texts)
        {
            string weight = line.Bold ? "bold" : "normal";
            Add($"<text x=\"{line.X}\" y=\"{line.Y}\" font-family=\"Arial, sans-serif\" font-size=\"{line.SizeMm}\" font-weight=\"{weight}\">{WebUtility.HtmlEncode(Fill(line.Text, data))}</text>");
        }
        if (design.Qr is { } qr)
        {
            var cells = QrCells(Fill(qr.Value, data));
            double size = qr.SizeMm / cells.Count;
            svg.Append("<path class=\"qr\" d=\"");
            for (int row = 0; row < cells.Count; row++)
                for (int column = 0; column < cells.Count; column++)
                    if (cells[row][column])
                        Add($"M{qr.X + column * size:0.###} {qr.Y + row * size:0.###}h{size:0.###}v{size:0.###}h-{size:0.###}z");
            svg.Append("\"/>");
        }
        return svg.Append("</svg>").ToString();
    }

    /// <summary>The code's squares, true = dark, with the blank border scanners need already around them.</summary>
    internal static List<System.Collections.BitArray> QrCells(string value)
    {
        using var generator = new QRCodeGenerator();
        using var code = generator.CreateQrCode(value, QRCodeGenerator.ECCLevel.M);
        return code.ModuleMatrix;
    }

    /// <summary>Swaps each {Placeholder} for the unit's value. An unknown one is a mistake in the design, so it is left visible.</summary>
    public static string Fill(string template, LabelData data) => Placeholder().Replace(template, match => match.Groups[1].Value switch
    {
        "SerialNumber" => data.SerialNumber,
        "ProductCode" => data.ProductCode,
        "FirmwareVersion" => data.FirmwareVersion,
        "MadeIn" => data.MadeIn,
        "TestedDate" => data.TestedAtUtc.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        _ => match.Value,
    });

    [GeneratedRegex(@"\{(\w+)\}")]
    private static partial Regex Placeholder();
}

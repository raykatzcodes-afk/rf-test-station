using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Printing;
using System.Drawing.Text;
using System.Runtime.Versioning;

namespace Labels;

/// <summary>
/// Draws a label with GDI+ and sends it to an installed Windows printer. Everything is drawn in
/// millimetres, so the same code is right on a 203 dpi label printer and a 600 dpi office one.
/// </summary>
[SupportedOSPlatform("windows")]
public static class WindowsLabelPrinter
{
    public static IReadOnlyList<string> Installed() => [.. PrinterSettings.InstalledPrinters.Cast<string>()];

    /// <summary>Prints one label. Throws <see cref="InvalidPrinterException"/> when the printer is not installed.</summary>
    /// <param name="printToFilePath">Path for printers that write a file (such as a PDF printer); null for real printers.</param>
    public static void Print(Label label, LabelData data, PrinterChoice target, string jobName, string? printToFilePath = null)
    {
        using var document = new PrintDocument();
        document.PrinterSettings.PrinterName = target.Printer;
        if (!document.PrinterSettings.IsValid)
            throw new InvalidPrinterException(document.PrinterSettings);

        document.DocumentName = jobName;
        document.PrintController = new StandardPrintController(); // no "Printing..." dialog on a station
        document.OriginAtMargins = false;
        document.DefaultPageSettings.Margins = new Margins(0, 0, 0, 0);
        // Paper size is in hundredths of an inch
        document.DefaultPageSettings.PaperSize = new PaperSize("Label", MmToHundredths(label.WidthMm), MmToHundredths(label.HeightMm));
        if (printToFilePath is not null)
        {
            document.PrinterSettings.PrintToFile = true;
            document.PrinterSettings.PrintFileName = printToFilePath;
        }

        document.PrintPage += (_, e) =>
        {
            var graphics = e.Graphics!;
            graphics.PageUnit = GraphicsUnit.Millimeter;
            // The printer's own unprintable border is already an offset; take it back out, then apply ours.
            float hardX = e.PageSettings.HardMarginX * 25.4f / 100, hardY = e.PageSettings.HardMarginY * 25.4f / 100;
            graphics.TranslateTransform((float)target.OffsetXMm - hardX, (float)target.OffsetYMm - hardY);
            Draw(graphics, label, data);
            e.HasMorePages = false;
        };
        document.Print();
    }

    /// <summary>The label exactly as it would print, as a PNG. Used for previews and tests.</summary>
    public static byte[] RenderPng(Label label, LabelData data, int dpi = 300)
    {
        int width = (int)Math.Ceiling(label.WidthMm / 25.4 * dpi), height = (int)Math.Ceiling(label.HeightMm / 25.4 * dpi);
        using var bitmap = new Bitmap(width, height, PixelFormat.Format24bppRgb);
        bitmap.SetResolution(dpi, dpi);
        using (var graphics = Graphics.FromImage(bitmap))
        {
            graphics.Clear(Color.White);
            graphics.PageUnit = GraphicsUnit.Millimeter;
            Draw(graphics, label, data);
        }
        using var stream = new MemoryStream();
        bitmap.Save(stream, ImageFormat.Png);
        return stream.ToArray();
    }

    /// <summary>Draws the label at the origin. The graphics object must already be in millimetres.</summary>
    public static void Draw(Graphics graphics, Label label, LabelData data)
    {
        graphics.SmoothingMode = SmoothingMode.None; // crisp module edges for the scanner
        graphics.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;

        foreach (var text in label.Texts)
        {
            var style = text.Bold ? FontStyle.Bold : FontStyle.Regular;
            using var font = new Font("Arial", (float)text.SizeMm, style, GraphicsUnit.Millimeter);
            // The design gives the text baseline (as SVG does); GDI+ wants the top of the text box.
            float ascent = font.Size * font.FontFamily.GetCellAscent(style) / font.FontFamily.GetEmHeight(style);
            graphics.DrawString(LabelSvg.Fill(text.Text, data), font, Brushes.Black,
                (float)text.X, (float)text.Y - ascent, StringFormat.GenericTypographic);
        }

        if (label.Qr is { } qr)
        {
            var modules = LabelSvg.QrCells(LabelSvg.Fill(qr.Value, data));
            float module = (float)(qr.SizeMm / modules.Count);
            for (int row = 0; row < modules.Count; row++)
                for (int column = 0; column < modules.Count; column++)
                    if (modules[row][column])
                        graphics.FillRectangle(Brushes.Black, (float)qr.X + column * module, (float)qr.Y + row * module, module, module);
        }
    }

    static int MmToHundredths(double mm) => (int)Math.Round(mm / 25.4 * 100);
}

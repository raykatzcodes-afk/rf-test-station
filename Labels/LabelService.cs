using System.ComponentModel;
using System.Diagnostics;
using System.Drawing.Printing;
using System.Text.Json;

namespace Labels;

/// <summary>The values that fill in one unit's label.</summary>
public sealed record LabelData(string SerialNumber, string ProductCode, string FirmwareVersion, DateTime TestedAtUtc, string MadeIn = "USA");

/// <summary>Where a slot's labels go, and how far to shift them so they land square on the stock.</summary>
/// <param name="Printer">Installed printer name; empty means the label is only saved as a file.</param>
public sealed record PrinterChoice(string Printer, double OffsetXMm, double OffsetYMm)
{
    public static readonly PrinterChoice FileOnly = new("", 0, 0);
}

/// <param name="Svg">The drawn label, so the screen can show it even when printing failed.</param>
/// <param name="Message">Where the label went, or why it didn't.</param>
public sealed record LabelReceipt(bool Done, string Svg, string Message);

/// <summary>
/// Makes one unit's label. A copy is always saved as an SVG, printer or not: it is the record of what was made.
/// </summary>
/// <param name="outputFolder">Where the copies (and a PDF printer's output) are saved.</param>
/// <param name="designPath">Label design JSON; the design shipped with the app when null.</param>
public sealed class LabelService(string outputFolder, string? designPath = null)
{
    static readonly JsonSerializerOptions DesignJson = new(JsonSerializerDefaults.Web);

    public static Label LoadDesign(string? path = null) =>
        JsonSerializer.Deserialize<Label>(File.ReadAllText(path ?? Path.Combine(AppContext.BaseDirectory, "Designs", "fem-label.json")), DesignJson)
        ?? throw new JsonException("The label design file is empty.");

    public LabelReceipt Make(LabelData data, int slot, PrinterChoice target)
    {
        string svg = "";
        try
        {
            var design = LoadDesign(designPath);
            svg = LabelSvg.Draw(design, data);

            Directory.CreateDirectory(outputFolder);
            string file = Path.Combine(outputFolder, $"Slot{slot}_{FileSafe(data.SerialNumber)}");
            File.WriteAllText(file + ".svg", svg);

            if (target.Printer == "") return new(true, svg, $"saved to {file}.svg (this slot has no printer)");
            if (!OperatingSystem.IsWindows()) return new(false, svg, $"'{target.Printer}' can only be used on Windows; saved to {file}.svg");

            // A PDF printer would open a "save as" window and hold up the line, so tell it where to save.
            string? pdf = target.Printer.Contains("PDF", StringComparison.OrdinalIgnoreCase) ? Path.GetFullPath(file + ".pdf") : null;
            WindowsLabelPrinter.Print(design, data, target, $"Label {data.SerialNumber}", pdf);
            return new(true, svg, $"sent to {target.Printer}{(pdf is null ? "" : ", saved as " + pdf)}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidPrinterException or Win32Exception)
        {
            Trace.TraceError($"Slot {slot} label: {ex.Message}");
            return new(false, svg, ex.Message);
        }
    }

    /// <summary>Printers this computer can use. Empty when there are none, or no print service.</summary>
    public static IReadOnlyList<string> Printers()
    {
        try
        {
            return OperatingSystem.IsWindows() ? WindowsLabelPrinter.Installed() : [];
        }
        catch (Win32Exception)
        {
            return [];   // the Windows print spooler is stopped
        }
    }

    static string FileSafe(string text) => new(text.Select(c => char.IsAsciiLetterOrDigit(c) || c == '-' ? c : '_').ToArray());
}

using Labels;

namespace GenericTester.Tests;

public sealed class LabelTests : IDisposable
{
    static readonly LabelData Unit = new("GT0000042", "GT-FEM-5250", "1.4.2", new DateTime(2026, 12, 1));
    readonly string folder = Path.Combine(Path.GetTempPath(), "label-tests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(folder)) Directory.Delete(folder, true);
    }

    [Fact]
    public void The_design_is_filled_in_and_has_a_qr_code()
    {
        string svg = LabelSvg.Draw(LabelService.LoadDesign(), Unit);
        Assert.Contains(">S/N GT0000042<", svg);
        Assert.Contains(">Tested 2026-12-01<", svg);
        Assert.Contains("class=\"qr\" d=\"M", svg);
        Assert.DoesNotContain("{", svg);
    }

    [Fact]
    public void Markup_in_a_value_is_drawn_as_text() =>
        Assert.Contains("S/N &lt;b&gt;&amp;", LabelSvg.Draw(LabelService.LoadDesign(), Unit with { SerialNumber = "<b>&" }));

    [Fact]
    public void A_value_that_looks_like_a_placeholder_is_left_alone() =>
        Assert.Equal("{MadeIn} / P", LabelSvg.Fill("{SerialNumber} / {ProductCode}", new LabelData("{MadeIn}", "P", "", default)));

    [Fact]
    public void With_no_printer_the_label_is_saved_as_a_file()
    {
        var receipt = new LabelService(folder).Make(Unit, 7, PrinterChoice.FileOnly);
        Assert.True(receipt.Done, receipt.Message);
        Assert.Equal(receipt.Svg, File.ReadAllText(Path.Combine(folder, "Slot7_GT0000042.svg")));
    }

    [Fact]
    public void A_missing_printer_is_reported_and_the_label_still_shown()
    {
        var receipt = new LabelService(folder).Make(Unit, 8, new PrinterChoice("No Such Printer 12345", 0, 0));
        Assert.False(receipt.Done);
        Assert.StartsWith("<svg", receipt.Svg);
    }

    [Fact]
    public void The_printed_bitmap_has_the_label_size_and_ink_where_the_qr_code_is()
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(6, 1)) return;   // GDI+ printing is Windows only
        byte[] png = WindowsLabelPrinter.RenderPng(LabelService.LoadDesign(), Unit, dpi: 203);

        using var bitmap = new System.Drawing.Bitmap(new MemoryStream(png));
        Assert.Equal((int)Math.Ceiling(50 / 25.4 * 203), bitmap.Width);    // 50 x 25 mm at 203 dpi
        Assert.Equal((int)Math.Ceiling(25 / 25.4 * 203), bitmap.Height);

        int Dark(int x0, int y0, int x1, int y1)
        {
            int dark = 0;
            for (int y = y0; y < y1; y++)
                for (int x = x0; x < x1; x++)
                    if (bitmap.GetPixel(x, y).GetBrightness() < 0.5f) dark++;
            return dark;
        }
        int mm(double value) => (int)(value / 25.4 * 203);
        Assert.True(Dark(mm(31), mm(5), mm(46), mm(20)) > 1500, "QR code area should be about half black");
        Assert.True(Dark(mm(2), mm(2), mm(28), mm(7)) > 100, "product code text should be drawn");
        Assert.Equal(0, Dark(mm(2), mm(12.5), mm(28), mm(13.5)));        // the gap between text lines stays white
    }
}

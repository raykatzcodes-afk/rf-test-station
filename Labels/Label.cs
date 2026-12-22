namespace Labels;

/// <summary>A label design, stored as JSON. Sizes are in millimetres; text may hold {Placeholders} from the print item.</summary>
public class Label
{
    public string Name { get; set; } = "";
    public double WidthMm { get; set; }
    public double HeightMm { get; set; }
    public List<LabelText> Texts { get; set; } = new();
    public LabelQr? Qr { get; set; }
}

public class LabelText
{
    public double X { get; set; }
    public double Y { get; set; }
    public double SizeMm { get; set; } = 3;
    public bool Bold { get; set; }
    public string Text { get; set; } = "";
}

public class LabelQr
{
    public double X { get; set; }
    public double Y { get; set; }
    public double SizeMm { get; set; }
    public string Value { get; set; } = "";
}

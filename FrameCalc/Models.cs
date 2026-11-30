using System.Globalization;
using System.Text.Json.Serialization;

namespace FrameCalc;

public sealed class PriceItem
{
    public int Id { get; set; }
    public string Section { get; set; } = "";
    public string Subsection { get; set; } = "";
    public string Name { get; set; } = "";
    public string Type { get; set; } = "";
    public string Unit { get; set; } = "";
    public decimal Min { get; set; }
    public decimal Base { get; set; }
    public decimal Max { get; set; }
    public string Status { get; set; } = "";
    public string Basis { get; set; } = "";
    public string Comment { get; set; } = "";
    public bool HiddenInSource { get; set; }

    /// <summary>Short description of what changed during the last remote sync.</summary>
    [JsonIgnore]
    public string ChangeText { get; set; } = "";

    [JsonIgnore]
    public bool HasChange => !string.IsNullOrWhiteSpace(ChangeText);

    [JsonIgnore]
    public bool IsPercent => Unit.Contains('%');

    [JsonIgnore]
    public bool HasPrice => Base > 0;

    public decimal Price(PriceMode mode) => mode switch
    {
        PriceMode.Min => Min > 0 ? Min : Base,
        PriceMode.Max => Max > 0 ? Max : (Base > 0 ? Base * 1.2m : 0),
        _ => Base
    };

    public string SectionShort
    {
        get
        {
            var s = Section;
            var dot = s.IndexOf(". ");
            return dot >= 0 && dot + 2 < s.Length ? s[(dot + 2)..] : s;
        }
    }

    private static readonly CultureInfo Ru = CultureInfo.GetCultureInfo("ru-RU");
    public string MinText => Min > 0 ? Min.ToString("N0", Ru) : "—";
    public string BaseText => Base > 0 ? Base.ToString("N0", Ru) : "—";
    public string MaxText => Max > 0 ? Max.ToString("N0", Ru) : "—";
}

public sealed class Benchmark
{
    public string Name { get; set; } = "";
    public double Area { get; set; }
    public decimal Min { get; set; }
    public decimal Base { get; set; }
    public decimal Max { get; set; }
    public string Note { get; set; } = "";
    public string Source { get; set; } = "";
}

public sealed class SourceInfo
{
    public string Url { get; set; } = "";
    public string Used { get; set; } = "";
    public string Date { get; set; } = "";
    public string Comment { get; set; } = "";
}

public enum PriceMode { Min, Base, Max }

public sealed class EstimateLine
{
    public int Id { get; set; }
    public string Section { get; set; } = "";
    public string SectionShort { get; set; } = "";
    public string Subsection { get; set; } = "";
    public string Name { get; set; } = "";
    public string Unit { get; set; } = "";
    public decimal Qty { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal Total { get; set; }
    public string Source { get; set; } = "";
    public string Comment { get; set; } = "";
    public bool IsPercent { get; set; }
    public bool IsDemo { get; set; }

    public string QtyText => Qty == 0 ? "—" : Qty.ToString("N2", System.Globalization.CultureInfo.GetCultureInfo("ru-RU"));
    public string PriceText => UnitPrice.ToString("N0", System.Globalization.CultureInfo.GetCultureInfo("ru-RU"));
    public string TotalText => Total.ToString("N0", System.Globalization.CultureInfo.GetCultureInfo("ru-RU"));
}

public sealed class SectionSummary
{
    public string Section { get; set; } = "";
    public string ShortName { get; set; } = "";
    public decimal Total { get; set; }
    public double Share { get; set; }
}

public sealed class BenchmarkRange
{
    public decimal Min { get; set; }
    public decimal Base { get; set; }
    public decimal Max { get; set; }
    public string Label { get; set; } = "";
    public double MinPerM2 { get; set; }
    public double MaxPerM2 { get; set; }
}

public sealed class EstimateResult
{
    public List<EstimateLine> Lines { get; set; } = new();
    public List<SectionSummary> Sections { get; set; } = new();
    public List<string> Warnings { get; set; } = new();
    public decimal Subtotal { get; set; }
    public decimal Total { get; set; }
    public decimal PerM2 { get; set; }
    public decimal MinTotal { get; set; }
    public decimal MaxTotal { get; set; }
    public PriceMode Mode { get; set; }
    public int LineCount => Lines.Count(l => l.Qty > 0);
}

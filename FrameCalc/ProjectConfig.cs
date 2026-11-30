using System.ComponentModel;
using System.Globalization;
using System.Text.Json;

namespace FrameCalc;

/// <summary>Wishes of the client. Values are addressed by key so the UI can be generated dynamically.</summary>
public sealed class ProjectConfig : INotifyPropertyChanged
{
    private readonly Dictionary<string, object> _values = new();
    public event PropertyChangedEventHandler? PropertyChanged;

    public static readonly Dictionary<string, object> Defaults = new()
    {
        ["ProjectName"] = "Новый проект",
        ["Area"] = 120d,
        ["Floors"] = "Один этаж",
        ["Rooms"] = 4d,
        ["Bathrooms"] = 2d,
        ["SiteArea"] = 600d,
        ["IndividualProject"] = false,
        ["EngineeringProject"] = true,
        ["Topography"] = true,
        ["Geology"] = true,
        ["ClearingArea"] = 150d,
        ["Trees"] = 0d,
        ["Containers"] = 1d,
        ["TempPower"] = true,
        ["Welfare"] = false,
        ["TempToilet"] = false,

        ["Foundation"] = "Свайно-винтовой 108 мм",
        ["Drainage"] = true,
        ["BlindArea"] = 45d,
        ["Earthworks"] = 2d,
        ["SandCushion"] = true,
        ["GravelCushion"] = false,

        ["InsulationThickness"] = "200 мм",
        ["FloorInsulation"] = "150 мм",
        ["InsulationMaterial"] = "Базальтовая вата",
        ["InternalWalls"] = 55d,
        ["QuickDeck"] = false,

        ["RoofType"] = "Металлочерепица",
        ["RoofPackage"] = false,
        ["Gutters"] = true,
        ["SnowGuards"] = true,
        ["RoofFactor"] = 125d,

        ["Facade"] = "Имитация бруса",
        ["FacadeTrim"] = true,
        ["WindowArea"] = 22d,
        ["EntranceDoors"] = 1d,
        ["TerraceDoors"] = 0d,
        ["InteriorDoors"] = 4d,
        ["WindowsPackage"] = false,

        ["Finish"] = "Средний уровень",
        ["DetailedFinish"] = false,
        ["StretchCeiling"] = false,
        ["DetailedEngineering"] = false,
        ["TechConnection"] = false,
        ["Heating"] = "Газовое",
        ["Well"] = false,
        ["Septic"] = true,
        ["Filtration"] = false,
        ["Ventilation"] = "Естественная",

        ["Terrace"] = 0d,
        ["Porch"] = true,
        ["Balcony"] = 0d,
        ["Carport"] = 0d,
        ["Rainwater"] = false,
        ["Grading"] = 300d,
        ["DeliveryTrips"] = 3d,
        ["Manipulator"] = 1d,
        ["Crane"] = 0d,
        ["Supervision"] = false,
        ["Cleaning"] = true,
        ["OverheadPercent"] = 5.5d,
        ["ReservePercent"] = 7d,
        ["PriceMode"] = "Базовая цена"
    };

    public object this[string key]
    {
        get => _values.TryGetValue(key, out var v) ? v : Defaults.GetValueOrDefault(key, "");
        set
        {
            _values[key] = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(key));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item[]"));
        }
    }

    public double Num(string key)
    {
        var v = this[key];
        return v switch
        {
            double d => d,
            int i => i,
            decimal m => (double)m,
            string s when double.TryParse(s, NumberStyles.Any, CultureInfo.InvariantCulture, out var d) => d,
            _ => Defaults.TryGetValue(key, out var def) && def is double dd ? dd : 0
        };
    }

    public bool Flag(string key) => this[key] is bool b ? b : Defaults.GetValueOrDefault(key, false) is bool d && d;
    public string Text(string key) => this[key]?.ToString() ?? "";

    public PriceMode GetPriceMode() => Text("PriceMode") switch
    {
        "Минимальная цена" => PriceMode.Min,
        "Максимальная цена" => PriceMode.Max,
        _ => PriceMode.Base
    };

    public void Reset()
    {
        _values.Clear();
        foreach (var kv in Defaults)
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(kv.Key));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item[]"));
    }

    public string ToJson()
    {
        var dto = new Dictionary<string, object>(_values, StringComparer.Ordinal);
        return JsonSerializer.Serialize(dto, new JsonSerializerOptions { WriteIndented = true });
    }

    public void LoadJson(string json)
    {
        var dto = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json)
            ?? throw new InvalidOperationException("Пустой файл проекта");
        foreach (var (key, element) in dto)
        {
            object? value = element.ValueKind switch
            {
                JsonValueKind.String => element.GetString(),
                JsonValueKind.True => true,
                JsonValueKind.False => false,
                JsonValueKind.Number => element.TryGetDouble(out var d) ? d : 0d,
                _ => null
            };
            if (value is not null) this[key] = value;
        }
    }
}

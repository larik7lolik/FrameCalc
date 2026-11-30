using System.Globalization;
using System.IO;
using System.Text;
using FrameCalc;

var culture = CultureInfo.GetCultureInfo("ru-RU");
var demo = PriceBook.CreateDemo();
Estimator.CalibrateDemo(demo);
var cfg = new ProjectConfig();
var estimate = Estimator.Build(cfg, demo, PriceMode.Base);
Console.WriteLine($"DEMO scale={demo.DemoScale} total={estimate.Total:N0} perM2={estimate.PerM2:N0} lines={estimate.LineCount} warnings={estimate.Warnings.Count}");

var source = @"D:\Calculator\images_1787898134995-d02bd918d44f-e6ae4267d31516983cb51.xlsx";
Console.WriteLine(PriceBook.DebugTables(source));
var fromXlsx = PriceBook.Load(source);
var est2 = Estimator.Build(cfg, fromXlsx, PriceMode.Base);
Console.WriteLine($"XLSX items={fromXlsx.Items.Count} priced={fromXlsx.PricedCount} demo={fromXlsx.IsDemo} benchmarks={fromXlsx.Benchmarks.Count} total={est2.Total:N0} source={fromXlsx.SourceName}");

// CSV with modified prices
var csv = new StringBuilder();
csv.AppendLine("ID;Раздел;Подраздел;Наименование позиции;Тип позиции;Единица измерения;Минимальная цена, ₽;Базовая цена, ₽;Максимальная цена, ₽;Статус;Основание цены;Комментарий");
foreach (var item in demo.Items)
{
    var price = item.Base * (item.Id == 96 ? 2m : 1m);
    csv.AppendLine(string.Join(';', item.Id, item.Section, item.Subsection, item.Name, item.Type, item.Unit,
        price * 0.9m, price, price * 1.1m, item.Status, item.Basis, item.Comment));
}
var csvPath = Path.Combine(Path.GetTempPath(), "framecalc_check.csv");
File.WriteAllText(csvPath, csv.ToString(), new UTF8Encoding(true));
var fromCsv = PriceBook.Load(csvPath);
var est3 = Estimator.Build(cfg, fromCsv, PriceMode.Base);
Console.WriteLine($"CSV items={fromCsv.Items.Count} priced={fromCsv.PricedCount} total={est3.Total:N0} (should be > demo)");

cfg["Area"] = 200d;
cfg["Floors"] = "Два этажа";
cfg["Heating"] = "Тепловой насос";
cfg["Finish"] = "Премиальная отделка";
cfg["Terrace"] = 30d;
var est4 = Estimator.Build(cfg, fromCsv, PriceMode.Base);
Console.WriteLine($"CUSTOM area=200 total={est4.Total:N0} perM2={est4.PerM2:N0} lines={est4.LineCount} warnings={est4.Warnings.Count}");
foreach (var w in est4.Warnings.Take(5)) Console.WriteLine("  WARN " + w);

var min = Estimator.Build(cfg, fromCsv, PriceMode.Min);
var max = Estimator.Build(cfg, fromCsv, PriceMode.Max);
Console.WriteLine($"RANGES min={min.Total:N0} base={est4.Total:N0} max={max.Total:N0}");
foreach (var id in new[] { 20, 40, 96, 102 })
{
    var i = fromCsv.Items.First(x => x.Id == id);
    Console.WriteLine($"  item {id}: min={i.Min} base={i.Base} max={i.Max} priceMin={i.Price(PriceMode.Min)}");
}

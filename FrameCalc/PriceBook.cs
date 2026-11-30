using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;

namespace FrameCalc;

/// <summary>Price catalog: embedded demo list or a table loaded by the user.</summary>
public sealed class PriceBook
{
    private readonly Dictionary<string, PriceItem?> _resolveCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<int, PriceItem> _byId = new();

    public List<PriceItem> Items { get; } = new();
    public List<Benchmark> Benchmarks { get; } = new();
    public List<SourceInfo> Sources { get; } = new();
    public string SourceName { get; set; } = "Встроенный демо-прайс";
    public DateTime LoadedAt { get; set; } = DateTime.Now;
    public bool IsDemo { get; set; } = true;
    public bool IsRemote { get; set; }
    public decimal DemoScale { get; set; } = 1m;

    public int PricedCount => Items.Count(i => i.HasPrice);
    public string StatusText => IsDemo ? "Демо-цены" : "Загружен прайс";

    public void Reindex()
    {
        _byId.Clear();
        _resolveCache.Clear();
        foreach (var item in Items)
            _byId[item.Id] = item;
    }

    public PriceItem? Resolve(int id, string hint)
    {
        var key = $"{id}|{hint}";
        if (_resolveCache.TryGetValue(key, out var cached))
            return cached;

        PriceItem? found = null;
        if (_byId.TryGetValue(id, out var byId) && byId.HasPrice)
            found = byId;

        if (found is null && !string.IsNullOrWhiteSpace(hint))
        {
            var tokens = hint.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(Norm)
                .Where(t => t.Length >= 3)
                .ToArray();
            if (tokens.Length > 0)
            {
                found = Items.FirstOrDefault(i =>
                    i.HasPrice && tokens.Any(t => Norm(i.Name).Contains(t) || Norm(i.Subsection).Contains(t)));
                if (found is null)
                    found = Items.FirstOrDefault(i =>
                        i.HasPrice && tokens.Any(t => t.Contains(Norm(i.Name)) && Norm(i.Name).Length > 4));
            }
        }

        _resolveCache[key] = found;
        return found;
    }

    private static string Norm(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (var ch in s.ToLowerInvariant())
            if (char.IsLetterOrDigit(ch))
                sb.Append(ch);
        return sb.ToString();
    }

    public static PriceBook CreateDemo()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("FrameCalc.catalog.json")
            ?? throw new InvalidOperationException("Встроенный каталог не найден");
        using var reader = new StreamReader(stream, Encoding.UTF8);
        var dto = JsonSerializer.Deserialize<CatalogDto>(reader.ReadToEnd(),
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
            ?? throw new InvalidOperationException("Не удалось прочитать встроенный каталог");

        var book = new PriceBook();
        foreach (var i in dto.Items)
            book.Items.Add(new PriceItem
            {
                Id = i.Id,
                Section = i.Section,
                Subsection = i.Subsection,
                Name = i.Name,
                Type = i.Type,
                Unit = i.Unit,
                Min = i.Min,
                Base = i.Base,
                Max = i.Max,
                Status = i.Status,
                Basis = i.Basis,
                Comment = i.Comment,
                HiddenInSource = i.HiddenInSource
            });
        foreach (var b in dto.Benchmarks)
            book.Benchmarks.Add(new Benchmark
            {
                Name = b.Name, Area = b.Area, Min = b.Min, Base = b.Base, Max = b.Max,
                Note = b.Note, Source = b.Source
            });
        foreach (var s in dto.Sources)
            book.Sources.Add(new SourceInfo { Url = s.Url, Used = s.Used, Date = s.Date, Comment = s.Comment });
        book.SourceName = "Встроенный демо-прайс (калибровка по контрольным бюджетам)";
        book.Reindex();
        return book;
    }

    public static PriceBook Load(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        return Load(stream, Path.GetFileName(path));
    }

    /// <summary>Loads a price book from a stream (file, downloaded table or local cache).</summary>
    public static PriceBook Load(Stream stream, string fileName, string? sourceName = null)
    {
        var ext = Path.GetExtension(fileName).ToLowerInvariant();
        var book = new PriceBook { IsDemo = false, SourceName = sourceName ?? fileName };
        if (ext == ".csv" || ext == ".txt")
            LoadCsv(stream, book);
        else
            LoadXlsx(stream, book);

        if (!book.Items.Any(i => i.HasPrice))
        {
            if (book.Items.Count == 0)
                throw new InvalidOperationException("В таблице не найдены позиции. Проверьте заголовки колонок.");

            // В исходном примере цены скрыты ("цена скрыта"). Подставляем демо-оценки,
            // чтобы калькулятор всё равно работал, и честно помечаем источник.
            var demo = CreateDemo();
            Estimator.CalibrateDemo(demo);
            foreach (var item in book.Items)
            {
                var match = demo.Resolve(item.Id, item.Name);
                if (match is null) continue;
                item.Min = match.Min;
                item.Base = match.Base;
                item.Max = match.Max;
            }
            book.IsDemo = true;
            book.DemoScale = demo.DemoScale;
            book.SourceName = book.SourceName + " (цены скрыты → демо-оценки)";
        }

        foreach (var item in book.Items)
        {
            if (item.Max <= 0) item.Max = item.Base * 1.2m;
            if (item.Min <= 0) item.Min = item.Base * 0.85m;
        }
        book.Reindex();
        return book;
    }

    // Diagnostic helper to inspect parsing of an arbitrary workbook.
    public static string DebugTables(string path)
    {
        var report = new StringBuilder();
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var zip = new ZipArchive(fs, ZipArchiveMode.Read);
        var ns = XNamespace.Get("http://schemas.openxmlformats.org/spreadsheetml/2006/main");
        var relNs = XNamespace.Get("http://schemas.openxmlformats.org/officeDocument/2006/relationships");
        var pkgRelNs = XNamespace.Get("http://schemas.openxmlformats.org/package/2006/relationships");
        var shared = new List<string>();
        var se = zip.GetEntry("xl/sharedStrings.xml");
        if (se is not null)
        {
            using var s = se.Open();
            foreach (var si in XDocument.Load(s).Root!.Elements(ns + "si"))
                shared.Add(string.Concat(si.Descendants(ns + "t").Select(t => t.Value)));
        }
        var rels = new Dictionary<string, string>();
        var re = zip.GetEntry("xl/_rels/workbook.xml.rels");
        if (re is not null)
        {
            using var s = re.Open();
            foreach (var rel in XDocument.Load(s).Root!.Elements(pkgRelNs + "Relationship"))
                rels[(string?)rel.Attribute("Id") ?? ""] = ((string?)rel.Attribute("Target") ?? "").TrimStart('/');
        }
        using var wbs = zip.GetEntry("xl/workbook.xml")!.Open();
        foreach (var sheet in XDocument.Load(wbs).Root!.Element(ns + "sheets")!.Elements(ns + "sheet"))
        {
            var rid = (string?)sheet.Attribute(relNs + "id") ?? "";
            if (!rels.TryGetValue(rid, out var target)) { report.AppendLine($"SHEET {rid}: no rel"); continue; }
            if (!target.StartsWith("xl/", StringComparison.OrdinalIgnoreCase)) target = "xl/" + target;
            var entry = zip.GetEntry(target);
            if (entry is null) { report.AppendLine($"SHEET {rid}: no entry {target}"); continue; }
            using var s = entry.Open();
            var rows = ReadSheetRows(XDocument.Load(s), ns, shared);
            var price = ParseTable(rows, ColumnMaps.Price, out var hi, out var map);
            var bench = ParseTable(rows, ColumnMaps.Benchmark, out var bh, out var bmap);
            report.AppendLine($"SHEET '{sheet.Attribute("Name")?.Value}' rows={rows.Count} priceHeader={hi} priceCols={map.Count} priceRows={price.Count} benchHeader={bh} benchCols={bmap.Count} benchRows={bench.Count}");
            if (hi >= 0) report.AppendLine("  HEADER: " + string.Join(" | ", rows[hi].Values));
            if (hi >= 0 && price.Count > 0) report.AppendLine("  ROW1: " + string.Join(" | ", price[0].Values));
        }
        return report.ToString();
    }

    // ---------- XLSX (no external libraries) ----------
    private static void LoadXlsx(Stream stream, PriceBook book)
    {
        using var zip = new ZipArchive(stream, ZipArchiveMode.Read);
        var ns = XNamespace.Get("http://schemas.openxmlformats.org/spreadsheetml/2006/main");
        var relNs = XNamespace.Get("http://schemas.openxmlformats.org/officeDocument/2006/relationships");
        var pkgRelNs = XNamespace.Get("http://schemas.openxmlformats.org/package/2006/relationships");

        var shared = new List<string>();
        var sharedEntry = zip.GetEntry("xl/sharedStrings.xml");
        if (sharedEntry is not null)
        {
            using var s = sharedEntry.Open();
            var doc = XDocument.Load(s);
            foreach (var si in doc.Root!.Elements(ns + "si"))
                shared.Add(string.Concat(si.Descendants(ns + "t").Select(t => t.Value)));
        }

        var rels = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var relEntry = zip.GetEntry("xl/_rels/workbook.xml.rels");
        if (relEntry is not null)
        {
            using var s = relEntry.Open();
            var doc = XDocument.Load(s);
            foreach (var rel in doc.Root!.Elements(pkgRelNs + "Relationship"))
                rels[(string?)rel.Attribute("Id") ?? ""] = ((string?)rel.Attribute("Target") ?? "").TrimStart('/');
        }

        var wbEntry = zip.GetEntry("xl/workbook.xml") ?? throw new InvalidOperationException("Не найден xl/workbook.xml");
        XDocument wbDoc;
        using (var s = wbEntry.Open()) wbDoc = XDocument.Load(s);

        foreach (var sheet in wbDoc.Root!.Element(ns + "sheets")!.Elements(ns + "sheet"))
        {
            var name = (string?)sheet.Attribute("Name") ?? "";
            var rid = (string?)sheet.Attribute(relNs + "id") ?? "";
            if (!rels.TryGetValue(rid, out var target)) continue;
            if (!target.StartsWith("xl/", StringComparison.OrdinalIgnoreCase)) target = "xl/" + target;
            var entry = zip.GetEntry(target);
            if (entry is null) continue;

            XDocument sheetDoc;
            using (var s = entry.Open()) sheetDoc = XDocument.Load(s);
            var rows = ReadSheetRows(sheetDoc, ns, shared);

            var priceRows = ParseTable(rows, ColumnMaps.Price, out var headerIndex, out var priceMap);
            if (priceRows.Count > 0 && book.Items.Count == 0)
            {
                foreach (var r in priceRows)
                    book.Items.Add(MapPriceRow(r, priceMap));
                book.Sources.Add(new SourceInfo { Url = name, Used = "Основной прайс-лист", Date = DateTime.Now.ToString("dd.MM.yyyy") });
            }

            var benchRows = ParseTable(rows, ColumnMaps.Benchmark, out _, out var benchMap);
            if (benchRows.Count > 0 && book.Benchmarks.Count == 0)
            {
                foreach (var r in benchRows)
                {
                    var b = MapBenchmarkRow(r, benchMap);
                    if (b.Area > 0) book.Benchmarks.Add(b);
                }
            }
        }
    }

    private static List<Dictionary<string, string>> ReadSheetRows(XDocument doc, XNamespace ns, List<string> shared)
    {
        var rows = new List<Dictionary<string, string>>();
        foreach (var row in doc.Root!.Descendants(ns + "row"))
        {
            var cells = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var c in row.Elements(ns + "c"))
            {
                var reference = (string?)c.Attribute("r") ?? "";
                var letters = new string(reference.TakeWhile(char.IsLetter).ToArray()).ToUpperInvariant();
                if (letters.Length == 0) continue;
                var type = (string?)c.Attribute("t") ?? "";
                string value;
                if (type == "s")
                {
                    var idx = ParseInt(c.Element(ns + "v")?.Value);
                    value = idx >= 0 && idx < shared.Count ? shared[idx] : "";
                }
                else if (type == "inlineStr")
                    value = string.Concat(c.Descendants(ns + "t").Select(t => t.Value));
                else
                    value = c.Element(ns + "v")?.Value ?? "";
                cells[letters] = value;
            }
            if (cells.Count > 0) rows.Add(cells);
        }
        return rows;
    }

    // ---------- CSV ----------
    private static void LoadCsv(Stream stream, PriceBook book)
    {
        string[] lines;
        using (var reader = new StreamReader(stream, Encoding.UTF8, true))
            lines = reader.ReadToEnd().Split(new[] { "\r\n", "\n" }, StringSplitOptions.None);
        if (lines.Length == 0) return;
        var first = lines.First(l => !string.IsNullOrWhiteSpace(l));
        var delimiter = new[] { ';', '\t', ',', '|' }
            .OrderByDescending(d => first.Count(c => c == d)).First();

        var raw = lines.Where(l => !string.IsNullOrWhiteSpace(l)).Select(l => ParseCsvLine(l, delimiter)).ToList();
        if (raw.Count < 2) return;

        var header = raw[0].Select(Norm).ToArray();
        var map = BuildMap(header, ColumnMaps.Price);
        if (map.Count >= 3)
        {
            foreach (var cells in raw.Skip(1))
                book.Items.Add(MapPriceRow(CellsToDict(cells), map));
        }
        else
        {
            var bmap = BuildMap(header, ColumnMaps.Benchmark);
            foreach (var cells in raw.Skip(1))
            {
                var b = MapBenchmarkRow(CellsToDict(cells), bmap);
                if (b.Area > 0) book.Benchmarks.Add(b);
            }
        }
    }

    private static Dictionary<string, string> CellsToDict(List<string> cells)
    {
        var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < cells.Count; i++)
            d[ColumnName(i)] = cells[i];
        return d;
    }

    private static string ColumnName(int index)
    {
        var s = "";
        index++;
        while (index > 0)
        {
            index--;
            s = (char)('A' + index % 26) + s;
            index /= 26;
        }
        return s;
    }

    private static List<string> ParseCsvLine(string line, char delimiter)
    {
        var result = new List<string>();
        var sb = new StringBuilder();
        var quoted = false;
        for (var i = 0; i < line.Length; i++)
        {
            var ch = line[i];
            if (ch == '"')
            {
                if (quoted && i + 1 < line.Length && line[i + 1] == '"') { sb.Append('"'); i++; }
                else quoted = !quoted;
            }
            else if (ch == delimiter && !quoted) { result.Add(sb.ToString()); sb.Clear(); }
            else sb.Append(ch);
        }
        result.Add(sb.ToString());
        return result;
    }

    // ---------- table mapping ----------
    private static class ColumnMaps
    {
        public static readonly Dictionary<string, string[]> Price = new(StringComparer.OrdinalIgnoreCase)
        {
            ["id"] = new[] { "id", "номер", "n" },
            ["section"] = new[] { "раздел", "section", "категория", "group" },
            ["subsection"] = new[] { "подраздел", "subsection" },
            ["name"] = new[] { "наименованиепозиции", "наименование", "позиция", "название", "name", "item" },
            ["type"] = new[] { "типпозиции", "тип", "type" },
            ["unit"] = new[] { "единицаизмерения", "едизмерения", "единица", "ед", "unit" },
            ["min"] = new[] { "минимальнаяцена", "минцена", "minimumprice", "minprice", "min" },
            ["base"] = new[] { "базоваяцена", "база", "baseprice", "base", "средняяцена", "ценазам2" },
            ["max"] = new[] { "максимальнаяцена", "максцена", "maxprice", "max" },
            ["status"] = new[] { "статус", "status" },
            ["basis"] = new[] { "основаниецены", "основание", "источник", "basis", "source" },
            ["comment"] = new[] { "комментарий", "примечание", "comment", "note" }
        };

        public static readonly Dictionary<string, string[]> Benchmark = new(StringComparer.OrdinalIgnoreCase)
        {
            ["name"] = new[] { "сценарий", "scenario", "название", "name" },
            ["area"] = new[] { "площадьдомам", "площадь", "area", "м2", "м²" },
            ["min"] = new[] { "минимальнаястоимость", "min", "минимум" },
            ["base"] = new[] { "базоваястоимость", "base", "база", "средняястоимость" },
            ["max"] = new[] { "максимальнаястоимость", "max", "максимум" },
            ["note"] = new[] { "комплектация", "пояснение", "note", "comment", "комментарий" },
            ["source"] = new[] { "источник", "source", "url" }
        };
    }

    private static Dictionary<string, string> BuildMap(string[] header, Dictionary<string, string[]> aliases)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var normalized = header.Select(Norm).ToArray();

        // Exact matches first: "Минимальная цена" must not be mistaken for "Базовая цена".
        for (var i = 0; i < normalized.Length; i++)
            foreach (var (key, names) in aliases)
                if (!map.ContainsKey(key) && names.Any(n => normalized[i] == Norm(n)))
                    map[key] = ColumnName(i);

        for (var i = 0; i < normalized.Length; i++)
            foreach (var (key, names) in aliases)
                if (!map.ContainsKey(key) && names.Any(n => n.Length >= 3 && normalized[i].Contains(Norm(n))))
                    map[key] = ColumnName(i);

        return map;
    }

    private static List<Dictionary<string, string>> ParseTable(
        List<Dictionary<string, string>> rows,
        Dictionary<string, string[]> aliases,
        out int headerIndex,
        out Dictionary<string, string> map)
    {
        headerIndex = -1;
        map = new Dictionary<string, string>();
        var bestCount = 0;
        for (var i = 0; i < Math.Min(rows.Count, 15); i++)
        {
            var candidate = BuildMap(rows[i].Values.ToArray(), aliases);
            if (candidate.Count > bestCount) { bestCount = candidate.Count; map = candidate; headerIndex = i; }
        }
        if (headerIndex < 0 || map.Count < 3) return new List<Dictionary<string, string>>();
        return rows.Skip(headerIndex + 1).ToList();
    }

    private static PriceItem MapPriceRow(Dictionary<string, string> r, Dictionary<string, string> map)
    {
        string Get(string key) => map.TryGetValue(key, out var col) && r.TryGetValue(col, out var v) ? v.Trim() : "";
        var name = Get("name");
        var id = ParseInt(Get("id"));
        if (id < 0) id = Math.Abs(name.GetHashCode()) % 100000 + 1000;
        if (string.IsNullOrWhiteSpace(name)) name = "Позиция " + id;
        return new PriceItem
        {
            Id = id,
            Section = Get("section"),
            Subsection = Get("subsection"),
            Name = name,
            Type = Get("type"),
            Unit = Get("unit"),
            Base = ParseDecimal(Get("base")) ?? 0,
            Min = ParseDecimal(Get("min")) ?? 0,
            Max = ParseDecimal(Get("max")) ?? 0,
            Status = Get("status"),
            Basis = Get("basis"),
            Comment = Get("comment")
        };
    }

    private static Benchmark MapBenchmarkRow(Dictionary<string, string> r, Dictionary<string, string> map)
    {
        string Get(string key) => map.TryGetValue(key, out var col) && r.TryGetValue(col, out var v) ? v.Trim() : "";
        return new Benchmark
        {
            Name = Get("name"),
            Area = ParseDouble(Get("area")) ?? 0,
            Min = ParseDecimal(Get("min")) ?? 0,
            Base = ParseDecimal(Get("base")) ?? 0,
            Max = ParseDecimal(Get("max")) ?? 0,
            Note = Get("note"),
            Source = Get("source")
        };
    }

    private static int ParseInt(string? s)
        => int.TryParse(s?.Trim(), NumberStyles.Any, CultureInfo.InvariantCulture, out var v) ? v : -1;

    private static double? ParseDouble(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        var v = ParseDecimal(s);
        return v is null ? null : (double)v.Value;
    }

    private static decimal? ParseDecimal(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        var norm = s.Replace("\u00a0", "").Replace(" ", "").Replace("₽", "").Replace("руб.", "")
            .Replace(",", CultureInfo.InvariantCulture.NumberFormat.NumberDecimalSeparator);
        var sb = new StringBuilder();
        var dot = false;
        foreach (var ch in norm)
        {
            if (char.IsDigit(ch)) sb.Append(ch);
            else if ((ch == '.' || ch == ',') && !dot) { sb.Append('.'); dot = true; }
            else if (ch == '-' && sb.Length == 0) sb.Append('-');
            else break;
        }
        return decimal.TryParse(sb.ToString(), NumberStyles.Any, CultureInfo.InvariantCulture, out var v) ? v : null;
    }

    private sealed class CatalogDto
    {
        public string Title { get; set; } = "";
        public string SourceFile { get; set; } = "";
        public List<ItemDto> Items { get; set; } = new();
        public List<BenchmarkDto> Benchmarks { get; set; } = new();
        public List<SourceDto> Sources { get; set; } = new();
    }
    private sealed class ItemDto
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
    }
    private sealed class BenchmarkDto
    {
        public string Name { get; set; } = "";
        public double Area { get; set; }
        public decimal Min { get; set; }
        public decimal Base { get; set; }
        public decimal Max { get; set; }
        public string Note { get; set; } = "";
        public string Source { get; set; } = "";
    }
    private sealed class SourceDto
    {
        public string Url { get; set; } = "";
        public string Used { get; set; } = "";
        public string Date { get; set; } = "";
        public string Comment { get; set; } = "";
    }
}

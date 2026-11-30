using System.Globalization;

namespace FrameCalc;

/// <summary>Turns client wishes into a detailed estimate using the loaded price catalog.</summary>
public static class Estimator
{
    private static readonly CultureInfo Ru = CultureInfo.GetCultureInfo("ru-RU");

    public static EstimateResult Build(ProjectConfig cfg, PriceBook book, PriceMode mode)
    {
        var result = new EstimateResult { Mode = mode };
        var warnings = new HashSet<string>();
        var area = Math.Max(10, cfg.Num("Area"));
        var twoFloors = cfg.Text("Floors").Contains("2") || cfg.Text("Floors").Contains("двух");
        var footprint = twoFloors ? area / 2 : area;
        var perimeter = 4 * Math.Sqrt(footprint) * 1.08;
        var wallHeight = twoFloors ? 6.0 : 3.0;
        var facadeArea = perimeter * wallHeight;
        var roofArea = footprint * cfg.Num("RoofFactor") / 100 * (twoFloors ? 1.05 : 1);
        var internalWall = cfg.Num("InternalWalls") * area / 120;
        var floorArea = area;
        var thickness = FirstNumber(cfg.Text("InsulationThickness"), 200);
        var floorThickness = FirstNumber(cfg.Text("FloorInsulation"), 150);
        var wallRoofVolume = (facadeArea + roofArea) * thickness / 1000;
        var floorVolume = area * floorThickness / 1000;
        var scale = book.IsDemo ? book.DemoScale : 1m;

        void Add(int id, double qty, string? note = null)
        {
            if (qty <= 0) return;
            var item = book.Resolve(id, Hints.GetValueOrDefault(id, ""));
            if (item is null)
            {
                warnings.Add($"Не найдена цена: {Hints.GetValueOrDefault(id, id.ToString())}");
                return;
            }
            var price = item.Price(mode);
            if (book.IsDemo && !item.IsPercent) price *= scale;
            if (price <= 0)
            {
                warnings.Add("Нет цены: " + item.Name);
                return;
            }
            result.Lines.Add(new EstimateLine
            {
                Id = id,
                Section = item.Section,
                SectionShort = item.SectionShort,
                Subsection = item.Subsection,
                Name = item.Name,
                Unit = item.Unit,
                Qty = (decimal)Math.Round(qty, 2),
                UnitPrice = price,
                Total = Math.Round((decimal)qty * price, 0),
                Source = book.IsDemo ? "демо" : "прайс",
                Comment = note ?? item.Comment,
                IsDemo = book.IsDemo
            });
        }

        // 1. Подготовка
        Add(1, cfg.Flag("Topography") ? 1 : 0);
        Add(2, cfg.Flag("Geology") ? 1 : 0);
        Add(3, cfg.Flag("IndividualProject") ? 0 : 1);
        Add(4, cfg.Flag("IndividualProject") ? 1 : 0);
        Add(5, cfg.Flag("EngineeringProject") ? 1 : 0);
        Add(6, cfg.Num("ClearingArea"));
        Add(7, cfg.Num("Trees"));
        Add(8, cfg.Num("Containers"));
        Add(9, cfg.Flag("TempPower") ? 1 : 0);
        Add(10, cfg.Flag("Welfare") ? 2 : 0);
        Add(11, cfg.Flag("TempToilet") ? 3 : 0);

        // 2. Земляные работы
        var foundation = cfg.Text("Foundation");
        var slab = foundation.Contains("плит") || foundation.Contains("УШП") || foundation.Contains("шведск");
        var earthworks = slab ? cfg.Num("Area") : cfg.Num("Earthworks") * 12;
        Add(12, earthworks);
        Add(13, slab ? foundation.Contains("УШП") || foundation.Contains("шведск") ? area : 0 : 0);
        Add(14, slab ? foundation.Contains("УШП") || foundation.Contains("шведск") ? area : 0 : 0);
        Add(15, slab && cfg.Flag("SandCushion") ? area : 0);
        Add(16, slab && cfg.Flag("GravelCushion") ? area : 0);
        Add(17, slab ? 2 : (foundation.Contains("Свайно") ? 1 : 1));
        Add(18, slab ? 2 : 0);

        // 3. Фундамент
        var pileCount = Math.Max(12, Math.Ceiling(perimeter / 1.75) * (twoFloors ? 1 : 1));
        if (foundation.Contains("89")) Add(19, pileCount);
        else if (foundation.Contains("133")) Add(21, pileCount);
        else if (foundation.Contains("108")) Add(20, pileCount);
        else if (foundation.Contains("ЖБ")) Add(area <= 110 ? 23 : 24, 1);
        else if (foundation.Contains("УШП") || foundation.Contains("шведск")) Add(27, area);
        else Add(25, area); // монолитная плита
        if (foundation.Contains("Свайно")) Add(22, perimeter);
        if (slab)
        {
            Add(28, area);
            Add(29, perimeter * 0.8);
        }
        Add(30, cfg.Num("BlindArea"));
        Add(31, cfg.Flag("Drainage") ? perimeter : 0);

        // 4. Каркас
        Add(32, area * (twoFloors ? 0.13 : 0.11));
        Add(33, area * 0.035);
        Add(35, (facadeArea + internalWall * 0.2) / 3.125);
        Add(36, floorArea / 3.125);
        Add(38, area / 120);
        Add(39, area / 120);
        Add(40, area);
        Add(41, internalWall);
        Add(42, roofArea + facadeArea * 0.35);
        Add(43, cfg.Flag("QuickDeck") ? floorArea : 0);

        // 5. Утепление
        var ecovata = cfg.Text("InsulationMaterial").Contains("Эковат");
        if (ecovata)
        {
            Add(46, wallRoofVolume + floorVolume);
            Add(47, area / 120);
        }
        else
        {
            Add(44, wallRoofVolume);
            Add(45, floorVolume);
        }
        Add(48, facadeArea + floorArea);
        Add(49, roofArea + facadeArea);
        Add(50, Math.Max(2, Math.Ceiling((perimeter * 2 + area / 6) / 20)));
        Add(thickness >= 180 ? 53 : thickness >= 90 ? 52 : 51, facadeArea + roofArea);
        Add(54, facadeArea + floorArea);
        Add(55, roofArea + facadeArea);

        // 6. Кровля
        if (cfg.Flag("RoofPackage"))
        {
            Add(69, area / 120);
            if (cfg.Flag("Gutters")) { Add(65, perimeter); Add(66, perimeter); }
        }
        else
        {
            var roof = cfg.Text("RoofType");
            Add(56, roofArea);
            if (thickness >= 150) Add(57, roofArea);
            if (roof.Contains("Профнастил")) Add(58, roofArea);
            else if (roof.Contains("гибкая") || roof.Contains("черепица") && roof.Contains("гиб")) Add(60, roofArea);
            else Add(59, roofArea);
            Add(roof.Contains("гибкая") ? 62 : 61, roofArea);
            Add(63, perimeter * 0.5);
            Add(64, perimeter);
            if (cfg.Flag("Gutters")) { Add(65, perimeter); Add(66, perimeter); }
            if (cfg.Flag("SnowGuards")) Add(67, Math.Max(4, Math.Ceiling(perimeter / 4)));
        }

        // 7. Фасад
        var facade = cfg.Text("Facade");
        if (facade.Contains("Винил")) Add(70, facadeArea);
        else if (facade.Contains("Фиброцемент")) Add(71, facadeArea);
        else if (facade.Contains("Штукатур")) Add(73, facadeArea);
        else Add(72, facadeArea);
        if (cfg.Flag("FacadeTrim")) Add(77, perimeter * 0.6);

        // 8. Окна и двери
        if (cfg.Flag("WindowsPackage"))
        {
            Add(83, area / 120);
        }
        else
        {
            Add(78, cfg.Num("WindowArea"));
            Add(79, area / 120);
            Add(80, cfg.Num("EntranceDoors"));
            Add(81, cfg.Num("TerraceDoors"));
            Add(82, cfg.Num("InteriorDoors"));
        }

        // 9. Внутренняя отделка
        if (cfg.Flag("DetailedFinish"))
        {
            var drywall = internalWall * 0.7;
            Add(84, drywall);
            Add(85, drywall);
            Add(86, drywall);
            Add(87, drywall);
            Add(88, floorArea * 0.72);
            Add(89, floorArea * 0.72);
            var wet = cfg.Num("Bathrooms") * 6;
            Add(90, wet);
            Add(91, wet);
            Add(92, wet);
            Add(94, perimeter * 0.8);
        }
        else
        {
            var finish = cfg.Text("Finish");
            if (finish.Contains("Премиаль")) Add(97, area);
            else if (finish.Contains("Средний")) Add(96, area);
            else if (finish.Contains("Базов")) Add(95, area);
        }
        if (cfg.Flag("StretchCeiling")) Add(93, area * 0.8);

        // 10. Электрика
        if (cfg.Flag("DetailedEngineering"))
        {
            Add(98, area / 120);
            Add(99, area / 120);
            Add(100, area / 120);
            Add(101, area / 120);
        }
        else Add(102, area / 120);
        Add(103, cfg.Flag("TechConnection") ? 1 : 0);

        // 11. Отопление
        var heating = cfg.Text("Heating");
        var detailed = cfg.Flag("DetailedEngineering");
        if (heating.Contains("Газов"))
        {
            if (detailed)
            {
                Add(104, 1);
                Add(105, area / 120);
                Add(106, area / 120);
                Add(107, 1);
                Add(108, area / 120);
            }
            else Add(109, area / 120);
        }
        else if (heating.Contains("Электрич"))
        {
            if (detailed)
            {
                Add(110, 1);
                Add(111, area / 120);
                Add(112, area / 120);
            }
            else Add(113, area / 120);
        }
        else if (heating.Contains("насос"))
        {
            if (detailed)
            {
                Add(114, 1);
                Add(115, 1);
                Add(116, 1);
            }
            else Add(117, area / 120);
        }

        // 12. Вода и канализация
        if (!detailed) Add(124, area / 120);
        else { Add(120, area / 120); Add(121, area / 120); }
        Add(118, cfg.Flag("Well") ? 1 : 0);
        Add(119, cfg.Flag("Filtration") ? 1 : 0);
        Add(122, cfg.Flag("Septic") ? 1 : 0);
        Add(123, cfg.Num("Bathrooms"));

        // 13. Вентиляция
        Add(125, area / 120);
        if (cfg.Text("Ventilation").Contains("рекуперац"))
        {
            if (detailed) { Add(126, 1); Add(127, 1); Add(128, 1); }
            else Add(129, area / 120);
        }

        // 14. Дополнительные конструкции
        Add(130, cfg.Num("Terrace"));
        Add(131, cfg.Flag("Porch") ? 1 : 0);
        Add(132, cfg.Num("Balcony"));
        Add(133, cfg.Num("Carport"));
        Add(134, cfg.Flag("Rainwater") ? perimeter : 0);
        Add(135, cfg.Num("Grading"));

        // 15. Логистика, накладные, резерв
        Add(136, cfg.Num("DeliveryTrips"));
        Add(137, cfg.Num("Manipulator"));
        Add(138, cfg.Num("Crane"));
        Add(141, cfg.Flag("Cleaning") ? 1 : 0);

        var subtotal = result.Lines.Sum(l => l.Total);
        result.Subtotal = subtotal;

        AddPercent(139, cfg.Num("OverheadPercent"), subtotal);
        if (cfg.Flag("Supervision")) AddPercent(140, Hints.ContainsKey(140) ? 2 : 2, subtotal);
        var beforeReserve = result.Lines.Sum(l => l.Total);
        AddPercent(142, cfg.Num("ReservePercent"), beforeReserve);

        void AddPercent(int id, double percent, decimal qty)
        {
            if (percent <= 0 || qty <= 0) return;
            var item = book.Resolve(id, Hints.GetValueOrDefault(id, ""));
            if (item is null) return;
            // Процент из параметров проекта имеет приоритет над значением в прайсе.
            result.Lines.Add(new EstimateLine
            {
                Id = id,
                Section = item.Section,
                SectionShort = item.SectionShort,
                Subsection = item.Subsection,
                Name = item.Name + $" ({percent:N1}%)",
                Unit = item.Unit,
                Qty = qty,
                UnitPrice = (decimal)percent,
                Total = Math.Round(qty * (decimal)percent / 100m, 0),
                Source = book.IsDemo ? "демо" : "прайс",
                IsPercent = true,
                IsDemo = book.IsDemo,
                Comment = "Начисляется процентом от сметы"
            });
        }

        result.Warnings.AddRange(warnings);
        result.Total = result.Lines.Sum(l => l.Total);

        // prices min/max scenario
        decimal SumFor(PriceMode m)
        {
            decimal sum = 0;
            foreach (var line in result.Lines)
            {
                if (line.IsPercent)
                {
                    var pctLine = result.Lines.FirstOrDefault(l => l.Id == line.Id);
                    var pct = pctLine is null ? 0 : pctLine.UnitPrice;
                    sum += Math.Round(sum * pct / 100m, 0);
                    continue;
                }
                var item = book.Resolve(line.Id, Hints.GetValueOrDefault(line.Id, ""));
                if (item is null) { sum += line.Total; continue; }
                var price = item.Price(m);
                if (book.IsDemo && !item.IsPercent) price *= scale;
                sum += Math.Round(line.Qty * price, 0);
            }
            return sum;
        }
        result.MinTotal = mode == PriceMode.Min ? result.Total : SumFor(PriceMode.Min);
        result.MaxTotal = mode == PriceMode.Max ? result.Total : SumFor(PriceMode.Max);

        result.PerM2 = result.Total / (decimal)area;
        result.Sections = result.Lines
            .GroupBy(l => l.Section)
            .Select(g => new SectionSummary
            {
                Section = g.Key,
                ShortName = g.First().SectionShort,
                Total = g.Sum(l => l.Total),
                Share = result.Total > 0 ? (double)(g.Sum(l => l.Total) / result.Total) : 0
            })
            .OrderByDescending(s => s.Total)
            .ToList();

        return result;
    }

    /// <summary>Calibrate demo prices so the reference 120 m2 house matches the control budget.</summary>
    public static void CalibrateDemo(PriceBook book)
    {
        var cfg = new ProjectConfig();
        foreach (var (key, value) in ProjectConfig.Defaults) cfg[key] = value;
        cfg["ProjectName"] = "Калибровка";
        var raw = Build(cfg, book, PriceMode.Base);
        if (raw.Subtotal <= 0) return;
        var target = book.Benchmarks.FirstOrDefault(b => Math.Abs(b.Area - 120) < 1)?.Base ?? 6_000_000m;
        book.DemoScale = Math.Round(target / raw.Total, 4);
    }

    public static BenchmarkRange RangeForArea(PriceBook book, double area)
    {
        var benchmarks = book.Benchmarks.Where(b => b.Area > 0).OrderBy(b => b.Area).ToList();
        if (benchmarks.Count == 0)
            return new BenchmarkRange { Min = 42_000m * (decimal)area, Base = 52_000m * (decimal)area, Max = 70_000m * (decimal)area, MinPerM2 = 42000, MaxPerM2 = 70000 };

        Benchmark left = benchmarks[0], right = benchmarks[0];
        for (var i = 0; i < benchmarks.Count - 1; i++)
        {
            if (area >= benchmarks[i].Area && area <= benchmarks[i + 1].Area)
            {
                left = benchmarks[i]; right = benchmarks[i + 1];
                break;
            }
        }
        if (area > benchmarks[^1].Area) left = right = benchmarks[^1];
        if (area < benchmarks[0].Area) left = right = benchmarks[0];

        double t = Math.Abs(right.Area - left.Area) < 0.01 ? 0 : (area - left.Area) / (right.Area - left.Area);
        t = Math.Clamp(t, 0, 1);
        decimal Lerp(decimal a, decimal b) => a + (b - a) * (decimal)t;
        var minPerM2 = Lerp(left.Min / (decimal)left.Area, right.Min / (decimal)right.Area);
        var basePerM2 = Lerp(left.Base / (decimal)left.Area, right.Base / (decimal)right.Area);
        var maxPerM2 = Lerp(left.Max / (decimal)left.Area, right.Max / (decimal)right.Area);
        return new BenchmarkRange
        {
            Min = minPerM2 * (decimal)area,
            Base = basePerM2 * (decimal)area,
            Max = maxPerM2 * (decimal)area,
            MinPerM2 = (double)minPerM2,
            MaxPerM2 = (double)maxPerM2,
            Label = Math.Abs(left.Area - right.Area) < 0.01
                ? left.Name
                : $"{left.Name} → {right.Name}"
        };
    }

    private static double FirstNumber(string text, double fallback)
    {
        var sb = new System.Text.StringBuilder();
        var found = false;
        foreach (var ch in text)
        {
            if (char.IsDigit(ch)) { sb.Append(ch); found = true; }
            else if (found) break;
        }
        return found && double.TryParse(sb.ToString(), NumberStyles.Any, CultureInfo.InvariantCulture, out var v) ? v : fallback;
    }

    private static readonly Dictionary<int, string> Hints = new()
    {
        [1] = "Топографическая съёмка", [2] = "Инженерно-геологические изыскания",
        [3] = "Типовой архитектурный проект", [4] = "Индивидуальный архитектурно-конструктивный проект",
        [5] = "Проект инженерных систем", [6] = "Расчистка участка", [7] = "Корчевание дерева",
        [8] = "Вывоз мусора", [9] = "Временное электроснабжение", [10] = "Бытовка для бригады",
        [11] = "Временный туалет",
        [12] = "Выемка грунта вручную", [13] = "Укладка геотекстиля", [14] = "Геотекстиль|Геотекстиль",
        [15] = "Песчаная подушка", [16] = "Щебёночная подушка", [17] = "Экскаватор-погрузчик",
        [18] = "Виброплита",
        [19] = "Винтовая свая 89", [20] = "Винтовая свая 108", [21] = "Винтовая свая 133",
        [22] = "Обвязка свай брусом", [23] = "ЖБ сваях для дома около 79", [24] = "ЖБ сваях для дома около 154",
        [25] = "Монолитная плита 200|Монолитная плита под ключ", [26] = "Монолитная плита для дома 150",
        [27] = "Утеплённая шведская плита", [28] = "Гидроизоляция поверхности плиты",
        [29] = "Утепление фундамента XPS", [30] = "Бетонная утеплённая отмостка", [31] = "Кольцевой дренаж",
        [32] = "Сухая строганая доска", [33] = "Обрешётка и контробрешётка",
        [34] = "ОСП-3, 9 мм", [35] = "ОСП-3, 12 мм", [36] = "ОСП-3, 18 мм", [37] = "ОСП-3, 22 мм",
        [38] = "Конструкционный крепёж", [39] = "Антисептик и антипирен", [40] = "Сборка силового каркаса",
        [41] = "Монтаж силового каркаса внутренних стен", [42] = "Монтаж контробрешётки",
        [43] = "QuickDeck",
        [44] = "Базальтовая вата для стен", [45] = "Базальтовая вата повышенной плотности",
        [46] = "Эковата для задувки", [47] = "Задувка эковаты",
        [48] = "Пароизоляционная мембрана", [49] = "Ветрозащитная мембрана", [50] = "Герметизирующая монтажная лента",
        [51] = "Монтаж утеплителя 50 мм", [52] = "Монтаж утеплителя 100 мм", [53] = "Монтаж утеплителя 200 мм",
        [54] = "Монтаж пароизоляции", [55] = "Монтаж ветрозащиты",
        [56] = "Монтаж стропильной системы", [57] = "Дополнительная обрешётка утепления",
        [58] = "Профнастил", [59] = "Металлочерепица|Монтаж металлочерепицы", [60] = "Гибкая черепица",
        [61] = "Монтаж металлочерепицы", [62] = "Монтаж мягкой кровли",
        [63] = "Монтаж коньков и карнизов", [64] = "Монтаж капельников", [65] = "Водосточная система",
        [66] = "Монтаж водосточной системы", [67] = "Трубчатый снегозадержатель",
        [68] = "Точечный снегозадержатель", [69] = "Кровля полностью",
        [70] = "Виниловый сайдинг с монтажом", [71] = "Фиброцементный сайдинг с монтажом",
        [72] = "Имитация бруса с монтажом", [73] = "Штукатурный фасад",
        [74] = "Подготовка имитации бруса", [75] = "Окраска имитации бруса", [76] = "Монтаж имитации бруса",
        [77] = "Монтаж галтелей",
        [78] = "ПВХ-окно", [79] = "Тёплый монтаж окон", [80] = "Входная дверь с терморазрывом",
        [81] = "Балконная или террасная дверь", [82] = "Межкомнатная дверь", [83] = "Окна и двери для дома",
        [84] = "Монтаж гипсокартона", [85] = "Гипсокартон с профилем", [86] = "Шпаклёвка и подготовка стен",
        [87] = "Покраска стен", [88] = "Ламинат с подложкой", [89] = "Монтаж ламината",
        [90] = "Керамическая плитка", [91] = "Укладка плитки", [92] = "Обмазочная гидроизоляция",
        [93] = "Натяжной потолок", [94] = "Плинтус с монтажом",
        [95] = "Базовая внутренняя отделка", [96] = "Внутренняя отделка среднего уровня",
        [97] = "Премиальная внутренняя отделка",
        [98] = "Распределительный щит", [99] = "Кабельная продукция", [100] = "Розетки, выключатели",
        [101] = "Работы по внутренней электрике", [102] = "Внутренняя электрика полностью",
        [103] = "Технологическое присоединение",
        [104] = "Газовый котёл", [105] = "Радиаторы", [106] = "Трубы и фитинги отопления",
        [107] = "Дымоход", [108] = "Монтаж газового отопления", [109] = "Газовое отопление без газификации",
        [110] = "Электрический котёл", [111] = "Радиаторы или тёплые полы", [112] = "Монтаж электрического отопления",
        [113] = "Электрическое отопление полностью", [114] = "Тепловой насос воздух", [115] = "Монтаж теплового насоса",
        [116] = "Система распределения тепла", [117] = "Тепловой насос с системой отопления полностью",
        [118] = "Скважина на воду", [119] = "Система фильтрации", [120] = "Внутренняя разводка водоснабжения",
        [121] = "Внутренняя разводка канализации", [122] = "Септик или станция", [123] = "Базовый комплект сантехники",
        [124] = "Водоснабжение и канализация полностью",
        [125] = "Приточные клапаны", [126] = "Приточно-вытяжная установка", [127] = "Воздуховоды, решётки",
        [128] = "Монтаж приточно-вытяжной вентиляции", [129] = "Вентиляция с рекуперацией полностью",
        [130] = "Терраса на каркасе", [131] = "Крыльцо с навесом", [132] = "Балкон каркасный",
        [133] = "Навес для автомобиля", [134] = "Ливневая канализация", [135] = "Черновое выравнивание участка",
        [136] = "Доставка пиломатериалов", [137] = "Манипулятор", [138] = "Автокран",
        [139] = "Доставка и накладные", [140] = "Независимый технический надзор",
        [141] = "Финальная уборка", [142] = "Резерв на непредвиденные расходы"
    };
}

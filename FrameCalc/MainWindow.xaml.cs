using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Navigation;
using System.Windows.Threading;
using Microsoft.Win32;

namespace FrameCalc;

public partial class MainWindow : Window
{
    private static readonly CultureInfo Ru = CultureInfo.GetCultureInfo("ru-RU");
    private readonly ProjectConfig _cfg = new();
    private readonly DispatcherTimer _recalcTimer = new() { Interval = TimeSpan.FromMilliseconds(90) };
    private PriceBook _book;
    private EstimateResult _estimate;
    private SyncSnapshot? _syncSnapshot;
    private bool _syncing;
    private string _page = "Params";
    private string _paramFilter = "Все";
    private string _estimateFilter = "Все";
    private string _priceFilter = "Все";
    private readonly Dictionary<string, UIElement> _paramGroups = new();
    private Storyboard? _spinner;

    private const string SearchPlaceholder = "🔍  Поиск по позициям...";

    public MainWindow()
    {
        InitializeComponent();

        _syncSnapshot = RemotePriceSync.LoadSnapshot();
        if (RemotePriceSync.TryLoadCachedBook(out var cachedBook, out _))
        {
            _book = cachedBook;
            _syncSnapshot ??= new SyncSnapshot
            {
                FetchedAt = cachedBook.LoadedAt,
                ItemCount = cachedBook.Items.Count,
                PricedCount = cachedBook.PricedCount,
                FirstSync = true
            };
        }
        else
        {
            _book = PriceBook.CreateDemo();
            Estimator.CalibrateDemo(_book);
        }
        _estimate = Estimator.Build(_cfg, _book, PriceMode.Base);

        DataContext = _cfg;
        ProjectNameBox.Text = _cfg.Text("ProjectName");
        EstimateSearch.Text = SearchPlaceholder;
        EstimateSearch.Foreground = new SolidColorBrush(Color.FromRgb(0x7E, 0x8B, 0xA0));
        PriceSearch.Text = SearchPlaceholder;
        PriceSearch.Foreground = new SolidColorBrush(Color.FromRgb(0x7E, 0x8B, 0xA0));

        _recalcTimer.Tick += (_, _) => { _recalcTimer.Stop(); Recalculate(); };
        _cfg.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == "ProjectName") return;
            _recalcTimer.Stop();
            _recalcTimer.Start();
        };

        BuildParameterUi();
        BuildChips();
        UpdatePriceGrid();
        UpdatePriceInfo();
        UpdateSyncLog();
        Recalculate();
        ShowToast(_book.IsRemote
            ? "Загружена сохранённая копия из Яндекс Диска. Нажмите «Обновить данные» для сверки с таблицей."
            : "Готово. Встроены демо-цены — нажмите «Обновить данные», чтобы загрузить прайс из Яндекс Диска.", true);
    }

    // ===================== UI generation =====================

    private enum Kind { Slider, Combo, Toggle }
    private sealed record ParamSpec(string Key, string Title, string Hint, Kind Kind,
        string[]? Options = null, double Min = 0, double Max = 100, double Step = 1, string Unit = "");
    private sealed record SectionSpec(string Key, string Title, string Icon, ParamSpec[] Params);

    private static readonly SectionSpec[] Sections =
    {
        new("object", "Объект и участок", "⌂", new[]
        {
            new ParamSpec("Area","Площадь дома","Общая площадь по проекту, м²",Kind.Slider,Min:40,Max:300,Step:1,Unit:"м²"),
            new ParamSpec("Floors","Этажность","Влияет на периметр, каркас и отопление",Kind.Combo,new[]{"Один этаж","Два этажа"}),
            new ParamSpec("Rooms","Комнаты","Для расчёта внутренних дверей",Kind.Slider,Min:1,Max:10,Step:1,Unit:"шт."),
            new ParamSpec("Bathrooms","Санузлы","Плитка, сантехника, гидроизоляция",Kind.Slider,Min:1,Max:5,Step:1,Unit:"шт."),
            new ParamSpec("SiteArea","Площадь участка","Для выравнивания после стройки",Kind.Slider,Min:100,Max:2000,Step:50,Unit:"м²"),
            new ParamSpec("Topography","Топографическая съёмка","Обязательный этап подготовке",Kind.Toggle),
            new ParamSpec("Geology","Геологические изыскания","Обычно 2–3 скважины",Kind.Toggle),
            new ParamSpec("IndividualProject","Индивидуальный проект","Вместо типового архитектурного",Kind.Toggle),
            new ParamSpec("EngineeringProject","Проект инженерных систем","Электрика, отопление, вода, вентиляция",Kind.Toggle),
            new ParamSpec("ClearingArea","Расчистка участка","Площадь работ",Kind.Slider,Min:0,Max:1000,Step:10,Unit:"м²"),
            new ParamSpec("Trees","Корчевание деревьев","С пнём",Kind.Slider,Min:0,Max:30,Step:1,Unit:"шт."),
            new ParamSpec("Containers","Вывоз мусора","Контейнеры 8–27 м³",Kind.Slider,Min:0,Max:10,Step:1,Unit:"шт."),
            new ParamSpec("TempPower","Временное электроснабжение","Щит, кабель, заземление",Kind.Toggle),
            new ParamSpec("Welfare","Бытовка для бригады","На 2 месяца",Kind.Toggle),
            new ParamSpec("TempToilet","Временный туалет","На 3 месяца",Kind.Toggle)
        }),
        new("foundation", "Фундамент и земляные", "▤", new[]
        {
            new ParamSpec("Foundation","Тип фундамента","Свайный, ЖБ сваи, плита или УШП",Kind.Combo,
                new[]{"Свайно-винтовой 89 мм","Свайно-винтовой 108 мм","Свайно-винтовой 133 мм","ЖБ сваи","Монолитная плита","УШП (шведская плита)"}),
            new ParamSpec("Earthworks","Выемка грунта","Условная единица: 1 = 12 м²",Kind.Slider,Min:0,Max:12,Step:1,Unit:"ед."),
            new ParamSpec("SandCushion","Песчаная подушка","Для плитного фундамента",Kind.Toggle),
            new ParamSpec("GravelCushion","Щёбёночная подушка","Альтернатива песчаной",Kind.Toggle),
            new ParamSpec("BlindArea","Отмостка","Площадь вокруг дома",Kind.Slider,Min:0,Max:150,Step:5,Unit:"м²"),
            new ParamSpec("Drainage","Кольцевой дренаж","Вокруг периметра дома",Kind.Toggle)
        }),
        new("frame", "Каркас и утепление", "▥", new[]
        {
            new ParamSpec("InsulationThickness","Утепление стен и кровли","Толщина слоя",Kind.Combo,new[]{"100 мм","150 мм","200 мм","250 мм"}),
            new ParamSpec("FloorInsulation","Утепление пола","Толщина слоя",Kind.Combo,new[]{"100 мм","150 мм","200 мм"}),
            new ParamSpec("InsulationMaterial","Материал утеплителя","Базальт или эковата",Kind.Combo,new[]{"Базальтовая вата","Эковата"}),
            new ParamSpec("InternalWalls","Внутренние стены","Площадь для расчёта (база 120 м²)",Kind.Slider,Min:15,Max:120,Step:5,Unit:"м²"),
            new ParamSpec("QuickDeck","Плиты QuickDeck 22 мм","Дополнительный настил пола",Kind.Toggle)
        }),
        new("roof", "Кровля", "◭", new[]
        {
            new ParamSpec("RoofType","Покрытие кровли","Материал и монтаж",Kind.Combo,
                new[]{"Металлочерепица","Профнастил","Гибкая черепица"}),
            new ParamSpec("RoofFactor","Коэффициент кровли","Уклоны и свесы, % к площади",Kind.Slider,Min:110,Max:160,Step:5,Unit:"%"),
            new ParamSpec("RoofPackage","Кровля комплектом","Вместо подробного расчёта",Kind.Toggle),
            new ParamSpec("Gutters","Водосточная система","Материал и монтаж",Kind.Toggle),
            new ParamSpec("SnowGuards","Снегозадержание","По климатической зоне",Kind.Toggle)
        }),
        new("facade", "Фасад, окна и двери", "▧", new[]
        {
            new ParamSpec("Facade","Материал фасада","Материал и монтаж",Kind.Combo,
                new[]{"Имитация бруса","Виниловый сайдинг","Фиброцемент","Штукатурка"}),
            new ParamSpec("FacadeTrim","Галтели и примыкания","Углы и стыки фасада",Kind.Toggle),
            new ParamSpec("WindowArea","Площадь остекления","Энергосберегающие стеклопакеты",Kind.Slider,Min:6,Max:70,Step:1,Unit:"м²"),
            new ParamSpec("EntranceDoors","Входные двери","С терморазрывом",Kind.Slider,Min:1,Max:4,Step:1,Unit:"шт."),
            new ParamSpec("TerraceDoors","Террасные двери","Балконные / раздвижные",Kind.Slider,Min:0,Max:4,Step:1,Unit:"шт."),
            new ParamSpec("InteriorDoors","Межкомнатные двери","С коробкой и фурнитурой",Kind.Slider,Min:0,Max:12,Step:1,Unit:"шт."),
            new ParamSpec("WindowsPackage","Окна и двери комплектом","Вместо подробного расчёта",Kind.Toggle)
        }),
        new("finish", "Отделка и инженерия", "✧", new[]
        {
            new ParamSpec("Finish","Уровень отделки","Пакетная отделка дома",Kind.Combo,
                new[]{"Без отделки","Базовый уровень","Средний уровень","Премиальная отделка"}),
            new ParamSpec("DetailedFinish","Детальная отделка","ГКЛ, плитка, ламинат по позициям",Kind.Toggle),
            new ParamSpec("StretchCeiling","Натяжные потолки","Дополнительная опция",Kind.Toggle),
            new ParamSpec("DetailedEngineering","Инженерия по позициям","Щит, кабель, радиаторы и т.д.",Kind.Toggle),
            new ParamSpec("TechConnection","Техприсоединение 15 кВт","Зависит от сетевой организации",Kind.Toggle),
            new ParamSpec("Heating","Отопление","Система полностью",Kind.Combo,
                new[]{"Газовое","Электрическое","Тепловой насос","Без отопления"}),
            new ParamSpec("Well","Скважина на воду","Глубина влияет на цену",Kind.Toggle),
            new ParamSpec("Septic","Септик / станция очистки","Автономная канализация",Kind.Toggle),
            new ParamSpec("Filtration","Фильтрация воды","Система водоподготовки",Kind.Toggle),
            new ParamSpec("Ventilation","Вентиляция","Естественная или с рекуперацией",Kind.Combo,new[]{"Естественная","С рекуперацией"})
        }),
        new("extra", "Дополнения и логистика", "＋", new[]
        {
            new ParamSpec("Terrace","Терраса","Площадь каркасной террасы",Kind.Slider,Min:0,Max:100,Step:2,Unit:"м²"),
            new ParamSpec("Porch","Крыльцо с навесом","Комплект",Kind.Toggle),
            new ParamSpec("Balcony","Балкон","Площадь",Kind.Slider,Min:0,Max:40,Step:1,Unit:"м²"),
            new ParamSpec("Carport","Навес для автомобиля","Площадь",Kind.Slider,Min:0,Max:80,Step:2,Unit:"м²"),
            new ParamSpec("Rainwater","Ливневая канализация","По периметру",Kind.Toggle),
            new ParamSpec("Grading","Выравнивание участка","После окончания стройки",Kind.Slider,Min:0,Max:1500,Step:50,Unit:"м²"),
            new ParamSpec("DeliveryTrips","Доставка материалов","Рейсы",Kind.Slider,Min:0,Max:15,Step:1,Unit:"рейс"),
            new ParamSpec("Manipulator","Манипулятор","Смены",Kind.Slider,Min:0,Max:10,Step:1,Unit:"смена"),
            new ParamSpec("Crane","Автокран","Смены",Kind.Slider,Min:0,Max:10,Step:1,Unit:"смена"),
            new ParamSpec("Supervision","Технический надзор","Независимый контроль",Kind.Toggle),
            new ParamSpec("Cleaning","Финальная уборка","И вывоз остатков",Kind.Toggle),
            new ParamSpec("OverheadPercent","Накладные расходы","Процент от строительной сметы",Kind.Slider,Min:0,Max:12,Step:0.5,Unit:"%"),
            new ParamSpec("ReservePercent","Резерв","Процент от общей сметы",Kind.Slider,Min:0,Max:20,Step:1,Unit:"%")
        })
    };

    private void BuildParameterUi()
    {
        foreach (var section in Sections)
        {
            var card = new Border
            {
                Style = (Style)FindResource("Card"),
                Margin = new Thickness(0, 0, 0, 16),
                Padding = new Thickness(18)
            };
            var head = new Grid { Margin = new Thickness(0, 0, 0, 14) };
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var icon = new TextBlock { Text = section.Icon, FontSize = 17, Foreground = Brushes.ForestGreen, Width = 28 };
            icon.Foreground = new SolidColorBrush(Color.FromRgb(0xF5, 0xA5, 0x24));
            Grid.SetColumn(icon, 0);
            var title = new TextBlock { Text = section.Title, Style = (Style)FindResource("H2"), VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(title, 1);
            var count = new TextBlock
            {
                Text = $"{section.Params.Length} параметров",
                Style = (Style)FindResource("CaptionText"),
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(count, 2);
            head.Children.Add(icon); head.Children.Add(title); head.Children.Add(count);

            var wrap = new WrapPanel();
            foreach (var spec in section.Params)
                wrap.Children.Add(BuildParamCard(spec));

            var stack = new StackPanel();
            stack.Children.Add(head);
            stack.Children.Add(wrap);
            card.Child = stack;
            _paramGroups[section.Key] = card;
            ParamGroupsHost.Children.Add(card);
        }
    }

    private UIElement BuildParamCard(ParamSpec spec)
    {
        var card = new Border
        {
            Background = new SolidColorBrush(Color.FromRgb(0x11, 0x19, 0x27)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(0x26, 0x33, 0x47)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(12),
            Width = 254,
            Margin = new Thickness(0, 0, 10, 10)
        };
        var stack = new StackPanel();
        var title = new TextBlock { Text = spec.Title, FontSize = 12.5, Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap, Height = 34 };
        stack.Children.Add(title);

        switch (spec.Kind)
        {
            case Kind.Slider:
            {
                var value = new TextBlock
                {
                    FontSize = 15,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = new SolidColorBrush(Color.FromRgb(0xF5, 0xA5, 0x24)),
                    HorizontalAlignment = HorizontalAlignment.Right,
                    Margin = new Thickness(0, -28, 0, 0)
                };
                value.SetBinding(TextBlock.TextProperty, new Binding($"[{spec.Key}]")
                {
                    Source = _cfg,
                    Converter = new ValueFormatConverter(),
                    ConverterParameter = spec.Unit
                });
                stack.Children.Add(value);
                var slider = new Slider
                {
                    Style = (Style)FindResource("DarkSlider"),
                    Minimum = spec.Min,
                    Maximum = spec.Max,
                    SmallChange = spec.Step,
                    LargeChange = spec.Step,
                    TickFrequency = spec.Step,
                    IsSnapToTickEnabled = true,
                    Margin = new Thickness(0, 4, 0, 0)
                };
                slider.SetBinding(RangeBase.ValueProperty, new Binding($"[{spec.Key}]")
                {
                    Source = _cfg,
                    Mode = BindingMode.TwoWay,
                    UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged
                });
                stack.Children.Add(slider);
                break;
            }
            case Kind.Combo:
            {
                var combo = new ComboBox
                {
                    Style = (Style)FindResource("DarkCombo"),
                    ItemsSource = spec.Options,
                    Margin = new Thickness(0, 4, 0, 0),
                    HorizontalAlignment = HorizontalAlignment.Stretch
                };
                combo.SetBinding(Selector.SelectedValueProperty, new Binding($"[{spec.Key}]")
                {
                    Source = _cfg,
                    Mode = BindingMode.TwoWay,
                    UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged
                });
                stack.Children.Add(combo);
                break;
            }
            case Kind.Toggle:
            {
                var grid = new Grid { Margin = new Thickness(0, 2, 0, 0) };
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                var hint = new TextBlock
                {
                    Text = spec.Hint,
                    Style = (Style)FindResource("CaptionText"),
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 0, 8, 0),
                    VerticalAlignment = VerticalAlignment.Center
                };
                Grid.SetColumn(hint, 0);
                var toggle = new CheckBox { Style = (Style)FindResource("ToggleSwitch"), VerticalAlignment = VerticalAlignment.Center };
                toggle.SetBinding(ToggleButton.IsCheckedProperty, new Binding($"[{spec.Key}]")
                {
                    Source = _cfg,
                    Mode = BindingMode.TwoWay,
                    UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged
                });
                Grid.SetColumn(toggle, 1);
                grid.Children.Add(hint); grid.Children.Add(toggle);
                stack.Children.Add(grid);
                break;
            }
        }
        card.Child = stack;
        return card;
    }

    private void MakeChips(Panel host, IEnumerable<string> items, Action<string> onSelect)
    {
        host.Children.Clear();
        foreach (var item in items)
        {
            var chip = new ToggleButton
            {
                Content = item,
                Style = (Style)FindResource("Chip"),
                Tag = item,
                IsChecked = item == "Все"
            };
            chip.Click += (_, _) =>
            {
                foreach (var child in host.Children.OfType<ToggleButton>())
                    if (!ReferenceEquals(child, chip)) child.IsChecked = false;
                chip.IsChecked = true;
                onSelect(item);
            };
            host.Children.Add(chip);
        }
    }

    private void BuildChips()
    {
        MakeChips(ParamChips, new[] { "Все" }.Concat(Sections.Select(s => s.Title.Replace(" и ", " · "))), key =>
        {
            var section = Sections.FirstOrDefault(s => s.Title.Replace(" и ", " · ") == key);
            _paramFilter = key;
            foreach (var (groupKey, element) in _paramGroups)
                element.Visibility = section is null || groupKey == section.Key ? Visibility.Visible : Visibility.Collapsed;
        });
        MakeChips(EstimateChips, new[] { "Все" }.Concat(_book.Items.Select(i => i.SectionShort).Distinct()), key =>
        {
            _estimateFilter = key;
            UpdateEstimateGrid();
        });
        MakeChips(PriceChips, new[] { "Все", "Обязательно", "Вариант", "Опция", "Рекомендуется", "По ситуации" }, key =>
        {
            _priceFilter = key;
            UpdatePriceGrid();
        });
    }

    // ===================== Calculation and views =====================

    private void Recalculate()
    {
        _estimate = Estimator.Build(_cfg, _book, _cfg.GetPriceMode());
        UpdateSummary();
        UpdateEstimateGrid();
        UpdateSectionBars();
        UpdateCompare();
    }

    private static string Money(decimal value) => value.ToString("N0", Ru) + " ₽";
    private static string ShortMoney(decimal value) => value >= 1_000_000m
        ? $"{value / 1_000_000m:N2} млн ₽"
        : value.ToString("N0", Ru) + " ₽";

    private void UpdateSummary()
    {
        var area = _cfg.Num("Area");
        QuickAreaText.Text = $"{area:0} м²";
        QuickFloorsText.Text = _cfg.Text("Floors").Contains("2") ? "2 этажа" : "1 этаж";
        QuickTotalText.Text = ShortMoney(_estimate.Total);
        QuickPerM2Text.Text = Money(_estimate.PerM2);

        TotalValue.Text = Money(_estimate.Total);
        PerM2Value.Text = Money(_estimate.PerM2);
        RangeValue.Text = $"{ShortMoney(_estimate.MinTotal)} — {ShortMoney(_estimate.MaxTotal)}";
        TotalSubText.Text = $"{_estimate.LineCount} позиций · без накладных {ShortMoney(_estimate.Subtotal)}";
        PerM2SubText.Text = $"Площадь дома {area:0} м²";
        RangeSubText.Text = _estimate.Warnings.Count > 0
            ? $"Внимание: {_estimate.Warnings.Count} позиций без цены"
            : "Минимальная и максимальная цена из прайса";
    }

    private void UpdateEstimateGrid()
    {
        IEnumerable<EstimateLine> lines = _estimate.Lines.Where(l => l.Qty > 0);
        if (_estimateFilter != "Все")
            lines = lines.Where(l => l.SectionShort == _estimateFilter);
        var text = EstimateSearch.Text;
        if (!string.IsNullOrWhiteSpace(text) && text != SearchPlaceholder)
            lines = lines.Where(l => l.Name.Contains(text, StringComparison.OrdinalIgnoreCase)
                                  || l.SectionShort.Contains(text, StringComparison.OrdinalIgnoreCase)
                                  || l.Subsection.Contains(text, StringComparison.OrdinalIgnoreCase));
        EstimateGrid.ItemsSource = lines.OrderBy(l => l.Id).ToList();
    }

    private void UpdateSectionBars()
    {
        SectionBarsHost.Children.Clear();
        var max = _estimate.Sections.Count == 0 ? 1 : _estimate.Sections.Max(s => s.Total);
        foreach (var section in _estimate.Sections)
        {
            var row = new Grid { Margin = new Thickness(0, 0, 0, 9) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(150) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(130) });

            var label = new TextBlock
            {
                Text = section.ShortName,
                FontSize = 12,
                Foreground = new SolidColorBrush(Color.FromRgb(0xC9, 0xD5, 0xE5)),
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            Grid.SetColumn(label, 0);

            var track = new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(0x22, 0x2E, 0x41)),
                Height = 11,
                CornerRadius = new CornerRadius(6),
                VerticalAlignment = VerticalAlignment.Center,
                ClipToBounds = true
            };
            var fill = new Border
            {
                Height = 11,
                CornerRadius = new CornerRadius(6),
                Width = 0,
                Background = new LinearGradientBrush(
                    Color.FromRgb(0xF5, 0xA5, 0x24), Color.FromRgb(0xFF, 0xD1, 0x6B), 0)
            };
            track.Child = fill;
            Grid.SetColumn(track, 1);

            var value = new TextBlock
            {
                Text = $"{ShortMoney(section.Total)}  ·  {section.Share:P0}",
                FontSize = 11.5,
                Foreground = new SolidColorBrush(Color.FromRgb(0x8E, 0x9B, 0xB0)),
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(value, 2);

            row.Children.Add(label); row.Children.Add(track); row.Children.Add(value);
            SectionBarsHost.Children.Add(row);

            var target = Math.Max(4, 460.0 * (double)(section.Total / max));
            row.Loaded += (_, _) =>
            {
                var animation = new DoubleAnimation(0, target, TimeSpan.FromMilliseconds(550))
                {
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
                };
                fill.BeginAnimation(Border.WidthProperty, animation);
            };
        }
    }

    private void UpdateCompare()
    {
        var range = Estimator.RangeForArea(_book, _cfg.Num("Area"));
        var our = _estimate.Total;
        MarketTotalText.Text = ShortMoney(range.Base);
        OurTotalText.Text = ShortMoney(our);
        var deviation = range.Base > 0 ? (double)(our / range.Base - 1) * 100 : 0;
        DeviationText.Text = $"{deviation:+0;-0;0}%";
        DeviationText.Foreground = new SolidColorBrush(Math.Abs(deviation) <= 15
            ? Color.FromRgb(0x4A, 0xDE, 0x80)
            : deviation > 0 ? Color.FromRgb(0xF8, 0x71, 0x71) : Color.FromRgb(0x38, 0xD6, 0xD0));
        CompareNoteText.Text = $"Ориентир для площади {_cfg.Num("Area"):0} м²: {range.Label}. Диапазон {ShortMoney(range.Min)} — {ShortMoney(range.Max)} ({range.MinPerM2:N0}–{range.MaxPerM2:N0} ₽/м²). Данные из вкладки «Контрольные бюджеты» исходной таблицы.";

        BenchmarkHost.Children.Clear();
        var ourPerM2 = (double)_estimate.PerM2;
        foreach (var b in _book.Benchmarks.OrderBy(b => b.Area))
        {
            var card = new Border { Style = (Style)FindResource("Card"), Padding = new Thickness(16), Margin = new Thickness(0, 0, 0, 12) };
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var left = new StackPanel();
            left.Children.Add(new TextBlock { Text = b.Name, Style = (Style)FindResource("H2") });
            left.Children.Add(new TextBlock
            {
                Text = $"{b.Area:0} м² · {ShortMoney(b.Min)} — {ShortMoney(b.Max)} · база {ShortMoney(b.Base)}",
                Style = (Style)FindResource("MutedText"),
                Margin = new Thickness(0, 4, 0, 8)
            });

            var track = new Border
            {
                Height = 8,
                CornerRadius = new CornerRadius(4),
                Background = new SolidColorBrush(Color.FromRgb(0x24, 0x30, 0x43)),
                Margin = new Thickness(0, 0, 0, 4),
                ClipToBounds = true
            };
            var scaleMax = Math.Max((double)b.Max / b.Area * 1.25, ourPerM2 * 1.15);
            var minPct = Math.Clamp((double)b.Min / b.Area / scaleMax, 0, 1);
            var maxPct = Math.Clamp((double)b.Max / b.Area / scaleMax, 0, 1);
            var rangeBar = new Border
            {
                Height = 8,
                CornerRadius = new CornerRadius(4),
                Background = new SolidColorBrush(Color.FromRgb(0x38, 0xD6, 0xD0)),
                HorizontalAlignment = HorizontalAlignment.Left,
                Width = 0,
                Margin = new Thickness(minPct * 1000, 0, 0, 0)
            };
            track.Child = rangeBar;
            left.Children.Add(track);

            var marker = new Border
            {
                Width = 2,
                Height = 14,
                Background = new SolidColorBrush(Color.FromRgb(0xF5, 0xA5, 0x24)),
                HorizontalAlignment = HorizontalAlignment.Left,
                Margin = new Thickness(Math.Clamp(ourPerM2 / scaleMax, 0, 1) * 1000, -12, 0, 0)
            };
            left.Children.Add(marker);
            left.Children.Add(new TextBlock
            {
                Text = "Оранжевая метка — стоимость вашего проекта",
                Style = (Style)FindResource("CaptionText"),
                Margin = new Thickness(0, 6, 0, 0)
            });
            Grid.SetColumn(left, 0);

            var perM2 = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 0, 0) };
            perM2.Children.Add(new TextBlock { Text = $"{b.Min / (decimal)b.Area:N0} – {b.Max / (decimal)b.Area:N0} ₽/м²", FontSize = 13, Foreground = Brushes.White });
            perM2.Children.Add(new TextBlock { Text = b.Note, Style = (Style)FindResource("CaptionText"), MaxWidth = 400, TextWrapping = TextWrapping.Wrap });
            Grid.SetColumn(perM2, 1);

            grid.Children.Add(left); grid.Children.Add(perM2);
            card.Child = grid;
            BenchmarkHost.Children.Add(card);

            card.Loaded += (_, _) =>
                rangeBar.BeginAnimation(Border.WidthProperty,
                    new DoubleAnimation(0, Math.Max(6, (maxPct - minPct) * 1000), TimeSpan.FromMilliseconds(600)));
        }
    }

    private void UpdatePriceGrid()
    {
        IEnumerable<PriceItem> items = _book.Items;
        if (_priceFilter != "Все") items = items.Where(i => i.Status == _priceFilter);
        var text = PriceSearch.Text;
        if (!string.IsNullOrWhiteSpace(text) && text != SearchPlaceholder)
            items = items.Where(i => i.Name.Contains(text, StringComparison.OrdinalIgnoreCase)
                                  || i.Section.Contains(text, StringComparison.OrdinalIgnoreCase)
                                  || i.Subsection.Contains(text, StringComparison.OrdinalIgnoreCase));
        PriceGrid.ItemsSource = items.OrderBy(i => i.Id).ToList();
    }

    private void UpdatePriceInfo()
    {
        PriceStatusText.Text = _book.StatusText;
        PriceStatusText.Foreground = _book.IsDemo
            ? new SolidColorBrush(Color.FromRgb(0xF5, 0xA5, 0x24))
            : new SolidColorBrush(Color.FromRgb(0x4A, 0xDE, 0x80));
        PriceSourceText.Text = _book.SourceName;
        PriceCountText.Text = $"{_book.Items.Count} позиций · с ценами {_book.PricedCount}";
        PriceInfoText.Text = _book.SourceName;
        PriceInfoDetails.Text = $"Загружено: {_book.LoadedAt:dd.MM.yyyy HH:mm} · позиций: {_book.Items.Count} · с ценами: {_book.PricedCount}" +
            (_book.IsDemo ? " · демо-цены откалиброваны по контрольным бюджетам" : "");
    }

    private void UpdateSyncLog()
    {
        var snapshot = _syncSnapshot;
        ChangeColumn.Visibility = snapshot?.Changes.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (snapshot is null)
        {
            PriceSyncText.Text = _book.IsRemote ? "Яндекс Диск · копия без даты" : "Данные не синхронизированы";
            PriceSyncText.Foreground = new SolidColorBrush(Color.FromRgb(0xF5, 0xA5, 0x24));
            SyncSummaryText.Text = "Нажмите «Обновить данные», чтобы сверить прайс с таблицей.";
            SyncChangesHost.Children.Clear();
            return;
        }

        PriceSyncText.Text = $"Яндекс Диск · {snapshot.FetchedAt:dd.MM.yyyy HH:mm}";
        PriceSyncText.Foreground = new SolidColorBrush(Color.FromRgb(0x4A, 0xDE, 0x80));

        if (snapshot.FirstSync)
            SyncSummaryText.Text = $"Первая загрузка: {snapshot.ItemCount} позиций · с ценами {snapshot.PricedCount} · {snapshot.FetchedAt:dd.MM.yyyy HH:mm}";
        else if (snapshot.ChangeCount == 0)
            SyncSummaryText.Text = $"Изменений нет — данные в приложении совпадают с таблицей ({snapshot.FetchedAt:dd.MM.yyyy HH:mm}).";
        else
            SyncSummaryText.Text = $"Внесено изменений: {snapshot.ChangeCount} · {snapshot.FetchedAt:dd.MM.yyyy HH:mm}";

        SyncChangesHost.Children.Clear();
        if (snapshot.Changes.Count == 0)
        {
            SyncChangesHost.Children.Add(new TextBlock
            {
                Text = snapshot.FirstSync ? "Все позиции загружены из таблицы." : "Все позиции совпадают — обновлять нечего.",
                Style = (Style)FindResource("CaptionText"),
                Margin = new Thickness(0, 2, 0, 0)
            });
            return;
        }

        foreach (var change in snapshot.Changes.Take(40))
        {
            var color = change.Kind == "Добавлена" ? Color.FromRgb(0x4A, 0xDE, 0x80)
                : change.Kind == "Удалена" ? Color.FromRgb(0xF8, 0x71, 0x71)
                : Color.FromRgb(0xF5, 0xA5, 0x24);
            var row = new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(0x1B, 0x27, 0x38)),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(12, 8, 12, 8),
                Margin = new Thickness(0, 0, 0, 6)
            };
            var stack = new StackPanel();
            stack.Children.Add(new TextBlock
            {
                Text = $"{change.Kind} · ID {change.Id} · {change.Name}",
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                Foreground = new SolidColorBrush(color),
                TextWrapping = TextWrapping.Wrap
            });
            if (!string.IsNullOrWhiteSpace(change.Short))
                stack.Children.Add(new TextBlock
                {
                    Text = change.Short,
                    FontSize = 11.5,
                    Foreground = new SolidColorBrush(Color.FromRgb(0xA8, 0xB7, 0xCB)),
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 4, 0, 0)
                });
            row.Child = stack;
            SyncChangesHost.Children.Add(row);
        }

        if (snapshot.Changes.Count > 40)
            SyncChangesHost.Children.Add(new TextBlock
            {
                Text = $"… и ещё {snapshot.Changes.Count - 40} изменений",
                Style = (Style)FindResource("CaptionText"),
                Margin = new Thickness(0, 2, 0, 0)
            });
    }

    // ===================== Events =====================

    private void Nav_Click(object sender, RoutedEventArgs e)
    {
        var page = (sender as Button)?.Tag?.ToString() ?? "Params";
        SetPage(page);
    }

    private void SetPage(string page)
    {
        _page = page;
        PageParams.Visibility = page == "Params" ? Visibility.Visible : Visibility.Collapsed;
        PageEstimate.Visibility = page == "Estimate" ? Visibility.Visible : Visibility.Collapsed;
        PagePrice.Visibility = page == "Price" ? Visibility.Visible : Visibility.Collapsed;
        PageCompare.Visibility = page == "Compare" ? Visibility.Visible : Visibility.Collapsed;

        foreach (var (button, key) in new (Button, string)[]
                 { (NavParams,"Params"), (NavEstimate,"Estimate"), (NavPrice,"Price"), (NavCompare,"Compare") })
            button.Style = (Style)FindResource(key == page ? "NavButtonActive" : "NavButton");

        var target = page switch
        {
            "Estimate" => PageEstimate,
            "Price" => PagePrice,
            "Compare" => PageCompare,
            _ => PageParams
        };
        target.Opacity = 0;
        var sb = new Storyboard();
        var fade = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(260));
        Storyboard.SetTarget(fade, target);
        Storyboard.SetTargetProperty(fade, new PropertyPath("Opacity"));
        var move = new DoubleAnimation(12, 0, TimeSpan.FromMilliseconds(280))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        Storyboard.SetTarget(move, target);
        Storyboard.SetTargetProperty(move, new PropertyPath("(UIElement.RenderTransform).(TranslateTransform.Y)"));
        sb.Children.Add(fade); sb.Children.Add(move);
        sb.Begin();
    }

    private void ProjectName_Changed(object sender, TextChangedEventArgs e)
        => _cfg["ProjectName"] = ProjectNameBox.Text;

    private void ModeCombo_Changed(object sender, SelectionChangedEventArgs e)
    {
        var text = (ModeCombo.SelectedItem as ComboBoxItem)?.Content?.ToString();
        if (!string.IsNullOrWhiteSpace(text)) _cfg["PriceMode"] = text;
    }

    private void EstimateSearch_Changed(object sender, TextChangedEventArgs e) => UpdateEstimateGrid();
    private void PriceSearch_Changed(object sender, TextChangedEventArgs e) => UpdatePriceGrid();

    private void TopBar_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is TextBox or Button or ComboBox) return;
        if (e.ClickCount == 2) ToggleMaximize();
        else DragMove();
    }

    private void WindowControl_Click(object sender, RoutedEventArgs e)
    {
        switch ((sender as Button)?.Tag?.ToString())
        {
            case "Min": WindowState = WindowState.Minimized; break;
            case "Max": ToggleMaximize(); break;
            case "Close": Close(); break;
        }
    }

    private void ToggleMaximize()
        => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void ShowToast(string message, bool success = false)
    {
        ToastText.Text = message;
        ToastText.Foreground = new SolidColorBrush(success ? Color.FromRgb(0x9B, 0xE7, 0xB4) : Color.FromRgb(0xFF, 0xD1, 0x8B));
        Toast.Opacity = 1;
        ToastMove.Y = 16;
        var sb = new Storyboard();
        var fade = new DoubleAnimation(1, 1, TimeSpan.FromSeconds(3.6));
        Storyboard.SetTarget(fade, Toast);
        Storyboard.SetTargetProperty(fade, new PropertyPath("Opacity"));
        var move = new DoubleAnimation(16, 0, TimeSpan.FromMilliseconds(250));
        Storyboard.SetTarget(move, ToastMove);
        Storyboard.SetTargetProperty(move, new PropertyPath("Y"));
        sb.Children.Add(fade); sb.Children.Add(move);
        sb.Completed += (_, _) =>
        {
            var outSb = new Storyboard();
            var outFade = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(300));
            Storyboard.SetTarget(outFade, Toast);
            Storyboard.SetTargetProperty(outFade, new PropertyPath("Opacity"));
            outSb.Children.Add(outFade);
            outSb.Begin();
        };
        sb.Begin();
    }

    private void StartLoading(string text)
    {
        LoadingText.Text = text;
        LoadingOverlay.Visibility = Visibility.Visible;
        _spinner = new Storyboard();
        var rotate = new DoubleAnimation(0, 360, TimeSpan.FromSeconds(1.1)) { RepeatBehavior = RepeatBehavior.Forever };
        Storyboard.SetTarget(rotate, Spinner);
        Storyboard.SetTargetProperty(rotate, new PropertyPath("Angle"));
        _spinner.Children.Add(rotate);
        _spinner.Begin();
    }

    private void StopLoading()
    {
        _spinner?.Stop();
        LoadingOverlay.Visibility = Visibility.Collapsed;
    }

    private async void RefreshData_Click(object sender, RoutedEventArgs e)
    {
        if (_syncing) return;
        _syncing = true;
        StartLoading("Сверяем данные с Яндекс Диском...");
        try
        {
            var result = await Task.Run(() => RemotePriceSync.RefreshAsync(_book));
            RemotePriceSync.MarkChanges(result.Book, result.Changes);
            RemotePriceSync.Save(result);

            _book = result.Book;
            _syncSnapshot = result.Snapshot;
            BuildChips();
            UpdatePriceInfo();
            UpdatePriceGrid();
            UpdateSyncLog();
            Recalculate();

            ShowToast(result.FirstSync
                ? $"Загружено из Яндекс Диска: {result.Book.Items.Count} позиций. Расчёт обновлён."
                : result.Changes.Count == 0
                    ? "Данные совпадают — изменений нет."
                    : $"Сверка завершена: изменений {result.Changes.Count}. Расчёт обновлён.",
                true);
            SetPage("Price");
        }
        catch (Exception ex)
        {
            ShowToast("Не удалось обновить данные: " + ex.Message);
        }
        finally
        {
            _syncing = false;
            StopLoading();
        }
    }

    private void SourceLink_RequestNavigate(object sender, RequestNavigateEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            ShowToast("Не удалось открыть ссылку: " + ex.Message);
        }
        e.Handled = true;
    }

    private async void LoadData_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Загрузить прайс с ценами",
            Filter = "Таблицы (*.xlsx;*.csv;*.txt)|*.xlsx;*.csv;*.txt|Все файлы (*.*)|*.*",
            CheckFileExists = true
        };
        if (dialog.ShowDialog() != true) return;

        StartLoading($"Читаем {Path.GetFileName(dialog.FileName)}...");
        try
        {
            var loaded = await Task.Run(() => PriceBook.Load(dialog.FileName));
            if (loaded.Benchmarks.Count == 0)
                foreach (var b in _book.Benchmarks) loaded.Benchmarks.Add(b);
            _book = loaded;
            _syncSnapshot = null;
            BuildChips();
            UpdatePriceInfo();
            UpdatePriceGrid();
            UpdateSyncLog();
            Recalculate();
            ShowToast($"Загружено позиций: {_book.Items.Count}. Расчёт обновлён по новым ценам.", true);
            SetPage("Price");
        }
        catch (Exception ex)
        {
            ShowToast("Не удалось загрузить таблицу: " + ex.Message);
        }
        finally { StopLoading(); }
    }

    private void Template_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog
        {
            Title = "Сохранить шаблон прайса",
            FileName = "prais_template.csv",
            Filter = "CSV (*.csv)|*.csv"
        };
        if (dialog.ShowDialog() != true) return;
        try
        {
            var sb = new StringBuilder();
            sb.AppendLine("ID;Раздел;Подраздел;Наименование позиции;Тип позиции;Единица измерения;Минимальная цена, ₽;Базовая цена, ₽;Максимальная цена, ₽;Статус;Основание цены;Комментарий");
            foreach (var i in _book.Items.OrderBy(i => i.Id))
                sb.AppendLine(string.Join(';', Csv(i.Id), Csv(i.Section), Csv(i.Subsection), Csv(i.Name), Csv(i.Type),
                    Csv(i.Unit), Csv(i.Min), Csv(i.Base), Csv(i.Max), Csv(i.Status), Csv(i.Basis), Csv(i.Comment)));
            File.WriteAllText(dialog.FileName, sb.ToString(), new UTF8Encoding(true));
            ShowToast("Шаблон сохранён. Заполните цены и загрузите файл кнопкой «Загрузить данные».", true);
        }
        catch (Exception ex) { ShowToast("Ошибка сохранения: " + ex.Message); }
    }

    private void Export_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog
        {
            Title = "Сохранить смету",
            FileName = $"Смета_{_cfg.Text("ProjectName").Replace(" ", "_")}.csv",
            Filter = "CSV (*.csv)|*.csv"
        };
        if (dialog.ShowDialog() != true) return;
        try
        {
            var sb = new StringBuilder();
            sb.AppendLine($"Смета;{_cfg.Text("ProjectName")}");
            sb.AppendLine($"Площадь, м²;{_cfg.Num("Area"):0}");
            sb.AppendLine($"Источник цен;{_book.SourceName}");
            sb.AppendLine();
            sb.AppendLine("ID;Раздел;Подраздел;Наименование;Единица;Кол-во;Цена, ₽;Сумма, ₽;Источник цены");
            foreach (var l in _estimate.Lines.OrderBy(l => l.Id))
                sb.AppendLine(string.Join(';', Csv(l.Id), Csv(l.Section), Csv(l.Subsection), Csv(l.Name), Csv(l.Unit),
                    Csv(l.Qty), Csv(l.UnitPrice), Csv(l.Total), Csv(l.Source)));
            sb.AppendLine();
            sb.AppendLine($"Промежуточный итог;;{_estimate.Subtotal:0}");
            sb.AppendLine($"ИТОГО;;{_estimate.Total:0}");
            sb.AppendLine($"Цена за м²;;{_estimate.PerM2:0}");
            File.WriteAllText(dialog.FileName, sb.ToString(), new UTF8Encoding(true));
            ShowToast("Смета сохранена в CSV (совместимо с Excel).", true);
        }
        catch (Exception ex) { ShowToast("Ошибка сохранения: " + ex.Message); }
    }

    private void ExportHtml_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog
        {
            Title = "Сохранить отчёт",
            FileName = $"Отчёт_{_cfg.Text("ProjectName").Replace(" ", "_")}.html",
            Filter = "HTML (*.html)|*.html"
        };
        if (dialog.ShowDialog() != true) return;
        try
        {
            var rows = new StringBuilder();
            foreach (var l in _estimate.Lines.OrderBy(l => l.Id))
                rows.Append($"<tr><td>{Esc(l.SectionShort)}</td><td>{Esc(l.Name)}</td><td>{Esc(l.Unit)}</td>" +
                            $"<td class='num'>{l.QtyText}</td><td class='num'>{l.PriceText}</td><td class='num'>{l.TotalText}</td></tr>");
            var html = $@"<!doctype html><html lang='ru'><head><meta charset='utf-8'><title>Смета — {Esc(_cfg.Text("ProjectName"))}</title>
<style>body{{background:#0A0E16;color:#EDF3FA;font-family:Segoe UI,sans-serif;margin:32px}}h1{{color:#F5A524}}
table{{border-collapse:collapse;width:100%;font-size:13px}}th{{background:#182335;color:#9FB0C6;text-align:left;padding:8px}}
td{{border-bottom:1px solid #253247;padding:7px}}.num{{text-align:right}}.cards{{display:flex;gap:16px;margin:20px 0}}
.card{{background:#161F2E;border:1px solid #27344A;border-radius:12px;padding:16px;min-width:200px}}
.card b{{display:block;font-size:22px;color:#F5A524;margin-top:6px}}</style></head><body>
<h1>{Esc(_cfg.Text("ProjectName"))}</h1><p>Площадь: {_cfg.Num("Area"):0} м² · Источник цен: {Esc(_book.SourceName)}</p>
<div class='cards'><div class='card'>Итого<b>{Money(_estimate.Total)}</b></div>
<div class='card'>За м²<b>{Money(_estimate.PerM2)}</b></div>
<div class='card'>Диапазон<b>{ShortMoney(_estimate.MinTotal)} — {ShortMoney(_estimate.MaxTotal)}</b></div></div>
<table><tr><th>Раздел</th><th>Наименование</th><th>Ед.</th><th>Кол-во</th><th>Цена</th><th>Сумма</th></tr>{rows}</table></body></html>";
            File.WriteAllText(dialog.FileName, html, new UTF8Encoding(true));
            Process.Start(new ProcessStartInfo(dialog.FileName) { UseShellExecute = true });
            ShowToast("HTML-отчёт сохранён и открыт в браузере.", true);
        }
        catch (Exception ex) { ShowToast("Ошибка сохранения: " + ex.Message); }
    }

    private void SaveProject_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog { FileName = "Проект_калькулятора.json", Filter = "JSON (*.json)|*.json" };
        if (dialog.ShowDialog() != true) return;
        try
        {
            File.WriteAllText(dialog.FileName, _cfg.ToJson(), new UTF8Encoding(true));
            ShowToast("Параметры проекта сохранены.", true);
        }
        catch (Exception ex) { ShowToast("Ошибка сохранения: " + ex.Message); }
    }

    private void OpenProject_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = "JSON (*.json)|*.json", CheckFileExists = true };
        if (dialog.ShowDialog() != true) return;
        try
        {
            _cfg.LoadJson(File.ReadAllText(dialog.FileName));
            ProjectNameBox.Text = _cfg.Text("ProjectName");
            ModeCombo.SelectedIndex = _cfg.GetPriceMode() switch { PriceMode.Min => 1, PriceMode.Max => 2, _ => 0 };
            Recalculate();
            ShowToast("Параметры проекта загружены.", true);
        }
        catch (Exception ex) { ShowToast("Ошибка чтения проекта: " + ex.Message); }
    }

    private static string Csv(object? value)
    {
        var s = value?.ToString() ?? "";
        return s.Contains(';') || s.Contains('"') || s.Contains('\n') ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;
    }

    private static string Esc(string s) => System.Net.WebUtility.HtmlEncode(s);

    private sealed class ValueFormatConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            var unit = parameter?.ToString() ?? "";
            if (value is double d)
                return unit == "%" ? $"{d:0.#} %" : $"{d:0.##} {unit}".Trim();
            return value?.ToString() ?? "";
        }
        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => value;
    }
}

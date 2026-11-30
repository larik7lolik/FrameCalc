using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace FrameCalc;

/// <summary>One difference found when comparing the downloaded table with the current price book.</summary>
public sealed class PriceChange
{
    public string Kind { get; set; } = "";
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public List<string> Details { get; set; } = new();

    [JsonIgnore]
    public string Short => Kind switch
    {
        "Добавлена" => "Новая позиция",
        "Удалена" => "Удалена из таблицы",
        _ => string.Join("; ", Details)
    };
}

/// <summary>Saved description of the last successful synchronisation.</summary>
public sealed class SyncSnapshot
{
    public DateTime FetchedAt { get; set; }
    public string FileName { get; set; } = "";
    public int ItemCount { get; set; }
    public int PricedCount { get; set; }
    public int ChangeCount { get; set; }
    public bool FirstSync { get; set; }
    public List<PriceChange> Changes { get; set; } = new();
}

public sealed class SyncResult
{
    public PriceBook Book { get; set; } = new();
    public byte[] Bytes { get; set; } = Array.Empty<byte>();
    public string FileName { get; set; } = "";
    public DateTime FetchedAt { get; set; }
    public bool FirstSync { get; set; }
    public List<PriceChange> Changes { get; set; } = new();

    public SyncSnapshot Snapshot => new()
    {
        FetchedAt = FetchedAt,
        FileName = FileName,
        ItemCount = Book.Items.Count,
        PricedCount = Book.PricedCount,
        ChangeCount = Changes.Count,
        FirstSync = FirstSync,
        Changes = Changes
    };
}

/// <summary>
/// Downloads the public price table from Yandex Disk, parses it and compares it
/// with the data currently shown in the calculator. No API key is needed.
/// </summary>
public static class RemotePriceSync
{
    public const string PublicUrl = "https://disk.yandex.ru/i/DSKjfhs_S0ARzw";
    private const string DownloadApi = "https://cloud-api.yandex.net/v1/disk/public/resources/download?public_key=";

    private static readonly HttpClient Client = new() { Timeout = TimeSpan.FromSeconds(45) };
    private static readonly CultureInfo Ru = CultureInfo.GetCultureInfo("ru-RU");
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    static RemotePriceSync()
    {
        Client.DefaultRequestHeaders.UserAgent.ParseAdd("FrameCalc/1.0");
    }

    public static string CacheDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FrameCalc");

    public static string CachePath => Path.Combine(CacheDirectory, "remote-price.xlsx");
    public static string SnapshotPath => Path.Combine(CacheDirectory, "remote-sync.json");

    public static async Task<SyncResult> RefreshAsync(PriceBook current)
    {
        var apiUrl = DownloadApi + Uri.EscapeDataString(PublicUrl);
        using (var apiResponse = await Client.GetAsync(apiUrl))
        {
            var body = await apiResponse.Content.ReadAsStringAsync();
            if (!apiResponse.IsSuccessStatusCode)
                throw new InvalidOperationException(
                    $"Яндекс Диск вернул ошибку {(int)apiResponse.StatusCode}. Проверьте доступность ссылки и интернет-соединение.");

            string? href;
            try
            {
                using var json = JsonDocument.Parse(body);
                href = json.RootElement.GetProperty("href").GetString();
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException("Не удалось получить ссылку на файл из Яндекс Диска: " + ex.Message);
            }

            if (string.IsNullOrWhiteSpace(href))
                throw new InvalidOperationException("Яндекс Диск не вернул ссылку на файл.");

            return await DownloadAsync(href, current);
        }
    }

    private static async Task<SyncResult> DownloadAsync(string href, PriceBook current)
    {
        using var response = await Client.GetAsync(href);
        if (!response.IsSuccessStatusCode)
            throw new InvalidOperationException(
                $"Не удалось скачать таблицу: ошибка {(int)response.StatusCode}.");

        var bytes = await response.Content.ReadAsByteArrayAsync();
        if (bytes.Length == 0)
            throw new InvalidOperationException("Яндекс Диск вернул пустой файл.");

        var fileName = GetFileName(href);
        PriceBook fresh;
        try
        {
            using var stream = new MemoryStream(bytes);
            fresh = PriceBook.Load(stream, fileName, "Яндекс Диск — Справочник затрат");
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException("Не удалось прочитать таблицу: " + ex.Message);
        }

        fresh.IsRemote = true;
        fresh.LoadedAt = DateTime.Now;
        if (fresh.Benchmarks.Count == 0)
            foreach (var b in current.Benchmarks)
                fresh.Benchmarks.Add(b);

        var firstSync = !current.IsRemote;
        var changes = firstSync
            ? new List<PriceChange>()
            : Compare(current, fresh);

        return new SyncResult
        {
            Book = fresh,
            Bytes = bytes,
            FileName = fileName,
            FetchedAt = DateTime.Now,
            FirstSync = firstSync,
            Changes = changes
        };
    }

    private static string GetFileName(string href)
    {
        var uri = new Uri(href);
        foreach (var part in uri.Query.TrimStart('?').Split('&'))
        {
            var pair = part.Split('=', 2);
            if (pair.Length == 2 && pair[0] == "filename" && !string.IsNullOrWhiteSpace(pair[1]))
                return Uri.UnescapeDataString(pair[1].Replace("+", " "));
        }
        var name = Path.GetFileName(uri.LocalPath);
        return string.IsNullOrWhiteSpace(name) ? "remote-price.xlsx" : name;
    }

    // ---------- comparison ----------

    private static readonly (string Key, string Label, bool Money)[] Fields =
    {
        ("Section", "Раздел", false),
        ("Subsection", "Подраздел", false),
        ("Name", "Наименование", false),
        ("Type", "Тип", false),
        ("Unit", "Ед.", false),
        ("Min", "Мин. цена", true),
        ("Base", "База", true),
        ("Max", "Макс. цена", true),
        ("Status", "Статус", false),
        ("Basis", "Основание", false),
        ("Comment", "Комментарий", false)
    };

    private static List<PriceChange> Compare(PriceBook oldBook, PriceBook newBook)
    {
        var changes = new List<PriceChange>();
        var oldById = ById(oldBook.Items);
        var newById = ById(newBook.Items);

        foreach (var item in newBook.Items)
        {
            if (!oldById.TryGetValue(item.Id, out var old))
            {
                changes.Add(new PriceChange { Kind = "Добавлена", Id = item.Id, Name = item.Name });
                continue;
            }

            var details = new List<string>();
            foreach (var field in Fields)
            {
                var before = Value(old, field.Key);
                var after = Value(item, field.Key);
                if (string.Equals(before, after, StringComparison.Ordinal)) continue;
                details.Add(field.Money
                    ? $"{field.Label}: {before} → {after}"
                    : $"{field.Label}: {Clip(before)} → {Clip(after)}");
            }
            if (details.Count > 0)
                changes.Add(new PriceChange { Kind = "Изменена", Id = item.Id, Name = item.Name, Details = details });
        }

        foreach (var item in oldBook.Items)
            if (!newById.ContainsKey(item.Id))
                changes.Add(new PriceChange { Kind = "Удалена", Id = item.Id, Name = item.Name });

        return changes.OrderBy(c => c.Id).ToList();
    }

    private static Dictionary<int, PriceItem> ById(IEnumerable<PriceItem> items)
    {
        var result = new Dictionary<int, PriceItem>();
        foreach (var item in items)
            result.TryAdd(item.Id, item);
        return result;
    }

    private static string Value(PriceItem item, string key) => key switch
    {
        "Section" => item.Section.Trim(),
        "Subsection" => item.Subsection.Trim(),
        "Name" => item.Name.Trim(),
        "Type" => item.Type.Trim(),
        "Unit" => item.Unit.Trim(),
        "Min" => Money(item.Min),
        "Base" => Money(item.Base),
        "Max" => Money(item.Max),
        "Status" => item.Status.Trim(),
        "Basis" => item.Basis.Trim(),
        "Comment" => item.Comment.Trim(),
        _ => ""
    };

    private static string Money(decimal value) => value.ToString("N0", Ru) + " ₽";

    private static string Clip(string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return "—";
        return value.Length <= 60 ? value : value[..57] + "…";
    }

    public static void MarkChanges(PriceBook book, IEnumerable<PriceChange> changes)
    {
        foreach (var change in changes)
        {
            var item = book.Items.FirstOrDefault(i => i.Id == change.Id);
            if (item is not null && !item.HasChange)
                item.ChangeText = change.Short;
        }
    }

    // ---------- local cache ----------

    public static void Save(SyncResult result)
    {
        Directory.CreateDirectory(CacheDirectory);
        var temp = CachePath + ".tmp";
        File.WriteAllBytes(temp, result.Bytes);
        File.Move(temp, CachePath, true);
        File.WriteAllText(SnapshotPath,
            JsonSerializer.Serialize(result.Snapshot, JsonOptions), new UTF8Encoding(false));
    }

    public static SyncSnapshot? LoadSnapshot()
    {
        if (!File.Exists(SnapshotPath)) return null;
        try
        {
            return JsonSerializer.Deserialize<SyncSnapshot>(File.ReadAllText(SnapshotPath));
        }
        catch
        {
            return null;
        }
    }

    public static bool TryLoadCachedBook(out PriceBook book, out string error)
    {
        book = new PriceBook();
        error = "";
        if (!File.Exists(CachePath)) return false;
        try
        {
            using var stream = new FileStream(CachePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            book = PriceBook.Load(stream, "remote-price.xlsx", "Яндекс Диск (сохранённая копия)");
            book.IsRemote = true;
            var snapshot = LoadSnapshot();
            if (snapshot is not null) book.LoadedAt = snapshot.FetchedAt;
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }
}

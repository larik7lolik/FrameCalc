using System.Reflection;
using Microsoft.Win32;

namespace FrameCalc.Installer;

internal static class Program
{
    private const string AppName = "Калькулятор каркасного дома";
    private const string RegistryKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\FrameCalc";
    private const string PayloadResource = "Setup.payload.exe";

    private static int Main(string[] args)
    {
        var uninstall = args.Contains("--uninstall", StringComparer.OrdinalIgnoreCase);
        var customDir = GetArg(args, "--dir");
        var targetDir = !string.IsNullOrWhiteSpace(customDir)
            ? Path.GetFullPath(customDir)
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FrameCalc");
        var exePath = Path.Combine(targetDir, "FrameCalc.exe");

        Console.OutputEncoding = System.Text.Encoding.UTF8;
        Console.Title = uninstall ? "Удаление FrameCalc" : "Установка FrameCalc";
        Console.WriteLine();
        Console.WriteLine("═══════════════════════════════════════════════════════════");
        Console.WriteLine(uninstall ? "  УДАЛЕНИЕ · Калькулятор каркасного дома" : "  УСТАНОВКА · Калькулятор каркасного дома");
        Console.WriteLine("═══════════════════════════════════════════════════════════");
        Console.WriteLine($"  Папка: {targetDir}");
        Console.WriteLine();

        try
        {
            if (uninstall)
                Uninstall(targetDir, exePath);
            else
                Install(targetDir, exePath);
            Console.WriteLine();
            Console.WriteLine("Готово.");
            return 0;
        }
        catch (Exception ex)
        {
            Console.WriteLine();
            Console.WriteLine("ОШИБКА: " + ex.Message);
            return 1;
        }
        finally
        {
            if (Environment.UserInteractive && !Console.IsInputRedirected)
            {
                Console.WriteLine();
                Console.Write("Нажмите Enter для выхода...");
                try { Console.ReadLine(); } catch { /* ignore */ }
            }
        }
    }

    private static void Install(string targetDir, string exePath)
    {
        Step(1, 4, "Создаём папку приложения");
        Directory.CreateDirectory(targetDir);

        Step(2, 4, "Распаковываем приложение");
        using var resource = Assembly.GetExecutingAssembly().GetManifestResourceStream(PayloadResource)
            ?? throw new InvalidOperationException("В установщике не найдено тело приложения");
        using (var output = new FileStream(exePath, FileMode.Create, FileAccess.Write, FileShare.None))
            resource.CopyTo(output);
        if (new FileInfo(exePath).Length < 10_000)
            throw new InvalidOperationException("Распакованный файл приложения слишком мал");

        Step(3, 4, "Создаём ярлыки");
        var shell = CreateShell();
        var programs = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "FrameCalc");
        Directory.CreateDirectory(programs);
        MakeShortcut(shell, Path.Combine(programs, "Калькулятор каркасного дома.lnk"), exePath, targetDir, "", "Калькулятор стоимости каркасного дома");
        MakeShortcut(shell, Path.Combine(programs, "Удалить FrameCalc.lnk"), exePath, targetDir, "--uninstall", "Удалить приложение");
        var desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        if (!string.IsNullOrWhiteSpace(desktop))
            MakeShortcut(shell, Path.Combine(desktop, "Калькулятор каркасного дома.lnk"), exePath, targetDir, "", AppName);

        Step(4, 4, "Регистрируем приложение");
        using var key = Registry.CurrentUser.CreateSubKey(RegistryKey);
        key.SetValue("DisplayName", AppName);
        key.SetValue("DisplayVersion", "1.0.0");
        key.SetValue("Publisher", "FrameCalc");
        key.SetValue("DisplayIcon", exePath);
        key.SetValue("UninstallString", $"\"{GetInstallerPath()}\" --uninstall");
        key.SetValue("InstallLocation", targetDir);
        key.SetValue("EstimatedSize", new FileInfo(exePath).Length / 1024, RegistryValueKind.DWord);

        Console.WriteLine();
        Console.WriteLine($"  Приложение установлено: {exePath}");
        Console.WriteLine("  Ярлыки добавлены в меню «Пуск» и на рабочий стол.");
        Console.WriteLine("  Удаление доступно через «Параметры → Приложения» или ярлык «Удалить FrameCalc».");
    }

    private static void Uninstall(string targetDir, string exePath)
    {
        Step(1, 3, "Удаляем ярлыки");
        var programs = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "FrameCalc");
        DeleteIfExists(Path.Combine(programs, "Калькулятор каркасного дома.lnk"));
        DeleteIfExists(Path.Combine(programs, "Удалить FrameCalc.lnk"));
        var desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        if (!string.IsNullOrWhiteSpace(desktop))
            DeleteIfExists(Path.Combine(desktop, "Калькулятор каркасного дома.lnk"));
        if (Directory.Exists(programs) && !Directory.EnumerateFileSystemEntries(programs).Any())
            Directory.Delete(programs);

        Step(2, 3, "Удаляем файлы приложения");
        DeleteIfExists(exePath);
        if (Directory.Exists(targetDir) && !Directory.EnumerateFileSystemEntries(targetDir).Any()
            && targetDir.EndsWith("FrameCalc", StringComparison.OrdinalIgnoreCase))
            Directory.Delete(targetDir);

        Step(3, 3, "Удаляем регистрацию");
        Registry.CurrentUser.DeleteSubKeyTree(RegistryKey, false);
        Console.WriteLine();
        Console.WriteLine("  Приложение удалено с компьютера.");
    }

    private static string GetInstallerPath()
    {
        var path = Environment.ProcessPath;
        return !string.IsNullOrWhiteSpace(path) && path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
            ? path
            : Path.Combine(AppContext.BaseDirectory, "Setup.exe");
    }

    private static dynamic CreateShell()
    {
        var type = Type.GetTypeFromProgID("WScript.Shell")
            ?? throw new InvalidOperationException("Не удалось создать COM-объект WScript.Shell");
        return Activator.CreateInstance(type)!;
    }

    private static void MakeShortcut(dynamic shell, string path, string target, string workingDir, string args, string description)
    {
        dynamic shortcut = shell.CreateShortcut(path);
        shortcut.TargetPath = target;
        shortcut.WorkingDirectory = workingDir;
        shortcut.Arguments = args;
        shortcut.Description = description;
        shortcut.IconLocation = target + ",0";
        shortcut.Save();
    }

    private static void DeleteIfExists(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        catch (Exception ex) { Console.WriteLine($"  Не удалось удалить {path}: {ex.Message}"); }
    }

    private static void Step(int current, int total, string text)
        => Console.WriteLine($"  [{current}/{total}] {text}");

    private static string? GetArg(string[] args, string name)
    {
        for (var i = 0; i < args.Length - 1; i++)
            if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase))
                return args[i + 1];
        return null;
    }
}

using System.Text;
using Foundry.App.Loader.Services;

namespace Foundry.App.Loader;

/// <summary>
///     One-time utility to apply markdown lint fixes to all existing vault files.
///     Run via: dotnet run -- --lint-vault {vaultPath}.
/// </summary>
public static class LintVault
{
    private static readonly Encoding Utf8NoBom = new UTF8Encoding(false);

    public static void Run(string vaultPath)
    {
        if (!Directory.Exists(vaultPath))
        {
            Console.WriteLine($"[error] Vault path not found: {vaultPath}");
            return;
        }

        var files = Directory.GetFiles(vaultPath, "*.md", SearchOption.AllDirectories)
            .Where(f => !Path.GetFileName(f).Equals("README.md", StringComparison.OrdinalIgnoreCase) &&
                        !Path.GetFileName(f).Equals("index.md", StringComparison.OrdinalIgnoreCase))
            .OrderBy(f => f)
            .ToList();

        Console.WriteLine($"Linting {files.Count} markdown file(s) in {vaultPath}...");
        Console.WriteLine();

        var changed = 0;

        foreach (var filePath in files)
        {
            // Read raw bytes to detect BOM — File.ReadAllText silently strips it.
            var rawBytes = File.ReadAllBytes(filePath);
            var hasBom = rawBytes.Length >= 3
                         && rawBytes[0] == 0xEF
                         && rawBytes[1] == 0xBB
                         && rawBytes[2] == 0xBF;

            var original = File.ReadAllText(filePath);
            var fixed_ = MarkdownLintService.Fix(original);

            if (fixed_ != original || hasBom)
            {
                File.WriteAllText(filePath, fixed_, Utf8NoBom);
                changed++;
                var relativePath = Path.GetRelativePath(vaultPath, filePath);
                Console.WriteLine($"  [fixed] {relativePath}");
            }
        }

        Console.WriteLine();
        Console.WriteLine($"Done. {changed} of {files.Count} file(s) modified.");
    }
}

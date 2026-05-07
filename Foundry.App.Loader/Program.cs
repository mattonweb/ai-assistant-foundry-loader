using System.Text.Json;
using Foundry.App.Loader;
using Foundry.App.Loader.Entities;
using Foundry.App.Loader.Repositories;
using Foundry.App.Loader.Services;

// ── Utility commands ─────────────────────────────────────────────────────────
if (args.Length == 2 && args[0] == "--lint-vault")
{
    LintVault.Run(args[1]);
    return;
}

if (args.Length == 1 && args[0] == "--regenerate-index")
{
    // Quick path to regenerate index files without processing any repos.
    // Useful after manual vault edits (merges, renames, frontmatter changes).
    var cfgJson = await File.ReadAllTextAsync("repos.json");
    var cfg = JsonSerializer.Deserialize<AppConfig>(cfgJson, new JsonSerializerOptions
    {
        PropertyNameCaseInsensitive = true,
    }) ?? throw new InvalidOperationException("Could not read repos.json.");
    var vault = new VaultRepository(cfg);
    var idx = new IndexService(cfg, vault);
    Console.WriteLine("Regenerating index files...");
    idx.Regenerate();
    Console.WriteLine("Done.");
    return;
}

if (args.Length >= 1 && args[0] == "--clean-symlinks")
{
    // Removes git-symlink artifacts that the loader wrote into the vault before it
    // learned to skip mode-120000 blobs. Default is dry-run; pass --apply to execute.
    var apply = args.Length >= 2 && args[1] == "--apply";

    var cfgJson = await File.ReadAllTextAsync("repos.json");
    var cfg = JsonSerializer.Deserialize<AppConfig>(cfgJson, new JsonSerializerOptions
    {
        PropertyNameCaseInsensitive = true,
    }) ?? throw new InvalidOperationException("Could not read repos.json.");

    CleanSymlinks.Run(cfg, apply);
    return;
}

// ── Load config ───────────────────────────────────────────────────────────────
const string ConfigFile = "repos.json";

if (!File.Exists(ConfigFile))
{
    Console.WriteLine($"[error] {ConfigFile} not found. Add it to the same folder as the tool.");
    return;
}

AppConfig config;
try
{
    var configJson = await File.ReadAllTextAsync(ConfigFile);
    config = JsonSerializer.Deserialize<AppConfig>(configJson, new JsonSerializerOptions
    {
        PropertyNameCaseInsensitive = true,
    }) ?? throw new InvalidOperationException("Deserialization returned null.");
}
catch (Exception ex)
{
    Console.WriteLine($"[error] Could not read {ConfigFile}: {ex.Message}");
    return;
}

if (!Directory.Exists(config.VaultPath))
{
    Console.WriteLine($"[error] Vault path not found: {config.VaultPath}");
    Console.WriteLine("Create the folder or update vaultPath in repos.json.");
    return;
}

if (config.Repos.Count == 0)
{
    Console.WriteLine("[error] No repos listed in repos.json.");
    return;
}

// ── Wire up dependencies ──────────────────────────────────────────────────────
var githubRepo = new GitHubRepository(config);
var vaultRepo = new VaultRepository(config);
var fuzzyService = new FuzzyMatchService();
var indexService = new IndexService(config, vaultRepo);

// ── Run ───────────────────────────────────────────────────────────────────────
var manifest = vaultRepo.LoadManifest();
var anyChanges = false;

Console.WriteLine();
Console.WriteLine("ai-assistant-foundry-loader");
Console.WriteLine(new string('═', 52));
Console.WriteLine($"  Scan modes: {string.Join(", ", config.ScanModes)}");

foreach (var repoSlug in config.Repos)
{
    var parts = repoSlug.Split('/');
    if (parts.Length != 2)
    {
        Console.WriteLine($"[invalid] '{repoSlug}' — expected format is owner/repo. Skipping.");
        continue;
    }

    var owner = parts[0];
    var repoName = parts[1];

    Console.WriteLine();
    Console.WriteLine($"Repo: {repoSlug}");

    // Discover skills and instruction files from GitHub
    List<DiscoveredSkill> discovered;
    try
    {
        discovered = await githubRepo.DiscoverSkillsAsync(owner, repoName);
    }
    catch (Exception ex)
    {
        Console.WriteLine($"  [error] {ex.Message}");
        continue;
    }

    if (discovered.Count == 0)
    {
        Console.WriteLine("  No skills or instruction files found.");
        continue;
    }

    // Separate already-archived from new so we can show an accurate total.
    var alreadyArchived = discovered
        .Where(d => VaultRepository.IsAlreadyArchived(manifest, owner, repoName, d.RepoPath))
        .ToList();
    var pending = discovered
        .Where(d => !VaultRepository.IsAlreadyArchived(manifest, owner, repoName, d.RepoPath))
        .ToList();

    Console.WriteLine($"  Found {discovered.Count} item(s) ({alreadyArchived.Count} already archived, {pending.Count} new).");

    foreach (var archived in alreadyArchived)
    {
        Console.WriteLine($"  [skip] {archived.DisplayName} — already in vault.");
    }

    var itemNumber = 0;
    foreach (var skill in pending)
    {
        itemNumber++;

        // Fuzzy match + interactive prompt
        var existingGroups = vaultRepo.GetExistingGroups();
        var groupName = fuzzyService.PromptForGroup(
            repoSlug,
            skill.DisplayName,
            existingGroups,
            itemNumber,
            pending.Count,
            skill.Kind);

        if (groupName is null)
        {
            Console.WriteLine("  [skip] Skipped by user.");
            continue;
        }

        // Download files
        Console.WriteLine($"  Downloading {skill.DisplayName}...");

        List<SkillFile> files;
        try
        {
            files = skill.Kind switch
            {
                SkillKind.Folder => await githubRepo.DownloadSkillFilesAsync(
                    owner,
                    repoName,
                    skill.DisplayName,
                    skill.TreeSha!),
                SkillKind.InstructionFile => new List<SkillFile>
                {
                    await githubRepo.DownloadSingleFileAsync(
                        owner,
                        repoName,
                        skill.BlobSha!,
                        skill.FileName),
                },
                _ => throw new InvalidOperationException($"Unknown skill kind: {skill.Kind}"),
            };
        }
        catch (Exception ex)
        {
            Console.WriteLine($"  [error] Download failed: {ex.Message}");
            continue;
        }

        // Lint markdown files before writing to vault
        foreach (var file in files.Where(f => f.Extension == ".md"))
        {
            file.Content = MarkdownLintService.Fix(file.Content);
        }

        if (files.Count == 0)
        {
            Console.WriteLine("  [warning] No allowed files found. Nothing written.");
            continue;
        }

        // Write to vault
        vaultRepo.EnsureGroupDirectory(groupName);
        vaultRepo.WriteSkillFiles(groupName, owner, skill.DisplayName, files);

        // Record in manifest immediately so progress survives an interrupted run.
        // Store the full repo path so deduplication works correctly across runs.
        manifest.Sources.Add(new SkillSource
        {
            Owner = owner,
            Repo = repoName,
            SkillFolder = skill.RepoPath,
            GroupName = groupName,
            ArchivedAt = DateTime.UtcNow,
        });
        vaultRepo.SaveManifest(manifest);

        anyChanges = true;
        Console.WriteLine($"  [done] {files.Count} file(s) → {groupName}/{owner}/{skill.DisplayName}/");
    }
}

// ── Regenerate index files ────────────────────────────────────────────────────
if (anyChanges)
{
    Console.WriteLine();
    Console.WriteLine("Regenerating index files...");
    indexService.Regenerate();
}

Console.WriteLine();
Console.WriteLine("Done. Open GitHub Desktop to review and push changes to ai-assistant-foundry.");
Console.WriteLine();

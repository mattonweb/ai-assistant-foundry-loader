using System.Text.Json;
using Foundry.App.Loader.Entities;
using Foundry.App.Loader.Repositories;
using Foundry.App.Loader.Services;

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

    // Fetch skill folders from GitHub
    List<(string FolderName, string Sha)> skillFolders;
    try
    {
        skillFolders = await githubRepo.GetSkillFoldersAsync(owner, repoName);
    }
    catch (Exception ex)
    {
        Console.WriteLine($"  [error] {ex.Message}");
        continue;
    }

    if (skillFolders.Count == 0)
    {
        Console.WriteLine($"  No skill folders found (looking for folders containing {config.SkillFileName}).");
        continue;
    }

    // Separate already-archived from new so we can show an accurate total.
    var alreadyArchived = skillFolders
        .Where(sf => VaultRepository.IsAlreadyArchived(manifest, owner, repoName, sf.FolderName))
        .ToList();
    var pending = skillFolders
        .Where(sf => !VaultRepository.IsAlreadyArchived(manifest, owner, repoName, sf.FolderName))
        .ToList();

    Console.WriteLine($"  Found {skillFolders.Count} skill(s) ({alreadyArchived.Count} already archived, {pending.Count} new).");

    foreach (var (skillFolderPath, _) in alreadyArchived)
    {
        var name = skillFolderPath.Contains('/')
            ? skillFolderPath[(skillFolderPath.LastIndexOf('/') + 1)..]
            : skillFolderPath;
        Console.WriteLine($"  [skip] {name} — already in vault.");
    }

    var skillNumber = 0;
    foreach (var (skillFolderPath, folderSha) in pending)
    {
        skillNumber++;

        // Use the leaf folder name for the vault directory (e.g. "code-reviewer" from
        // "plugins/antigravity-awesome-skills-claude/skills/code-reviewer").
        var skillFolder = skillFolderPath.Contains('/')
            ? skillFolderPath[(skillFolderPath.LastIndexOf('/') + 1)..]
            : skillFolderPath;

        // Fuzzy match + interactive prompt
        var existingGroups = vaultRepo.GetExistingGroups();
        var groupName = fuzzyService.PromptForGroup(
            repoSlug,
            skillFolder,
            existingGroups,
            skillNumber,
            pending.Count);

        if (groupName is null)
        {
            Console.WriteLine("  [skip] Skipped by user.");
            continue;
        }

        // Download all allowed files from the skill folder
        Console.WriteLine($"  Downloading {skillFolder}...");

        List<SkillFile> files;
        try
        {
            files = await githubRepo.DownloadSkillFilesAsync(owner, repoName, skillFolder, folderSha);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"  [error] Download failed: {ex.Message}");
            continue;
        }

        if (files.Count == 0)
        {
            Console.WriteLine("  [warning] No allowed files found in skill folder. Nothing written.");
            continue;
        }

        // Write to vault
        vaultRepo.EnsureGroupDirectory(groupName);
        vaultRepo.WriteSkillFiles(groupName, owner, skillFolder, files);

        // Record in manifest immediately so progress survives an interrupted run.
        // Store the full path so deduplication works correctly across runs.
        manifest.Sources.Add(new SkillSource
        {
            Owner = owner,
            Repo = repoName,
            SkillFolder = skillFolderPath,
            GroupName = groupName,
            ArchivedAt = DateTime.UtcNow,
        });
        vaultRepo.SaveManifest(manifest);

        anyChanges = true;
        Console.WriteLine($"  [done] {files.Count} file(s) → {groupName}/{owner}/{skillFolder}/");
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

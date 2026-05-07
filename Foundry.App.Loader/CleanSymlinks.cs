using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Foundry.App.Loader.Entities;
using Foundry.App.Loader.Repositories;
using Foundry.App.Loader.Services;

namespace Foundry.App.Loader;

/// <summary>
///     One-time utility to remove symlink-content artifacts that were written into the vault
///     before <see cref="GitHubRepository"/> learned to skip git symlinks (mode 120000).
///
///     A symlink artifact is a file whose entire content is a single relative path string
///     beginning with "../" or "..\" — the literal payload of a git symlink blob. The loader
///     used to copy these as if they were regular files.
///
///     Detection rule (verified against the live vault before deployment):
///       - File size &lt; 512 bytes
///       - Content (after BOM/whitespace trim) is a single line
///       - Content matches ^\.\.[/\\][^\r\n]+$
///
///     No legitimate skill content satisfies all three.
/// </summary>
public static class CleanSymlinks
{
    private const int MaxSymlinkBytes = 512;
    private const int MaxSurvivingFileBytes = 2048;
    private const string ManifestFileName = "_sources.json";
    private const char Utf8Bom = '﻿';

    private static readonly Regex SymlinkContentRegex = new (
        @"^\.\.[/\\][^\r\n]+$",
        RegexOptions.Compiled);

    private static readonly JsonSerializerOptions JsonOptions = new ()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
    };

    public static void Run(AppConfig config, bool apply)
    {
        if (!Directory.Exists(config.VaultPath))
        {
            Console.WriteLine($"[error] Vault path not found: {config.VaultPath}");
            return;
        }

        Console.WriteLine($"Scanning {config.VaultPath} for symlink artifacts...");
        Console.WriteLine();

        var symlinkFiles = DiscoverSymlinks(config.VaultPath);
        Console.WriteLine($"Found {symlinkFiles.Count} file(s) matching symlink pattern.");

        if (symlinkFiles.Count == 0)
        {
            Console.WriteLine("Nothing to clean.");
            return;
        }

        var manifestPath = Path.Combine(config.VaultPath, ManifestFileName);
        var manifest = LoadManifest(manifestPath);

        var plan = BuildPlan(symlinkFiles, manifest, config);
        PrintPlan(plan);

        if (!apply)
        {
            Console.WriteLine();
            Console.WriteLine("Dry run only. Re-run with --apply to execute.");
            return;
        }

        Console.WriteLine();
        Console.WriteLine("Applying changes...");
        ExecutePlan(plan, manifest, manifestPath, config);

        var vault = new VaultRepository(config);
        var index = new IndexService(config, vault);
        Console.WriteLine();
        Console.WriteLine("Regenerating index files...");
        index.Regenerate();

        Console.WriteLine();
        Console.WriteLine("Done.");
    }

    /// <summary>
    ///     Walks the vault and returns absolute paths of every file whose content matches
    ///     the symlink-artifact pattern. Hidden directories (any segment starting with '.')
    ///     are skipped, so .git, .obsidian, etc. are never read.
    /// </summary>
    private static List<string> DiscoverSymlinks(string vaultPath)
    {
        var results = new List<string>();

        foreach (var path in Directory.EnumerateFiles(vaultPath, "*", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(vaultPath, path);
            var segments = rel.Split(new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar }, StringSplitOptions.None);
            if (segments.Any(s => s.StartsWith('.')))
            {
                continue;
            }

            FileInfo info;
            try
            {
                info = new FileInfo(path);
            }
            catch
            {
                continue;
            }

            if (info.Length == 0 || info.Length > MaxSymlinkBytes)
            {
                continue;
            }

            string content;
            try
            {
                content = File.ReadAllText(path);
            }
            catch
            {
                continue;
            }

            var trimmed = content.TrimStart(Utf8Bom).Trim();

            if (SymlinkContentRegex.IsMatch(trimmed))
            {
                results.Add(path);
            }
        }

        return results;
    }

    private sealed class CleanupPlan
    {
        public string VaultPath { get; init; } = string.Empty;

        public List<SkillFolderDeletion> FolderDeletions { get; init; } = new ();

        public List<string> FileOnlyDeletions { get; init; } = new ();

        public List<string> OrphanSymlinks { get; init; } = new ();

        public List<string> AbortedFolders { get; init; } = new ();

        public List<string> EmptyOwnerFolders { get; init; } = new ();
    }

    private sealed class SkillFolderDeletion
    {
        public string AbsolutePath { get; init; } = string.Empty;

        public string GroupName { get; init; } = string.Empty;

        public string Owner { get; init; } = string.Empty;

        public string SkillName { get; init; } = string.Empty;

        public List<string> AllFiles { get; init; } = new ();

        public List<string> SymlinkFiles { get; init; } = new ();

        public List<SkillSource> ManifestMatches { get; init; } = new ();

        public bool MatchedViaFallback { get; init; }
    }

    /// <summary>
    ///     Groups discovered symlink files by their containing 3-level skill folder
    ///     (vault/{group}/{owner}/{skill}/...). Folders whose SKILL.md is itself a symlink
    ///     are queued for full deletion, after a paranoid check that no unexpectedly large
    ///     non-symlink file is hiding inside. Folders where only sibling files are symlinks
    ///     produce file-only deletions instead.
    /// </summary>
    private static CleanupPlan BuildPlan(
        List<string> symlinkFiles,
        SkillSourceManifest manifest,
        AppConfig config)
    {
        var skillFolders = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        var orphans = new List<string>();

        foreach (var symlink in symlinkFiles)
        {
            var rel = Path.GetRelativePath(config.VaultPath, symlink);
            var parts = rel.Split(new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar }, StringSplitOptions.None);

            if (parts.Length < 4)
            {
                orphans.Add(symlink);
                continue;
            }

            var skillFolder = Path.Combine(config.VaultPath, parts[0], parts[1], parts[2]);
            if (!Directory.Exists(skillFolder))
            {
                orphans.Add(symlink);
                continue;
            }

            if (!skillFolders.TryGetValue(skillFolder, out var list))
            {
                list = new List<string>();
                skillFolders[skillFolder] = list;
            }

            list.Add(symlink);
        }

        var folderDeletions = new List<SkillFolderDeletion>();
        var fileOnlyDeletions = new List<string>();
        var aborted = new List<string>();

        foreach (var (skillFolder, symlinks) in skillFolders)
        {
            var skillMdPath = Path.Combine(skillFolder, config.SkillFileName);
            var skillMdIsSymlink = symlinks.Any(s =>
                s.Equals(skillMdPath, StringComparison.OrdinalIgnoreCase) ||
                Path.GetFileName(s).Equals(config.SkillFileName, StringComparison.OrdinalIgnoreCase));

            if (!skillMdIsSymlink)
            {
                fileOnlyDeletions.AddRange(symlinks);
                continue;
            }

            var allFiles = Directory.EnumerateFiles(skillFolder, "*", SearchOption.AllDirectories).ToList();
            var symlinkSet = new HashSet<string>(symlinks, StringComparer.OrdinalIgnoreCase);
            var unexpected = allFiles.FirstOrDefault(f =>
                !symlinkSet.Contains(f) &&
                new FileInfo(f).Length > MaxSurvivingFileBytes);

            if (unexpected is not null)
            {
                var unexpectedRel = Path.GetRelativePath(config.VaultPath, unexpected);
                aborted.Add($"{Path.GetRelativePath(config.VaultPath, skillFolder)} (contains real-looking file: {unexpectedRel}, {new FileInfo(unexpected).Length} bytes)");
                continue;
            }

            var relParts = Path.GetRelativePath(config.VaultPath, skillFolder)
                .Split(new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar }, StringSplitOptions.None);
            if (relParts.Length != 3)
            {
                aborted.Add($"{skillFolder} (depth != 3; cannot match manifest)");
                continue;
            }

            var groupName = relParts[0];
            var owner = relParts[1];
            var skillName = relParts[2];

            // Strict match: GroupName + Owner + last-segment(SkillFolder).
            var manifestMatches = manifest.Sources
                .Where(s =>
                    s.GroupName.Equals(groupName, StringComparison.OrdinalIgnoreCase) &&
                    s.Owner.Equals(owner, StringComparison.OrdinalIgnoreCase) &&
                    LastSegment(s.SkillFolder).Equals(skillName, StringComparison.OrdinalIgnoreCase))
                .ToList();

            // Fallback: if strict match found nothing, try Owner + last-segment only.
            // This handles folders that the user moved between groups after archiving — the
            // manifest still records the original group, but the on-disk path no longer matches.
            // We only accept the fallback when exactly one entry matches; ambiguous cases stay orphan.
            var matchedViaFallback = false;
            if (manifestMatches.Count == 0)
            {
                var fallback = manifest.Sources
                    .Where(s =>
                        s.Owner.Equals(owner, StringComparison.OrdinalIgnoreCase) &&
                        LastSegment(s.SkillFolder).Equals(skillName, StringComparison.OrdinalIgnoreCase))
                    .ToList();

                if (fallback.Count == 1)
                {
                    manifestMatches = fallback;
                    matchedViaFallback = true;
                }
            }

            folderDeletions.Add(new SkillFolderDeletion
            {
                AbsolutePath = skillFolder,
                GroupName = groupName,
                Owner = owner,
                SkillName = skillName,
                AllFiles = allFiles,
                SymlinkFiles = symlinks,
                ManifestMatches = manifestMatches,
                MatchedViaFallback = matchedViaFallback,
            });
        }

        // Identify owner-level folders (vault/{group}/{owner}) that should be removed.
        // An owner folder qualifies only if, AFTER this run's skill-folder deletions are
        // applied, it would contain zero entries — no loose files, no remaining subfolders.
        // Group folders are never touched. Owner folders with surviving content are never touched.
        var emptyOwnerFolders = new List<string>();
        var deletedSkillPaths = new HashSet<string>(
            folderDeletions.Select(d => d.AbsolutePath),
            StringComparer.OrdinalIgnoreCase);

        // Candidate owners: parents of any skill we're about to delete, PLUS every existing
        // owner folder in the vault (so we also sweep up already-empty owners left by prior runs).
        var candidateOwners = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var del in folderDeletions)
        {
            candidateOwners.Add(Path.GetDirectoryName(del.AbsolutePath)!);
        }

        foreach (var groupDir in Directory.EnumerateDirectories(config.VaultPath))
        {
            if (Path.GetFileName(groupDir).StartsWith('.'))
            {
                continue;
            }

            foreach (var ownerDir in Directory.EnumerateDirectories(groupDir))
            {
                candidateOwners.Add(ownerDir);
            }
        }

        foreach (var ownerDir in candidateOwners)
        {
            if (!Directory.Exists(ownerDir))
            {
                continue;
            }

            // Defense: require this directory to be exactly two levels deep relative to vault.
            var relParts = Path.GetRelativePath(config.VaultPath, ownerDir)
                .Split(new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar }, StringSplitOptions.None);
            if (relParts.Length != 2)
            {
                continue;
            }

            var hasLooseFiles = Directory.EnumerateFiles(ownerDir).Any();
            if (hasLooseFiles)
            {
                continue;
            }

            var remainingSubdirs = Directory.EnumerateDirectories(ownerDir)
                .Where(s => !deletedSkillPaths.Contains(s))
                .ToList();

            if (remainingSubdirs.Count == 0)
            {
                emptyOwnerFolders.Add(ownerDir);
            }
        }

        return new CleanupPlan
        {
            VaultPath = config.VaultPath,
            FolderDeletions = folderDeletions,
            FileOnlyDeletions = fileOnlyDeletions,
            OrphanSymlinks = orphans,
            AbortedFolders = aborted,
            EmptyOwnerFolders = emptyOwnerFolders,
        };
    }

    private static void PrintPlan(CleanupPlan plan)
    {
        Console.WriteLine();
        Console.WriteLine("=== Plan ===");
        Console.WriteLine($"  Skill folders to delete    : {plan.FolderDeletions.Count}");
        Console.WriteLine($"  Sibling files to delete    : {plan.FileOnlyDeletions.Count}");
        Console.WriteLine($"  Empty owners to remove     : {plan.EmptyOwnerFolders.Count}");
        Console.WriteLine($"  Orphan symlinks (skipped)  : {plan.OrphanSymlinks.Count}");
        Console.WriteLine($"  Aborted (manual review)    : {plan.AbortedFolders.Count}");
        Console.WriteLine();

        if (plan.FolderDeletions.Count > 0)
        {
            Console.WriteLine("--- Skill folder deletions ---");
            foreach (var del in plan.FolderDeletions.OrderBy(d => d.AbsolutePath, StringComparer.OrdinalIgnoreCase))
            {
                var rel = Path.GetRelativePath(plan.VaultPath, del.AbsolutePath);
                Console.WriteLine($"  [DELETE FOLDER] {rel}");

                foreach (var file in del.AllFiles.OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
                {
                    var fileRel = Path.GetRelativePath(plan.VaultPath, file);
                    var marker = del.SymlinkFiles.Contains(file, StringComparer.OrdinalIgnoreCase) ? "symlink" : "other";
                    Console.WriteLine($"    - {fileRel} [{marker}]");
                }

                if (del.ManifestMatches.Count == 0)
                {
                    Console.WriteLine($"    [manifest] no matching entry (orphan folder on disk)");
                }
                else if (del.ManifestMatches.Count == 1)
                {
                    var m = del.ManifestMatches[0];
                    var tag = del.MatchedViaFallback ? "manifest -*" : "manifest -";
                    var note = del.MatchedViaFallback ? $" (fallback match; manifest GroupName='{m.GroupName}' differs from disk)" : string.Empty;
                    Console.WriteLine($"    [{tag}] {m.Owner}/{m.Repo}/{m.SkillFolder}{note}");
                }
                else
                {
                    Console.WriteLine($"    [manifest !] {del.ManifestMatches.Count} entries match — will not modify manifest for this folder:");
                    foreach (var m in del.ManifestMatches)
                    {
                        Console.WriteLine($"      - {m.Owner}/{m.Repo}/{m.SkillFolder}");
                    }
                }
            }

            Console.WriteLine();
        }

        if (plan.FileOnlyDeletions.Count > 0)
        {
            Console.WriteLine("--- Sibling-only file deletions ---");
            foreach (var file in plan.FileOnlyDeletions.OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
            {
                Console.WriteLine($"  [DELETE FILE] {Path.GetRelativePath(plan.VaultPath, file)}");
            }

            Console.WriteLine();
        }

        if (plan.EmptyOwnerFolders.Count > 0)
        {
            Console.WriteLine("--- Empty owner folders to remove (after skill deletions) ---");
            foreach (var dir in plan.EmptyOwnerFolders.OrderBy(d => d, StringComparer.OrdinalIgnoreCase))
            {
                Console.WriteLine($"  [DELETE EMPTY OWNER] {Path.GetRelativePath(plan.VaultPath, dir)}");
            }

            Console.WriteLine();
        }

        if (plan.OrphanSymlinks.Count > 0)
        {
            Console.WriteLine("--- Orphan symlinks (NOT modified, manual review) ---");
            foreach (var file in plan.OrphanSymlinks.OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
            {
                Console.WriteLine($"  [SKIP] {Path.GetRelativePath(plan.VaultPath, file)}");
            }

            Console.WriteLine();
        }

        if (plan.AbortedFolders.Count > 0)
        {
            Console.WriteLine("--- Aborted folders (NOT deleted, manual review) ---");
            foreach (var entry in plan.AbortedFolders)
            {
                Console.WriteLine($"  [SKIP] {entry}");
            }

            Console.WriteLine();
        }
    }

    private static void ExecutePlan(
        CleanupPlan plan,
        SkillSourceManifest manifest,
        string manifestPath,
        AppConfig config)
    {
        var manifestRemoved = 0;

        foreach (var del in plan.FolderDeletions)
        {
            try
            {
                Directory.Delete(del.AbsolutePath, recursive: true);
                Console.WriteLine($"  [deleted folder] {Path.GetRelativePath(config.VaultPath, del.AbsolutePath)}");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"  [error] Could not delete {del.AbsolutePath}: {ex.Message}");
                continue;
            }

            // Only modify the manifest when matching is unambiguous.
            if (del.ManifestMatches.Count == 1)
            {
                manifest.Sources.Remove(del.ManifestMatches[0]);
                manifestRemoved++;
            }
        }

        foreach (var file in plan.FileOnlyDeletions)
        {
            try
            {
                File.Delete(file);
                Console.WriteLine($"  [deleted file] {Path.GetRelativePath(config.VaultPath, file)}");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"  [error] Could not delete {file}: {ex.Message}");
            }
        }

        foreach (var ownerDir in plan.EmptyOwnerFolders)
        {
            // Re-verify emptiness at apply time. State could have changed between plan
            // and apply (manual edits, parallel processes), so we never delete a parent
            // that has any remaining child — files or directories.
            if (!Directory.Exists(ownerDir))
            {
                continue;
            }

            var stillHasChildren = Directory.EnumerateFileSystemEntries(ownerDir).Any();
            if (stillHasChildren)
            {
                Console.WriteLine($"  [skipped owner] {Path.GetRelativePath(config.VaultPath, ownerDir)} — no longer empty at apply time");
                continue;
            }

            try
            {
                Directory.Delete(ownerDir, recursive: false);
                Console.WriteLine($"  [deleted empty owner] {Path.GetRelativePath(config.VaultPath, ownerDir)}");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"  [error] Could not delete owner {ownerDir}: {ex.Message}");
            }
        }

        SaveManifest(manifestPath, manifest);
        Console.WriteLine();
        Console.WriteLine($"  Removed {manifestRemoved} entry(ies) from {ManifestFileName}");
    }

    private static SkillSourceManifest LoadManifest(string path)
    {
        if (!File.Exists(path))
        {
            return new SkillSourceManifest();
        }

        try
        {
            var json = File.ReadAllText(path);
            return JsonSerializer.Deserialize<SkillSourceManifest>(json, JsonOptions)
                   ?? new SkillSourceManifest();
        }
        catch
        {
            Console.WriteLine($"[warning] Could not read {ManifestFileName}. Manifest will not be modified.");
            return new SkillSourceManifest();
        }
    }

    private static void SaveManifest(string path, SkillSourceManifest manifest)
    {
        var json = JsonSerializer.Serialize(manifest, JsonOptions);
        File.WriteAllText(path, json, Encoding.UTF8);
    }

    private static string LastSegment(string path)
    {
        var parts = path.Split(new[] { '/', '\\' }, StringSplitOptions.None);
        return parts.LastOrDefault(s => !string.IsNullOrEmpty(s)) ?? string.Empty;
    }
}

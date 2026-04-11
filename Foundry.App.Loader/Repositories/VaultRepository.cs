using System.Text;
using System.Text.Json;
using Foundry.App.Loader.Entities;

namespace Foundry.App.Loader.Repositories;

public class VaultRepository
{
    private static readonly JsonSerializerOptions JsonOptions = new ()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
    };

    private static readonly Encoding Utf8NoBom = new UTF8Encoding(false);

    private readonly AppConfig _config;
    private readonly string _manifestPath;

    public VaultRepository(AppConfig config)
    {
        _config = config;
        _manifestPath = Path.Combine(config.VaultPath, "_sources.json");
    }

    /// <summary>
    ///     Returns true if this exact skill (owner + repo + folder name) has already been archived.
    /// </summary>
    public static bool IsAlreadyArchived(SkillSourceManifest manifest, string owner, string repo, string skillFolder)
    {
        return manifest.Sources.Any(s =>
            s.Owner.Equals(owner, StringComparison.OrdinalIgnoreCase) &&
            s.Repo.Equals(repo, StringComparison.OrdinalIgnoreCase) &&
            s.SkillFolder.Equals(skillFolder, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    ///     Returns all skill group folders in the vault, each with their list of owner/skill-folder variants.
    ///     Skips hidden folders (starting with '.').
    /// </summary>
    public List<SkillGroup> GetExistingGroups()
    {
        var groups = new List<SkillGroup>();
        var vaultDir = new DirectoryInfo(_config.VaultPath);

        if (!vaultDir.Exists)
        {
            return groups;
        }

        foreach (var groupDir in vaultDir.GetDirectories().OrderBy(d => d.Name))
        {
            if (groupDir.Name.StartsWith('.'))
            {
                continue;
            }

            var variants = new List<SkillVariant>();

            foreach (var ownerDir in groupDir.GetDirectories().OrderBy(d => d.Name))
            {
                foreach (var skillDir in ownerDir.GetDirectories().OrderBy(d => d.Name))
                {
                    // Detect the primary marker file: SKILL.md or the first .instructions.md.
                    var markerFile = skillDir.GetFiles(_config.SkillFileName).FirstOrDefault()
                                    ?? skillDir.GetFiles($"*{_config.InstructionFilePattern}").FirstOrDefault();

                    variants.Add(new SkillVariant
                    {
                        Owner = ownerDir.Name,
                        SkillFolder = skillDir.Name,
                        MarkerFile = markerFile?.Name ?? _config.SkillFileName,
                    });
                }
            }

            groups.Add(new SkillGroup
            {
                GroupName = groupDir.Name,
                Variants = variants,
            });
        }

        return groups;
    }

    /// <summary>
    ///     Loads the _sources.json manifest that tracks what has already been archived.
    ///     Returns an empty manifest if the file does not exist yet.
    /// </summary>
    public SkillSourceManifest LoadManifest()
    {
        if (!File.Exists(_manifestPath))
        {
            return new SkillSourceManifest();
        }

        try
        {
            var json = File.ReadAllText(_manifestPath);
            return JsonSerializer.Deserialize<SkillSourceManifest>(json, JsonOptions)
                   ?? new SkillSourceManifest();
        }
        catch
        {
            Console.WriteLine("[warning] Could not read _sources.json. Starting with empty manifest.");
            return new SkillSourceManifest();
        }
    }

    /// <summary>
    ///     Persists the manifest back to _sources.json.
    ///     Called immediately after each successful skill archive so progress is never lost.
    /// </summary>
    public void SaveManifest(SkillSourceManifest manifest)
    {
        var json = JsonSerializer.Serialize(manifest, JsonOptions);
        File.WriteAllText(_manifestPath, json, System.Text.Encoding.UTF8);
    }

    /// <summary>
    ///     Writes all downloaded skill files into the vault under {groupName}/{owner}/{skillFolder}/.
    ///     Recreates the original subfolder structure (e.g. references/, scripts/).
    /// </summary>
    public void WriteSkillFiles(string groupName, string owner, string skillFolder, List<SkillFile> files)
    {
        foreach (var file in files)
        {
            var targetPath = Path.Combine(_config.VaultPath, groupName, owner, skillFolder, file.RelativePath);
            var targetDir = Path.GetDirectoryName(targetPath)!;

            Directory.CreateDirectory(targetDir);
            File.WriteAllText(targetPath, file.Content, Utf8NoBom);
        }
    }

    /// <summary>
    ///     Creates the group folder if it does not already exist.
    /// </summary>
    public void EnsureGroupDirectory(string groupName)
    {
        Directory.CreateDirectory(Path.Combine(_config.VaultPath, groupName));
    }
}

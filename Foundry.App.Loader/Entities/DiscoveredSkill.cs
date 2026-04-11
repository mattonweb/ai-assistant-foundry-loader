namespace Foundry.App.Loader.Entities;

/// <summary>
///     Distinguishes between a SKILL.md-based folder and a standalone .instructions.md file.
/// </summary>
public enum SkillKind
{
    /// <summary>A folder containing a SKILL.md marker and optional supporting files.</summary>
    Folder,

    /// <summary>A single .instructions.md file (e.g. clean-architecture.instructions.md).</summary>
    InstructionFile,
}

/// <summary>
///     A skill or instruction file discovered in a GitHub repository.
///     Represents the unit of work for the interactive archival flow.
/// </summary>
public class DiscoveredSkill
{
    /// <summary>
    ///     Gets or sets the human-readable name shown in the interactive prompt.
    ///     For folders this is the leaf folder name (e.g. "code-reviewer").
    ///     For instruction files this is the filename minus the .instructions.md suffix
    ///     (e.g. "clean-architecture").
    /// </summary>
    public string DisplayName { get; set; } = string.Empty;

    /// <summary>
    ///     Gets or sets the full path within the repo, used for manifest deduplication.
    ///     For folders: "plugins/.../code-reviewer".
    ///     For instruction files: "instructions/clean-architecture.instructions.md".
    /// </summary>
    public string RepoPath { get; set; } = string.Empty;

    /// <summary>
    ///     Gets or sets the original filename for instruction files
    ///     (e.g. "clean-architecture.instructions.md"). Empty for folder-based skills.
    /// </summary>
    public string FileName { get; set; } = string.Empty;

    /// <summary>Gets or sets whether this is a folder-based skill or a standalone instruction file.</summary>
    public SkillKind Kind { get; set; }

    /// <summary>Gets or sets the Git tree SHA for folder-based skills. Null for instruction files.</summary>
    public string? TreeSha { get; set; }

    /// <summary>Gets or sets the Git blob SHA for instruction files. Null for folder-based skills.</summary>
    public string? BlobSha { get; set; }
}

namespace Foundry.App.Loader.Entities;

/// <summary>
///     A group folder in the vault (e.g. "software-engineer").
///     Each variant is an owner/skill-folder pair representing a downloaded skill.
/// </summary>
public class SkillGroup
{
    public string GroupName { get; set; } = string.Empty;

    /// <summary>
    ///     Gets or sets alternative names for this group, read from the README.md frontmatter.
    ///     Used by fuzzy matching to improve skill-to-group assignment.
    /// </summary>
    public List<string> Aliases { get; set; } = new ();

    public List<SkillVariant> Variants { get; set; } = new ();
}

/// <summary>
///     A single skill variant within a group, identified by its GitHub owner and skill folder name.
/// </summary>
public class SkillVariant
{
    public string Owner { get; set; } = string.Empty;

    public string SkillFolder { get; set; } = string.Empty;

    /// <summary>
    ///     Gets or sets the primary file to link to in index files.
    ///     For skill folders this is "SKILL.md"; for instruction files it is the full filename
    ///     (e.g. "clean-architecture.instructions.md").
    /// </summary>
    public string MarkerFile { get; set; } = string.Empty;
}

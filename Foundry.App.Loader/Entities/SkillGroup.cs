namespace Foundry.App.Loader.Entities;

/// <summary>
///     A group folder in the vault (e.g. "software-engineer").
///     Each variant is an owner/skill-folder pair representing a downloaded skill.
/// </summary>
public class SkillGroup
{
    public string GroupName { get; set; } = string.Empty;

    public List<SkillVariant> Variants { get; set; } = new ();
}

/// <summary>
///     A single skill variant within a group, identified by its GitHub owner and skill folder name.
/// </summary>
public class SkillVariant
{
    public string Owner { get; set; } = string.Empty;

    public string SkillFolder { get; set; } = string.Empty;
}

namespace Foundry.App.Loader.Entities;

/// <summary>
///     A single file downloaded from a skill folder in a source GitHub repo.
///     RelativePath is the path within the skill folder (e.g. "SKILL.md" or "references/guide.md").
/// </summary>
public class SkillFile
{
    public string RepoOwner { get; set; } = string.Empty;

    public string RepoName { get; set; } = string.Empty;

    public string RelativePath { get; set; } = string.Empty;

    public string Extension { get; set; } = string.Empty;

    public string Content { get; set; } = string.Empty;
}

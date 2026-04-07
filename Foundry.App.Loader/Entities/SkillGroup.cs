namespace Foundry.App.Loader.Entities;

/// <summary>
///     A group folder in the vault (e.g. "DotNet-Principal-Engineer").
///     Each SourceOwner is a GitHub username that has contributed a variant of this skill.
/// </summary>
public class SkillGroup
{
    public string GroupName { get; set; } = string.Empty;

    public List<string> SourceOwners { get; set; } = new ();
}

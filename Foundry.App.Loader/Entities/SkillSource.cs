namespace Foundry.App.Loader.Entities;

/// <summary>
///     A record of one skill that has been archived into the vault.
///     Stored in _sources.json at the vault root to make re-runs idempotent.
/// </summary>
public class SkillSource
{
    public string Owner { get; set; } = string.Empty;

    public string Repo { get; set; } = string.Empty;

    public string SkillFolder { get; set; } = string.Empty;

    public string GroupName { get; set; } = string.Empty;

    public DateTime ArchivedAt { get; set; }
}

public class SkillSourceManifest
{
    public List<SkillSource> Sources { get; set; } = new ();
}

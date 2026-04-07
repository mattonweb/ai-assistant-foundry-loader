namespace Foundry.App.Loader.Entities;

public class AppConfig
{
    public List<string> Repos { get; set; } = new ();

    public string VaultPath { get; set; } = string.Empty;

    public string SkillFileName { get; set; } = "SKILL.md";

    public List<string> AllowedExtensions { get; set; } = new ();
}

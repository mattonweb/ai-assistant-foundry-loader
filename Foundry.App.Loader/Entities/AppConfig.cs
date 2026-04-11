namespace Foundry.App.Loader.Entities;

public class AppConfig
{
    public List<string> Repos { get; set; } = new ();

    public string VaultPath { get; set; } = string.Empty;

    public string SkillFileName { get; set; } = "SKILL.md";

    /// <summary>
    ///     Gets or sets the file suffix used to identify standalone instruction files
    ///     (e.g. ".instructions.md").
    /// </summary>
    public string InstructionFilePattern { get; set; } = ".instructions.md";

    /// <summary>
    ///     Gets or sets the scan modes that control what the loader looks for:
    ///     "skills" (SKILL.md folders), "instructions" (.instructions.md files), or both.
    ///     Defaults to skills-only for backward compatibility.
    /// </summary>
    public List<string> ScanModes { get; set; } = new () { "skills" };

    public List<string> AllowedExtensions { get; set; } = new ();
}

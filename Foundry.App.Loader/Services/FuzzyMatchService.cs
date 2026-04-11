using Foundry.App.Loader.Entities;
using FuzzySharp;

namespace Foundry.App.Loader.Services;

public class FuzzyMatchService
{
    private const int MaxMatches = 18;
    private const int MinScore = 40;

    /// <summary>
    ///     Displays a ranked list of matching vault groups for the given skill folder name
    ///     and prompts the user to pick one or create a new group.
    ///     Returns the chosen group name, or null if the user opts to skip.
    /// </summary>
    public string? PromptForGroup(
        string repoSlug,
        string skillFolderName,
        List<SkillGroup> existingGroups,
        int current,
        int total,
        SkillKind kind)
    {
        var kindLabel = kind == SkillKind.InstructionFile ? "Instruction" : "Skill";

        Console.WriteLine();
        Console.WriteLine(new string('━', 52));
        Console.WriteLine($"  [{current} / {total}]");
        Console.WriteLine($"  Repo:        {repoSlug}");
        Console.WriteLine($"  {kindLabel + ":",-13} {skillFolderName}");
        Console.WriteLine();

        var scored = existingGroups
            .Select(g => new
            {
                Group = g,
                Score = ScoreGroupMatch(skillFolderName, g),
            })
            .Where(x => x.Score >= MinScore)
            .OrderByDescending(x => x.Score)
            .Take(MaxMatches)
            .ToList();

        if (scored.Count == 0)
        {
            Console.WriteLine("  No matching groups found.");
        }
        else
        {
            Console.WriteLine("  Best matches in your vault:");
            for (int i = 0; i < scored.Count; i++)
            {
                var label = i < 9 ? $"  {i + 1}" : $" {i + 1}";
                Console.WriteLine($"{label}. {scored[i].Group.GroupName,-42} ({scored[i].Score}%)");
            }
        }

        Console.WriteLine($"  0. Create new group");
        Console.WriteLine($"  A. Add as new group \"{skillFolderName}\"");
        Console.WriteLine($"  S. Skip this skill");
        Console.WriteLine();
        Console.Write($"Your choice (0-{scored.Count}, A, S): ");

        while (true)
        {
            var input = Console.ReadLine()?.Trim() ?? string.Empty;

            if (input.Equals("S", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            if (input.Equals("A", StringComparison.OrdinalIgnoreCase))
            {
                return skillFolderName;
            }

            if (int.TryParse(input, out int choice))
            {
                if (choice == 0)
                {
                    Console.Write("New group name: ");
                    var newName = Console.ReadLine()?.Trim();
                    if (string.IsNullOrWhiteSpace(newName))
                    {
                        Console.Write("Group name cannot be empty. Try again: ");
                        continue;
                    }

                    return newName;
                }

                if (choice >= 1 && choice <= scored.Count)
                {
                    return scored[choice - 1].Group.GroupName;
                }
            }

            Console.Write($"Enter a number between 0 and {scored.Count}, A, or S to skip: ");
        }
    }

    /// <summary>
    ///     Scores a skill folder name against a group's name and all its aliases,
    ///     returning the highest score found.
    /// </summary>
    internal static int ScoreGroupMatch(string skillFolderName, SkillGroup group)
    {
        var best = ScoreMatch(skillFolderName, group.GroupName);

        foreach (var alias in group.Aliases)
        {
            best = Math.Max(best, ScoreMatch(skillFolderName, alias));
        }

        return best;
    }

    /// <summary>
    ///     Scores how well a skill folder name matches a single candidate name.
    ///     Combines fuzzy matching with a token-containment boost so that
    ///     substring matches (e.g. "copywriting" inside "writer-copywriting")
    ///     are always surfaced.
    /// </summary>
    internal static int ScoreMatch(string skillFolderName, string groupName)
    {
        var normalizedSkill = Normalize(skillFolderName);
        var normalizedGroup = Normalize(groupName);

        // WeightedRatio balances multiple fuzzy strategies and penalizes length differences,
        // making it more discriminating than TokenSetRatio.
        var fuzzyScore = Fuzz.WeightedRatio(normalizedSkill, normalizedGroup);

        // Boost when every token in the skill name appears in the group name (or vice versa).
        // This ensures "copywriting" always matches "writer-copywriting" strongly.
        var skillTokens = normalizedSkill.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var groupTokens = normalizedGroup.Split(' ', StringSplitOptions.RemoveEmptyEntries);

        bool skillInsideGroup = skillTokens.All(t => groupTokens.Any(g => g.Contains(t)));
        bool groupInsideSkill = groupTokens.All(t => skillTokens.Any(s => s.Contains(t)));

        if (skillInsideGroup || groupInsideSkill)
        {
            // Guarantee a high score — take the better of fuzzy or 90.
            fuzzyScore = Math.Max(fuzzyScore, 90);
        }

        return Math.Min(fuzzyScore, 100);
    }

    private static string Normalize(string input)
        => input.ToLowerInvariant()
                .Replace("-", " ")
                .Replace("_", " ");
}

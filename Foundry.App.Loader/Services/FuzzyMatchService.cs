using Foundry.App.Loader.Entities;
using FuzzySharp;

namespace Foundry.App.Loader.Services;

public class FuzzyMatchService
{
    private const int MaxMatches = 9;

    /// <summary>
    ///     Displays a ranked list of matching vault groups for the given skill folder name
    ///     and prompts the user to pick one or create a new group.
    ///     Returns the chosen group name, or null if the user opts to skip.
    /// </summary>
    public string? PromptForGroup(string repoSlug, string skillFolderName, List<SkillGroup> existingGroups)
    {
        Console.WriteLine();
        Console.WriteLine(new string('━', 52));
        Console.WriteLine($"Repo:  {repoSlug}");
        Console.WriteLine($"Skill: {skillFolderName}");
        Console.WriteLine();

        var scored = existingGroups
            .Select(g => new
            {
                Group = g,
                Score = Fuzz.TokenSetRatio(
                    Normalize(skillFolderName),
                    Normalize(g.GroupName)),
            })
            .OrderByDescending(x => x.Score)
            .Take(MaxMatches)
            .ToList();

        if (scored.Count == 0)
        {
            Console.WriteLine("  No existing groups in vault yet.");
        }
        else
        {
            Console.WriteLine("  Best matches in your vault:");
            for (int i = 0; i < scored.Count; i++)
            {
                Console.WriteLine($"  {i + 1}. {scored[i].Group.GroupName,-42} ({scored[i].Score}%)");
            }
        }

        Console.WriteLine($"  0. Create new group");
        Console.WriteLine($"  S. Skip this skill");
        Console.WriteLine();
        Console.Write($"Your choice (0-{scored.Count}, S): ");

        while (true)
        {
            var input = Console.ReadLine()?.Trim() ?? string.Empty;

            if (input.Equals("S", StringComparison.OrdinalIgnoreCase))
            {
                return null;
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

            Console.Write($"Enter a number between 0 and {scored.Count}, or S to skip: ");
        }
    }

    private static string Normalize(string input)
        => input.ToLowerInvariant()
                .Replace("-", " ")
                .Replace("_", " ");
}

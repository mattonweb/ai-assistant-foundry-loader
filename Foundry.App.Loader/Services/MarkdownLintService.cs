using System.Text;

namespace Foundry.App.Loader.Services;

/// <summary>
///     Applies lightweight formatting fixes to markdown content.
///     Designed to run in the download pipeline before files are written to the vault.
/// </summary>
public static class MarkdownLintService
{
    /// <summary>
    ///     Applies all lint rules to the given markdown content and returns the cleaned result.
    ///     Rules applied in order: BOM removal, trailing whitespace, blank line before headings,
    ///     final newline.
    /// </summary>
    public static string Fix(string content)
    {
        if (string.IsNullOrEmpty(content))
        {
            return content;
        }

        // Rule 1: Remove UTF-8 BOM
        content = RemoveBom(content);

        // Rule 2: Trim trailing whitespace from each line
        content = TrimTrailingWhitespace(content);

        // Rule 3: Ensure blank line before headings
        content = EnsureBlankLineBeforeHeadings(content);

        // Rule 4: Ensure file ends with exactly one newline
        content = EnsureFinalNewline(content);

        return content;
    }

    /// <summary>
    ///     Strips the Unicode BOM character (U+FEFF) from the beginning of the content.
    /// </summary>
    private static string RemoveBom(string content)
    {
        return content.Length > 0 && content[0] == '\uFEFF'
            ? content[1..]
            : content;
    }

    /// <summary>
    ///     Removes trailing spaces and tabs from every line.
    /// </summary>
    private static string TrimTrailingWhitespace(string content)
    {
        var lines = content.Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            lines[i] = lines[i].TrimEnd(' ', '\t');
        }

        return string.Join('\n', lines);
    }

    /// <summary>
    ///     Inserts a blank line before any heading line (# through ######) that is not
    ///     already preceded by a blank line. Skips headings inside YAML frontmatter and
    ///     headings that are the first content line after frontmatter.
    /// </summary>
    private static string EnsureBlankLineBeforeHeadings(string content)
    {
        var lines = content.Split('\n');
        var result = new StringBuilder(content.Length + 256);
        var inFrontmatter = false;
        var frontmatterClosed = false;
        var frontmatterDashCount = 0;

        for (int i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            var trimmed = line.TrimEnd();

            // Track YAML frontmatter boundaries
            if (trimmed == "---")
            {
                frontmatterDashCount++;
                if (frontmatterDashCount == 1 && i == 0)
                {
                    inFrontmatter = true;
                }
                else if (inFrontmatter && frontmatterDashCount == 2)
                {
                    inFrontmatter = false;
                    frontmatterClosed = true;
                }
            }

            // Only process headings outside frontmatter
            if (!inFrontmatter && IsHeadingLine(trimmed))
            {
                // Skip if this is the first content line after frontmatter
                bool isFirstAfterFrontmatter = frontmatterClosed && i > 0 && lines[i - 1].TrimEnd() == "---";

                // Insert blank line if previous line is not blank and not frontmatter delimiter
                if (i > 0 && !isFirstAfterFrontmatter)
                {
                    var prevTrimmed = lines[i - 1].TrimEnd();
                    if (prevTrimmed.Length > 0)
                    {
                        result.Append('\n');
                    }
                }
            }

            if (i > 0)
            {
                result.Append('\n');
            }

            result.Append(line);
        }

        return result.ToString();
    }

    /// <summary>
    ///     Ensures the content ends with exactly one newline character.
    /// </summary>
    private static string EnsureFinalNewline(string content)
    {
        content = content.TrimEnd('\n', '\r');
        return content + "\n";
    }

    /// <summary>
    ///     Returns true if the line starts with a markdown heading (# through ######).
    /// </summary>
    private static bool IsHeadingLine(string trimmedLine)
    {
        // Must start with 1-6 '#' characters followed by a space
        if (trimmedLine.Length < 2 || trimmedLine[0] != '#')
        {
            return false;
        }

        int hashCount = 0;
        while (hashCount < trimmedLine.Length && trimmedLine[hashCount] == '#')
        {
            hashCount++;
        }

        return hashCount >= 1 && hashCount <= 6 && hashCount < trimmedLine.Length && trimmedLine[hashCount] == ' ';
    }
}

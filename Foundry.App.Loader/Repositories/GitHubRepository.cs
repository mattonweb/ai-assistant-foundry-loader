using Foundry.App.Loader.Entities;
using Octokit;

namespace Foundry.App.Loader.Repositories;

public class GitHubRepository
{
    private const string TokenEnvironmentVariable = "GITHUB_TOKEN";
    private const string SymlinkMode = "120000";

    private readonly GitHubClient _client;
    private readonly AppConfig _config;

    public GitHubRepository(AppConfig config)
    {
        _config = config;
        _client = new GitHubClient(new ProductHeaderValue("ai-assistant-foundry-loader"));

        var token = Environment.GetEnvironmentVariable(TokenEnvironmentVariable);
        if (!string.IsNullOrWhiteSpace(token))
        {
            _client.Credentials = new Credentials(token);
        }
    }

    /// <summary>
    ///     Discovers all archivable items in a repo — both SKILL.md folders and standalone
    ///     .instructions.md files — in a single API call.
    ///     Which types are scanned is controlled by <see cref="AppConfig.ScanModes"/>.
    /// </summary>
    public async Task<List<DiscoveredSkill>> DiscoverSkillsAsync(string owner, string repo)
    {
        TreeResponse tree;
        try
        {
            tree = await _client.Git.Tree.GetRecursive(owner, repo, "HEAD");
        }
        catch (NotFoundException)
        {
            throw new InvalidOperationException($"Repo '{owner}/{repo}' not found. Check the name in repos.json.");
        }

        if (tree.Truncated)
        {
            Console.WriteLine("  [warning] GitHub truncated the repo tree. Some items may be missing.");
        }

        var results = new List<DiscoveredSkill>();

        // ── Pass 1: SKILL.md folders ─────────────────────────────────────────
        if (_config.ScanModes.Contains("skills", StringComparer.OrdinalIgnoreCase))
        {
            var skillBlobs = tree.Tree
                .Where(t => t.Type == TreeType.Blob &&
                            t.Mode != SymlinkMode &&
                            Path.GetFileName(t.Path)
                                .Equals(_config.SkillFileName, StringComparison.OrdinalIgnoreCase))
                .ToList();

            // Check for SKILL.md at the repo root (folder path is empty).
            var hasRootSkill = skillBlobs.Any(
                t => (Path.GetDirectoryName(t.Path)?.Replace('\\', '/') ?? string.Empty) == string.Empty);

            if (hasRootSkill)
            {
                results.Add(new DiscoveredSkill
                {
                    DisplayName = repo,
                    RepoPath = ".",
                    Kind = SkillKind.Folder,
                    TreeSha = tree.Sha,
                    FileName = string.Empty,
                });
            }

            // Handle SKILL.md files in subdirectories.
            var skillFilePaths = skillBlobs
                .Select(t => Path.GetDirectoryName(t.Path)?.Replace('\\', '/') ?? string.Empty)
                .Where(dir => !string.IsNullOrEmpty(dir))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            var folderSkills = tree.Tree
                .Where(t => t.Type == TreeType.Tree && skillFilePaths.Contains(t.Path))
                .Select(t => new DiscoveredSkill
                {
                    DisplayName = t.Path.Contains('/')
                        ? t.Path[(t.Path.LastIndexOf('/') + 1)..]
                        : t.Path,
                    RepoPath = t.Path,
                    Kind = SkillKind.Folder,
                    TreeSha = t.Sha,
                    FileName = string.Empty,
                });

            results.AddRange(folderSkills);
        }

        // ── Pass 2: .instructions.md files ───────────────────────────────────
        if (_config.ScanModes.Contains("instructions", StringComparer.OrdinalIgnoreCase))
        {
            var instructionFiles = tree.Tree
                .Where(t => t.Type == TreeType.Blob &&
                            t.Mode != SymlinkMode &&
                            t.Path.EndsWith(_config.InstructionFilePattern, StringComparison.OrdinalIgnoreCase))
                .Select(t =>
                {
                    var fileName = Path.GetFileName(t.Path);
                    var displayName = fileName[..^_config.InstructionFilePattern.Length];

                    return new DiscoveredSkill
                    {
                        DisplayName = displayName,
                        RepoPath = t.Path,
                        Kind = SkillKind.InstructionFile,
                        BlobSha = t.Sha,
                        FileName = fileName,
                    };
                });

            results.AddRange(instructionFiles);
        }

        return results;
    }

    /// <summary>
    ///     Recursively downloads all allowed files from a skill folder.
    ///     Uses the GitHub Trees API so the entire tree is fetched in one call,
    ///     then blobs are downloaded individually.
    /// </summary>
    public async Task<List<SkillFile>> DownloadSkillFilesAsync(
        string owner,
        string repo,
        string skillFolderName,
        string folderSha)
    {
        var result = new List<SkillFile>();

        TreeResponse tree;
        try
        {
            tree = await _client.Git.Tree.GetRecursive(owner, repo, folderSha);
        }
        catch (InvalidOperationException ex)
        {
            throw new InvalidOperationException($"Could not fetch tree for '{skillFolderName}': {ex.Message}", ex);
        }

        if (tree.Truncated)
        {
            Console.WriteLine($"    [warning] GitHub truncated the file tree for '{skillFolderName}'. Some files may be missing.");
        }

        var blobs = tree.Tree.Where(t => t.Type == TreeType.Blob).ToList();

        foreach (var treeItem in blobs)
        {
            if (treeItem.Mode == SymlinkMode)
            {
                Console.WriteLine($"    [skipped: symlink] {treeItem.Path}");
                continue;
            }

            var ext = Path.GetExtension(treeItem.Path).ToLowerInvariant();

            if (!_config.AllowedExtensions.Contains(ext))
            {
                Console.WriteLine($"    [skipped] {treeItem.Path}");
                continue;
            }

            try
            {
                var content = await DownloadBlobAsync(owner, repo, treeItem.Sha);

                result.Add(new SkillFile
                {
                    RepoOwner = owner,
                    RepoName = repo,
                    RelativePath = treeItem.Path,
                    Extension = ext,
                    Content = content,
                });

                Console.WriteLine($"    [downloaded] {treeItem.Path}");
            }
            catch (ApiException ex)
            {
                Console.WriteLine($"    [error] Could not download '{treeItem.Path}': {ex.Message}");
            }
        }

        return result;
    }

    /// <summary>
    ///     Downloads a single file by blob SHA. Used for standalone .instructions.md files.
    /// </summary>
    public async Task<SkillFile> DownloadSingleFileAsync(
        string owner,
        string repo,
        string blobSha,
        string fileName)
    {
        var content = await DownloadBlobAsync(owner, repo, blobSha);

        Console.WriteLine($"    [downloaded] {fileName}");

        return new SkillFile
        {
            RepoOwner = owner,
            RepoName = repo,
            RelativePath = fileName,
            Extension = Path.GetExtension(fileName).ToLowerInvariant(),
            Content = content,
        };
    }

    /// <summary>
    ///     Downloads a single blob by SHA and decodes its content to a UTF-8 string.
    /// </summary>
    private async Task<string> DownloadBlobAsync(string owner, string repo, string blobSha)
    {
        var blob = await _client.Git.Blob.Get(owner, repo, blobSha);

        if (blob.Encoding == EncodingType.Base64)
        {
            var cleaned = blob.Content.Replace("\n", string.Empty).Replace("\r", string.Empty);
            var bytes = Convert.FromBase64String(cleaned);
            return System.Text.Encoding.UTF8.GetString(bytes);
        }

        return blob.Content;
    }
}

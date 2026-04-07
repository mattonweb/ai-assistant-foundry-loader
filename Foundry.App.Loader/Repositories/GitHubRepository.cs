using Foundry.App.Loader.Entities;
using Octokit;

namespace Foundry.App.Loader.Repositories;

public class GitHubRepository
{
    private const string TokenEnvironmentVariable = "GITHUB_TOKEN";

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
    ///     Returns all folders in the repo that contain a SKILL.md file,
    ///     searching the entire repo tree in a single API call.
    ///     Returns the folder's path and Git tree SHA for use in recursive download.
    /// </summary>
    public async Task<List<(string FolderName, string Sha)>> GetSkillFoldersAsync(string owner, string repo)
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
            Console.WriteLine("  [warning] GitHub truncated the repo tree. Some skill folders may be missing.");
        }

        // Find all SKILL.md blobs and extract their parent folder paths.
        var skillFilePaths = tree.Tree
            .Where(t => t.Type == TreeType.Blob &&
                        Path.GetFileName(t.Path).Equals(_config.SkillFileName, StringComparison.OrdinalIgnoreCase))
            .Select(t => Path.GetDirectoryName(t.Path)?.Replace('\\', '/') ?? string.Empty)
            .Where(dir => !string.IsNullOrEmpty(dir))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        // Match parent folder paths to their tree entries to get the SHA.
        var result = tree.Tree
            .Where(t => t.Type == TreeType.Tree && skillFilePaths.Contains(t.Path))
            .Select(t => (t.Path, t.Sha))
            .ToList();

        return result;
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
            var ext = Path.GetExtension(treeItem.Path).ToLowerInvariant();

            if (!_config.AllowedExtensions.Contains(ext))
            {
                Console.WriteLine($"    [skipped] {treeItem.Path}");
                continue;
            }

            try
            {
                var blob = await _client.Git.Blob.Get(owner, repo, treeItem.Sha);

                string content;
                if (blob.Encoding == EncodingType.Base64)
                {
                    var cleaned = blob.Content.Replace("\n", string.Empty).Replace("\r", string.Empty);
                    var bytes = Convert.FromBase64String(cleaned);
                    content = System.Text.Encoding.UTF8.GetString(bytes);
                }
                else
                {
                    content = blob.Content;
                }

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
}

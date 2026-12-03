using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Credfeto.ChangeLog.Constants;
using Credfeto.ChangeLog.Exceptions;
using LibGit2Sharp;

namespace Credfeto.ChangeLog.Helpers;

public static class Throws
{
    [DoesNotReturn]
    public static Branch CouldNotFindBranch(string originBranchName)
    {
        throw new BranchMissingException($"Could not find branch {originBranchName}");
    }

    [DoesNotReturn]
    public static string CouldNotFindChangeLog(string changeLogFileName)
    {
        throw new InvalidChangeLogException($"Could not find {changeLogFileName}");
    }

    [DoesNotReturn]
    public static string ChangeLogNotInRepository(string changeLogFileName, string workingDirectory)
    {
        throw new InvalidChangeLogException(
            $"Changelog \"{changeLogFileName}\" is not inside the repository working folder \"{workingDirectory}\""
        );
    }

    [DoesNotReturn]
    public static Commit CouldNotFindMergeBase(string headSha, string originBranchName)
    {
        throw new MergeBaseNotFoundException(
            $"Could not find a common ancestor between HEAD ({headSha}) and {originBranchName}"
        );
    }

    [DoesNotReturn]
    public static Repository NoGitRepositoryFound(string folder)
    {
        throw new GitRepositoryNotFoundException($"No git repository found at or above \"{folder}\"");
    }

    [DoesNotReturn]
    public static Repository BareRepositoryNotSupported(string folder)
    {
        throw new GitRepositoryNotFoundException($"Bare repositories are not supported: \"{folder}\"");
    }

    [DoesNotReturn]
    public static string StartFolderMissing()
    {
        throw new StartFolderMissingException();
    }

    [DoesNotReturn]
    public static (string Version, string Date, bool IsYanked) MalformedVersionHeader(string line)
    {
        throw new InvalidChangeLogException($"Malformed version header (missing closing bracket): {line}");
    }

    [DoesNotReturn]
    public static void EntryTooLong(int length)
    {
        throw new ChangeLogEntryTooLongException(
            string.Create(
                provider: CultureInfo.InvariantCulture,
                $"Changelog entry is {length} characters long, but the limit is {ChangeLogLimits.MaxEntryLength} characters. Reword it as one line of at most {ChangeLogLimits.MaxEntryLength} characters."
            )
        );
    }

    [DoesNotReturn]
    public static void EntryContainsProhibitedCharacters(string descriptions)
    {
        throw new ChangeLogEntryProhibitedCharacterException(
            $"Changelog entry contains {descriptions}. Write the entry in plain ASCII punctuation and spacing."
        );
    }
}

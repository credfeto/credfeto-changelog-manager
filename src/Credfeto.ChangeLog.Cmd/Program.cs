using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.ChangeLog.Cmd.Exceptions;
using Credfeto.ChangeLog.Exceptions;
using Credfeto.ChangeLog.Models;
using Microsoft.Extensions.DependencyInjection;

namespace Credfeto.ChangeLog.Cmd;

public static class Program
{
    private const int SUCCESS = 0;
    private const int ERROR = 1;

    private static string FindChangeLog(Options options, IChangeLogDetector detector)
    {
        string? changeLog = options.ChangeLog;

        if (changeLog is not null)
        {
            return changeLog;
        }

        if (detector.TryFindChangeLog(out changeLog))
        {
            return changeLog;
        }

        return ThrowMissingChangelogException();
    }

    [DoesNotReturn]
    private static string ThrowMissingChangelogException()
    {
        throw new MissingChangelogException("Could not find changelog");
    }

    private static void EnsureSingleOperation(Options options)
    {
        (string Name, bool Selected)[] operations =
        [
            ("--add", options.Add is not null),
            ("--remove", options.Remove is not null),
            ("--extract", options.Extract is not null || options.Version is not null),
            ("--check-insert", options.CheckInsert is not null),
            ("--create-release", options.CreateRelease is not null),
            ("--un-released", options.DisplayUnreleased),
            ("--lint", options.Lint),
        ];

        string[] selected = [.. operations.Where(static o => o.Selected).Select(static o => o.Name)];

        if (selected.Length > 1)
        {
            throw new InvalidOptionsException(
                $"Only one operation may be specified at a time, but found: {string.Join(separator: ", ", value: selected)}"
            );
        }

        EnsureModifierAllowed(
            modifierSpecified: options.Message is not null,
            operationSelected: options.Add is not null || options.Remove is not null,
            message: "--message can only be used with --add or --remove"
        );
        EnsureModifierAllowed(
            modifierSpecified: options.Pending,
            operationSelected: options.CreateRelease is not null,
            message: "--Pending can only be used with --create-release"
        );
        EnsureModifierAllowed(
            modifierSpecified: options.Fix,
            operationSelected: options.Lint,
            message: "--fix can only be used with --lint"
        );
    }

    private static void EnsureModifierAllowed(bool modifierSpecified, bool operationSelected, string message)
    {
        if (modifierSpecified && !operationSelected)
        {
            throw new InvalidOptionsException(message);
        }
    }

    private static async Task ParsedOkAsync(Options options, IServiceProvider services)
    {
        EnsureSingleOperation(options);

        CancellationToken cancellationToken = CancellationToken.None;
        IChangeLogDetector detector = services.GetRequiredService<IChangeLogDetector>();
        ChangeLogLanguage effectiveLanguage = ResolveEffectiveLanguage(options: options, services: services);

        if (options.Extract is not null || options.Version is not null)
        {
            EnsureExtractOptionsComplete(options);

            await ExtractChangeLogTextForVersionAsync(
                options: options,
                detector: detector,
                language: effectiveLanguage,
                reader: services.GetRequiredService<IChangeLogReader>(),
                cancellationToken: cancellationToken
            );

            return;
        }

        if (options.Add is not null)
        {
            EnsureMessageProvided(options: options, commandOptionName: "--add");

            await AddEntryToUnreleasedChangelogAsync(
                options: options,
                detector: detector,
                language: effectiveLanguage,
                updater: services.GetRequiredService<IChangeLogUpdater>(),
                cancellationToken: cancellationToken
            );

            return;
        }

        if (options.Remove is not null)
        {
            EnsureMessageProvided(options: options, commandOptionName: "--remove");

            await RemoveEntryFromUnreleasedChangelogAsync(
                options: options,
                detector: detector,
                language: effectiveLanguage,
                updater: services.GetRequiredService<IChangeLogUpdater>(),
                cancellationToken: cancellationToken
            );

            return;
        }

        await ParsedOkContinuationAsync(
            options: options,
            detector: detector,
            language: effectiveLanguage,
            services: services,
            cancellationToken: cancellationToken
        );
    }

    private static Task RunSelfTestAsync()
    {
        SelfTestRunner.Run(
            buildServiceProvider: BuildValidatedServiceProvider,
            output: Console.Out,
            error: Console.Error
        );

        return Task.CompletedTask;
    }

    private static ServiceProvider BuildValidatedServiceProvider()
    {
        return new ServiceCollection()
            .AddChangeLog()
            .BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
    }

    private static ChangeLogLanguage ResolveEffectiveLanguage(Options options, IServiceProvider services)
    {
        ChangeLogLanguage language = services
            .GetRequiredService<IChangeLogLanguageFactory>()
            .Get(ChangeLogLanguageFactory.English);

        return WithAdditionalSections(language: language, additionalSections: [.. options.AdditionalSections]);
    }

    private static void EnsureExtractOptionsComplete(Options options)
    {
        if (options.Extract is null)
        {
            throw new InvalidOptionsException("--version requires --extract");
        }

        if (options.Version is null)
        {
            throw new InvalidOptionsException("--extract requires --version");
        }
    }

    private static void EnsureMessageProvided(Options options, string commandOptionName)
    {
        if (options.Message is null)
        {
            throw new InvalidOptionsException($"{commandOptionName} requires --message");
        }
    }

    private static async Task ParsedOkContinuationAsync(
        Options options,
        IChangeLogDetector detector,
        ChangeLogLanguage language,
        IServiceProvider services,
        CancellationToken cancellationToken
    )
    {
        if (options.CheckInsert is not null)
        {
            await CheckInsertPositionAsync(
                options: options,
                detector: detector,
                language: language,
                checker: services.GetRequiredService<IChangeLogChecker>(),
                cancellationToken: cancellationToken
            );

            return;
        }

        if (options.CreateRelease is not null)
        {
            await CreateNewReleaseAsync(
                options: options,
                detector: detector,
                language: language,
                updater: services.GetRequiredService<IChangeLogUpdater>(),
                cancellationToken: cancellationToken
            );

            return;
        }

        if (options.DisplayUnreleased)
        {
            await OutputUnreleasedContentAsync(
                options: options,
                detector: detector,
                language: language,
                reader: services.GetRequiredService<IChangeLogReader>(),
                cancellationToken: cancellationToken
            );

            return;
        }

        if (options.Lint)
        {
            await LintChangeLogAsync(
                options: options,
                detector: detector,
                language: language,
                linter: services.GetRequiredService<IChangeLogLinter>(),
                fixer: services.GetRequiredService<IChangeLogFixer>(),
                cancellationToken: cancellationToken
            );

            return;
        }

        throw new InvalidOptionsException("No recognised command was specified");
    }

    private static ChangeLogLanguage WithAdditionalSections(
        ChangeLogLanguage language,
        IReadOnlyList<string> additionalSections
    )
    {
        if (additionalSections.Count == 0)
        {
            return language;
        }

        return language with
        {
            SectionOrder = [.. language.SectionOrder, .. additionalSections],
        };
    }

    private static async Task LintChangeLogAsync(
        Options options,
        IChangeLogDetector detector,
        ChangeLogLanguage language,
        IChangeLogLinter linter,
        IChangeLogFixer fixer,
        CancellationToken cancellationToken
    )
    {
        string changeLog = FindChangeLog(options, detector);
        Console.WriteLine($"Using Changelog {changeLog}");

        IReadOnlyList<LintError> errors = await linter.LintAsync(
            changeLogFileName: changeLog,
            language: language,
            cancellationToken: cancellationToken
        );

        if (errors.Count == 0)
        {
            Console.WriteLine("Changelog is valid");

            return;
        }

        foreach (LintError error in errors)
        {
            Console.WriteLine($"Line {error.LineNumber}: {error.Message}");
        }

        if (options.Fix)
        {
            await FixAndRelintAsync(
                changeLog: changeLog,
                language: language,
                linter: linter,
                fixer: fixer,
                cancellationToken: cancellationToken
            );

            return;
        }

        throw new ChangeLogInvalidFailedException("Changelog has lint errors");
    }

    private static async Task FixAndRelintAsync(
        string changeLog,
        ChangeLogLanguage language,
        IChangeLogLinter linter,
        IChangeLogFixer fixer,
        CancellationToken cancellationToken
    )
    {
        Console.WriteLine("Applying fixes...");

        await fixer.FixAsync(changeLogFileName: changeLog, language: language, cancellationToken: cancellationToken);

        Console.WriteLine("Fixed. Re-linting...");

        IReadOnlyList<LintError> remainingErrors = await linter.LintAsync(
            changeLogFileName: changeLog,
            language: language,
            cancellationToken: cancellationToken
        );

        if (remainingErrors.Count == 0)
        {
            Console.WriteLine("Changelog is valid after fix");

            return;
        }

        Console.WriteLine("Remaining errors after fix:");

        foreach (LintError error in remainingErrors)
        {
            Console.WriteLine($"Line {error.LineNumber}: {error.Message}");
        }

        throw new ChangeLogInvalidFailedException("Changelog has lint errors");
    }

    private static async Task OutputUnreleasedContentAsync(
        Options options,
        IChangeLogDetector detector,
        ChangeLogLanguage language,
        IChangeLogReader reader,
        CancellationToken cancellationToken
    )
    {
        string changeLog = FindChangeLog(options, detector);
        Console.WriteLine($"Using Changelog {changeLog}");

        Console.WriteLine();
        Console.WriteLine("Unreleased Content:");
        string text = await reader.ExtractReleaseNotesFromFileAsync(
            changeLogFileName: changeLog,
            version: "0.0.0.0-unreleased",
            language: language,
            cancellationToken: cancellationToken
        );
        Console.WriteLine(text);
    }

    private static Task CreateNewReleaseAsync(
        Options options,
        IChangeLogDetector detector,
        ChangeLogLanguage language,
        IChangeLogUpdater updater,
        in CancellationToken cancellationToken
    )
    {
        string releaseVersion = options.CreateRelease ?? string.Empty;
        string changeLog = FindChangeLog(options, detector);
        Console.WriteLine($"Using Changelog {changeLog}");
        Console.WriteLine($"Release Version: {releaseVersion}");

        return updater.CreateReleaseAsync(
            changeLogFileName: changeLog,
            language: language,
            version: releaseVersion,
            pending: options.Pending,
            cancellationToken: cancellationToken
        );
    }

    private static async Task CheckInsertPositionAsync(
        Options options,
        IChangeLogDetector detector,
        ChangeLogLanguage language,
        IChangeLogChecker checker,
        CancellationToken cancellationToken
    )
    {
        string originBranchName = options.CheckInsert ?? string.Empty;
        string changeLog = FindChangeLog(options, detector);
        Console.WriteLine($"Using Changelog {changeLog}");
        Console.WriteLine($"Branch: {originBranchName}");
        bool valid = await checker.ChangeLogModifiedInReleaseSectionAsync(
            changeLogFileName: changeLog,
            originBranchName: originBranchName,
            language: language,
            cancellationToken: cancellationToken
        );

        if (valid)
        {
            Console.WriteLine("Changelog is valid");

            return;
        }

        throw new ChangeLogInvalidFailedException("Changelog modified in released section");
    }

    private static Task AddEntryToUnreleasedChangelogAsync(
        Options options,
        IChangeLogDetector detector,
        ChangeLogLanguage language,
        IChangeLogUpdater updater,
        in CancellationToken cancellationToken
    )
    {
        string changeType = options.Add ?? string.Empty;
        string message = options.Message ?? string.Empty;
        string changeLog = FindChangeLog(options, detector);
        Console.WriteLine($"Using Changelog {changeLog}");
        Console.WriteLine($"Change Type: {changeType}");
        Console.WriteLine($"Message: {message}");

        return updater.AddEntryAsync(
            changeLogFileName: changeLog,
            language: language,
            type: changeType,
            message: message,
            cancellationToken: cancellationToken
        );
    }

    private static Task RemoveEntryFromUnreleasedChangelogAsync(
        Options options,
        IChangeLogDetector detector,
        ChangeLogLanguage language,
        IChangeLogUpdater updater,
        in CancellationToken cancellationToken
    )
    {
        string changeType = options.Remove ?? string.Empty;
        string message = options.Message ?? string.Empty;
        string changeLog = FindChangeLog(options, detector);
        Console.WriteLine($"Using Changelog {changeLog}");
        Console.WriteLine($"Change Type: {changeType}");
        Console.WriteLine($"Message: {message}");

        return updater.RemoveEntryAsync(
            changeLogFileName: changeLog,
            language: language,
            type: changeType,
            message: message,
            cancellationToken: cancellationToken
        );
    }

    private static async Task ExtractChangeLogTextForVersionAsync(
        Options options,
        IChangeLogDetector detector,
        ChangeLogLanguage language,
        IChangeLogReader reader,
        CancellationToken cancellationToken
    )
    {
        string outputFileName = options.Extract ?? string.Empty;
        string version = options.Version ?? string.Empty;
        string changeLog = FindChangeLog(options, detector);
        Console.WriteLine($"Using Changelog {changeLog}");
        Console.WriteLine($"Version {version}");

        string text = await reader.ExtractReleaseNotesFromFileAsync(
            changeLogFileName: changeLog,
            version: version,
            language: language,
            cancellationToken: cancellationToken
        );

        await File.WriteAllTextAsync(
            path: outputFileName,
            contents: text,
            encoding: Encoding.UTF8,
            cancellationToken: cancellationToken
        );
    }

    [SuppressMessage(
        category: "Meziantou.Analyzer",
        checkId: "MA0109",
        Justification = "Main(string[] args) is the mandated .NET entry point signature"
    )]
    public static async Task<int> Main(string[] args)
    {
        Console.WriteLine($"{VersionInformation.Product} {VersionInformation.Version}");

        await using ServiceProvider serviceProvider = BuildServiceProvider();

        try
        {
            Options options = OptionsParser.Parse(args);

            await RunAsync(options: options, serviceProvider: serviceProvider);

            return SUCCESS;
        }
        catch (Exception exception)
            when (exception
                    is InvalidOptionsException
                        or ChangeLogEntryTooLongException
                        or ChangeLogEntryProhibitedCharacterException
            )
        {
            Console.WriteLine($"ERROR: {exception.Message}");

            return ERROR;
        }
        catch (Exception exception)
        {
            Console.WriteLine($"ERROR: {exception.Message}");
            Console.WriteLine(exception.StackTrace);

            return ERROR;
        }
    }

    private static ServiceProvider BuildServiceProvider()
    {
        return new ServiceCollection().AddChangeLog().BuildServiceProvider();
    }

    private static Task RunAsync(Options options, IServiceProvider serviceProvider)
    {
        if (options.ShowHelp)
        {
            Console.WriteLine(OptionsParser.Usage);

            return Task.CompletedTask;
        }

        return options.SelfTest ? RunSelfTestAsync() : ParsedOkAsync(options, serviceProvider);
    }
}

global using Isotope;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

// What the gates need beside Isotope: absolute paths with globs, a process whose output they read, and Ducky.slnx.

// An absolute, normalized path; `/` appends to it.
internal sealed record AbsolutePath
{
    private readonly string _path;

    private AbsolutePath(string path) => _path = Path.GetFullPath(path);

    public static AbsolutePath operator /(AbsolutePath left, string right) => new(Path.Combine(left._path, right));
    public static explicit operator AbsolutePath(string path) => new(path);
    public static implicit operator string(AbsolutePath path) => path._path;

    public string Name => Path.GetFileName(_path);
    public string NameWithoutExtension => Path.GetFileNameWithoutExtension(_path);
    public AbsolutePath Parent => new(Path.GetDirectoryName(_path)!);
    public override string ToString() => _path;

    public bool FileExists() => File.Exists(_path);
    public bool DirectoryExists() => Directory.Exists(_path);
    public bool Contains(AbsolutePath other) => other._path.StartsWith(_path + Path.DirectorySeparatorChar, StringComparison.Ordinal);
    // With `/` on every OS.
    public string GetRelativePathTo(AbsolutePath other) => Path.GetRelativePath(_path, other._path).Replace('\\', '/');

    public string ReadAllText() => File.ReadAllText(_path);
    public string[] ReadAllLines() => File.ReadAllLines(_path);

    public void WriteAllText(string text)
    {
        Parent.CreateDirectory();
        File.WriteAllText(_path, text);
    }

    public void CreateDirectory() => Directory.CreateDirectory(_path);

    public void DeleteDirectory()
    {
        if (DirectoryExists())
        {
            Directory.Delete(_path, recursive: true);
        }
    }

    public void CreateOrCleanDirectory()
    {
        DeleteDirectory();
        CreateDirectory();
    }

    // Into missing folders too, over an existing file.
    public void Copy(AbsolutePath target)
    {
        target.Parent.CreateDirectory();
        File.Copy(_path, target._path, overwrite: true);
    }

    public IReadOnlyList<AbsolutePath> GetFiles() => GlobFiles("*");
    public IReadOnlyList<AbsolutePath> GlobFiles(params string[] patterns) => Glob(patterns, Directory.EnumerateFiles);
    public IReadOnlyList<AbsolutePath> GlobDirectories(params string[] patterns) => Glob(patterns, Directory.EnumerateDirectories);

    // `*` and `?` stay in one path segment, `**/` spans any number of them. The walk starts below the pattern's literal folders.
    private List<AbsolutePath> Glob(string[] patterns, Func<string, string, SearchOption, IEnumerable<string>> enumerate) =>
    [
        .. patterns.SelectMany(pattern =>
        {
            var literal = pattern[..(pattern.Split('*', '?')[0].LastIndexOf('/') + 1)];
            var root = Path.Combine(_path, literal);
            var rest = pattern[literal.Length..];
            var regex = new Regex("^" + Regex.Escape(rest).Replace(@"\*\*/", "(?:.*/)?", StringComparison.Ordinal)
                .Replace(@"\*", "[^/]*", StringComparison.Ordinal).Replace(@"\?", "[^/]", StringComparison.Ordinal) + "$", RegexOptions.CultureInvariant);
            return Directory.Exists(root)
                ? enumerate(root, "*", rest.Contains('/', StringComparison.Ordinal) ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly)
                    .Where(f => regex.IsMatch(Path.GetRelativePath(root, f).Replace('\\', '/')))
                : [];
        }).Distinct(StringComparer.Ordinal).Select(f => new AbsolutePath(f)),
    ];
}

internal enum OutputType
{
    Std,
    Err,
}

internal sealed record Output(OutputType Type, string Text);

// A command line: an interpolated value with a space is quoted; `:nq` inserts it as written, `:r` hides it from the log.
[InterpolatedStringHandler]
internal sealed class Arguments
{
    private readonly StringBuilder _text = new();
    private readonly StringBuilder _log = new();

    public Arguments(int literalLength, int formattedCount)
    {
        _ = literalLength;
        _ = formattedCount;
    }

    public static implicit operator Arguments(string text)
    {
        var arguments = new Arguments(0, 0);
        arguments.AppendLiteral(text);
        return arguments;
    }

    public void AppendLiteral(string text)
    {
        _text.Append(text);
        _log.Append(text);
    }

    public void AppendFormatted<T>(T value, string? format = null)
    {
        var text = Convert.ToString(value, CultureInfo.InvariantCulture) ?? "";
        text = format != "nq" && text.Any(char.IsWhiteSpace) ? $"\"{text}\"" : text;
        _text.Append(text);
        _log.Append(format == "r" ? "[REDACTED]" : text);
    }

    public string Text => _text.ToString();
    public override string ToString() => _log.ToString();
}

internal sealed record ToolResult(string Command, int ExitCode, IReadOnlyList<Output> Output)
{
    public ToolResult AssertZeroExitCode()
    {
        // The caller may have hidden the output: the last errors tell why.
        Assert.True(ExitCode == 0, $"{Command} exited with code {ExitCode}\n{string.Join('\n', Output.Where(o => o.Type == OutputType.Err).Select(o => o.Text).TakeLast(20))}");
        return this;
    }
}

// Sh.Run of Isotope keeps no output beside the last lines of a failure; the gates read all of it, by stream.
internal static class Tool
{
    // environment replaces the inherited one, so a caller can remove a variable. A process still running at the timeout is
    // killed and fails the target. The wait itself has no timeout (#378): only the infinite one drains the redirected streams.
    public static ToolResult Run(string tool, Arguments arguments, string? workingDirectory = null, IReadOnlyDictionary<string, string>? environment = null,
        bool logOutput = true, bool logInvocation = true, TimeSpan? timeout = null)
    {
        var command = $"{tool} {arguments}";
        if (logInvocation)
        {
            Log.Information("> " + command);
        }
        var start = new ProcessStartInfo(tool, arguments.Text)
        {
            WorkingDirectory = workingDirectory ?? Build.RootDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        if (environment is not null)
        {
            start.Environment.Clear();
            foreach (var (name, value) in environment)
            {
                start.Environment[name] = value;
            }
        }

        var output = new List<Output>();
        using var process = new Process { StartInfo = start };
        process.OutputDataReceived += (_, e) => OnLine(OutputType.Std, e.Data);
        process.ErrorDataReceived += (_, e) => OnLine(OutputType.Err, e.Data);
        process.Start();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        if (timeout is { } limit && !Task.Run(process.WaitForExit).Wait(limit))
        {
            process.Kill(entireProcessTree: true);
            Assert.True(false, $"{command} timed out after {limit.TotalMinutes} minutes and was killed");
        }
        process.WaitForExit();
        return new ToolResult(command, process.ExitCode, output);

        void OnLine(OutputType type, string? line)
        {
            if (line is null)
            {
                return;
            }
            lock (output)
            {
                output.Add(new Output(type, line));
                if (logOutput)
                {
                    Console.WriteLine(line);
                }
            }
        }
    }
}

internal static class Assert
{
    // A failed target, not a crash: Isotope reports the message without a stack trace.
    public static void True(bool condition, string message)
    {
        if (!condition)
        {
            throw new StepFailedException(new CheckFailed(message));
        }
    }
}

internal static class Log
{
    private static readonly bool GitHub = Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true";
    private static readonly Regex Placeholder = new(@"\{\w+\}");

    public static void Information(string message, params object?[] values) => Console.WriteLine(Format(message, values));
    public static void Warning(string message, params object?[] values) => Console.WriteLine((GitHub ? "::warning::" : "warning: ") + Format(message, values));
    public static void Error(string message) => Console.WriteLine((GitHub ? "::error::" : "error: ") + message);

    // {Name} placeholders take the values in order; a message without values is printed as it is.
    private static string Format(string message, object?[] values)
    {
        var next = 0;
        return values.Length == 0 ? message : Placeholder.Replace(message, m => next < values.Length ? Convert.ToString(values[next++], CultureInfo.InvariantCulture) ?? "" : m.Value);
    }
}

// Ducky.slnx: its projects, by path.
internal sealed class SolutionFile(AbsolutePath path)
{
    public string FileName => path.Name;
    public override string ToString() => path;

    public IReadOnlyList<Project> AllProjects { get; } =
        [.. XDocument.Load(path).Descendants("Project").Select(p => path.Parent / ((string)p.Attribute("Path")!).Replace('\\', '/')).Select(p => new Project(p.NameWithoutExtension, p))];
}

internal sealed record Project(string Name, AbsolutePath Path);

using System.Globalization;
using Uxc.Core.Errors;

namespace Uxc.Cli.CommandLine;

/// <summary>How an option takes values.</summary>
public enum OptionKind
{
    /// <summary>A switch: present or absent (<c>--twice</c>). A negatable flag also accepts <c>--no-&lt;name&gt;</c>.</summary>
    Flag,

    /// <summary>One value (<c>--out dir</c> or <c>--out=dir</c>); given twice is an error.</summary>
    Value,

    /// <summary>One value per occurrence, kept in order (<c>--rules a --rules b</c>).</summary>
    Repeatable,

    /// <summary>A comma-separated list (<c>--breakpoints sm,md,lg</c>).</summary>
    List,
}

/// <summary>One option of a command.</summary>
/// <param name="Name">The long name without dashes.</param>
/// <param name="Kind">How it takes values.</param>
/// <param name="Help">One line of help.</param>
/// <param name="Required">Whether it must be given.</param>
/// <param name="Default">The value when absent (text form), if any; for a flag, "true" makes it on by default.</param>
/// <param name="Validate">Checks one value and returns a problem, or null when valid.</param>
/// <param name="Negatable">For a flag: also accept <c>--no-&lt;name&gt;</c>.</param>
public sealed record OptionSpec(string Name, OptionKind Kind, string Help, bool Required = false, string? Default = null, Func<string, string?>? Validate = null, bool Negatable = false);

/// <summary>A positional argument.</summary>
/// <param name="Name">Its name in usage text.</param>
/// <param name="Required">Whether at least one value must be given.</param>
/// <param name="Variadic">Whether it takes all remaining positional values.</param>
public sealed record ArgumentSpec(string Name, bool Required = true, bool Variadic = false);

/// <summary>A command (or sub-command) of <c>uxc</c>.</summary>
/// <param name="Path">Its words, for example <c>["golden", "render"]</c>.</param>
/// <param name="Summary">One line of help.</param>
/// <param name="Arguments">Positional arguments, in order.</param>
/// <param name="Options">Options; <c>--json</c> is added to every command.</param>
/// <param name="Check">Cross-option rules (for example, exactly one of two options), returning a problem or null.</param>
public sealed record CommandSpec(IReadOnlyList<string> Path, string Summary, IReadOnlyList<ArgumentSpec> Arguments, IReadOnlyList<OptionSpec> Options, Func<ParsedCommand, string?>? Check = null)
{
    /// <summary>The command name, for example <c>golden render</c>.</summary>
    public string Name => string.Join(' ', Path);

    /// <summary>The options including the global <c>--json</c>.</summary>
    public IEnumerable<OptionSpec> AllOptions => Options.Append(CommandParser.Json);

    /// <summary>A usage line, for example <c>uxc golden render &lt;fixture.html&gt; --out &lt;png&gt; [--scale &lt;n&gt;] [--json]</c>.</summary>
    public string Usage()
    {
        IEnumerable<string> args = Arguments.Select(a => (a.Required ? $"<{a.Name}>" : $"[<{a.Name}>]") + (a.Variadic ? "..." : string.Empty));
        IEnumerable<string> options = AllOptions.Select(o =>
        {
            string text = o.Kind == OptionKind.Flag ? $"--{o.Name}" : $"--{o.Name} <{o.Name}>";
            text += o.Kind == OptionKind.Repeatable ? "..." : string.Empty;
            return o.Required ? text : $"[{text}]";
        });
        return string.Join(' ', new[] { "uxc", Name }.Concat(args).Concat(options));
    }
}

/// <summary>A parsed command line: the command, its positional values and its option values (text, already validated).</summary>
public sealed class ParsedCommand
{
    private readonly IReadOnlyDictionary<string, IReadOnlyList<string>> _arguments;
    private readonly IReadOnlyDictionary<string, IReadOnlyList<string>> _options;

    internal ParsedCommand(CommandSpec spec, IReadOnlyDictionary<string, IReadOnlyList<string>> arguments, IReadOnlyDictionary<string, IReadOnlyList<string>> options)
    {
        Spec = spec;
        _arguments = arguments;
        _options = options;
    }

    /// <summary>The command.</summary>
    public CommandSpec Spec { get; }

    /// <summary>The command name.</summary>
    public string Name => Spec.Name;

    /// <summary>Whether <c>--json</c> was given.</summary>
    public bool Json => Flag("json");

    /// <summary>The value of positional <paramref name="name"/>, or null.</summary>
    public string? Argument(string name) => _arguments.TryGetValue(name, out IReadOnlyList<string>? v) && v.Count > 0 ? v[0] : null;

    /// <summary>All values of a variadic positional.</summary>
    public IReadOnlyList<string> Arguments(string name) => _arguments.TryGetValue(name, out IReadOnlyList<string>? v) ? v : [];

    /// <summary>Whether option <paramref name="name"/> was given explicitly (not just defaulted).</summary>
    public bool Has(string name) => _options.ContainsKey(name);

    /// <summary>A flag's value, its default when absent.</summary>
    public bool Flag(string name) =>
        _options.TryGetValue(name, out IReadOnlyList<string>? v) ? v[^1] == "true" : OptionDefault(name) == "true";

    /// <summary>A value option, its default when absent, else null.</summary>
    public string? Value(string name) => _options.TryGetValue(name, out IReadOnlyList<string>? v) ? v[^1] : OptionDefault(name);

    /// <summary>Every value of a repeatable or list option, in order (its default split on commas when absent).</summary>
    public IReadOnlyList<string> Values(string name) =>
        _options.TryGetValue(name, out IReadOnlyList<string>? v) ? v
        : OptionDefault(name) is string d ? d.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) : [];

    /// <summary>A numeric value option.</summary>
    public double? Double(string name) => Value(name) is string s ? double.Parse(s, NumberStyles.Float, CultureInfo.InvariantCulture) : null;

    /// <summary>An integer value option.</summary>
    public int? Int(string name) => Value(name) is string s ? int.Parse(s, NumberStyles.Integer, CultureInfo.InvariantCulture) : null;

    private string? OptionDefault(string name) =>
        Spec.AllOptions.FirstOrDefault(o => o.Name == name)?.Default ?? (Spec.AllOptions.Any(o => o.Name == name) ? null
            : throw new ArgumentException($"'{Spec.Name}' has no option '--{name}'.", nameof(name)));
}

/// <summary>The command line was not understood (exit 4); the message names the problem and the usage.</summary>
public sealed class UsageException(string found, string required, string instead)
    : UxcRefusal(ExitCode.InvalidRequest, found, required, instead);

/// <summary>
/// Parses <c>uxc</c> command lines against a command catalogue (contracts/cli.md; tasks.md T053). Options may be given
/// as <c>--name value</c> or <c>--name=value</c>, in any order and interleaved with positional arguments; <c>--</c>
/// ends option parsing. Every value is validated here, so a command handler only receives a well-formed request.
/// </summary>
public sealed class CommandParser
{
    /// <summary>The global <c>--json</c> option: exactly one JSON object on stdout.</summary>
    public static OptionSpec Json { get; } = new("json", OptionKind.Flag, "Write exactly one JSON object to stdout instead of the human report");

    private readonly IReadOnlyList<CommandSpec> _commands;

    /// <summary>Creates a parser for <paramref name="commands"/>.</summary>
    public CommandParser(IReadOnlyList<CommandSpec> commands)
    {
        ArgumentNullException.ThrowIfNull(commands);
        _commands = commands;
    }

    /// <summary>The catalogue.</summary>
    public IReadOnlyList<CommandSpec> Commands => _commands;

    /// <summary>Parses <paramref name="args"/>.</summary>
    /// <exception cref="UsageException">Unknown command or option, a missing or malformed value, or a broken cross-option rule (exit 4).</exception>
    public ParsedCommand Parse(IReadOnlyList<string> args)
    {
        ArgumentNullException.ThrowIfNull(args);
        CommandSpec spec = Resolve(args, out int consumed);
        List<string> positional = [];
        Dictionary<string, List<string>> options = new(StringComparer.Ordinal);
        bool optionsEnded = false;

        for (int i = consumed; i < args.Count; i++)
        {
            string arg = args[i];
            if (optionsEnded || !arg.StartsWith('-') || arg == "-")
            {
                positional.Add(arg);
                continue;
            }

            if (arg == "--")
            {
                optionsEnded = true;
                continue;
            }

            if (!arg.StartsWith("--", StringComparison.Ordinal))
            {
                throw new UsageException($"'{arg}' in '{spec.Name}'", "options in long form, for example --out", $"use the long option name; usage: {spec.Usage()}");
            }

            string name = arg[2..];
            string? inline = null;
            int eq = name.IndexOf('=', StringComparison.Ordinal);
            if (eq >= 0)
            {
                inline = name[(eq + 1)..];
                name = name[..eq];
            }

            (OptionSpec option, bool negated) = Find(spec, name);
            if (option.Kind == OptionKind.Flag)
            {
                if (inline is not null)
                {
                    throw new UsageException($"'--{name}={inline}'", $"--{name} without a value (it is a switch)", $"write --{name}" + (option.Negatable ? $" or --no-{option.Name}" : string.Empty));
                }

                Add(options, option.Name, negated ? "false" : "true", allowRepeat: true);
                continue;
            }

            string value = inline ?? (i + 1 < args.Count && !IsOptionLike(args[i + 1])
                ? args[++i]
                : throw new UsageException($"--{name} without a value", $"a value after --{name}", $"usage: {spec.Usage()}"));
            IEnumerable<string> values = option.Kind == OptionKind.List
                ? value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                : [value];
            foreach (string v in values)
            {
                if (option.Validate?.Invoke(v) is string problem)
                {
                    throw new UsageException($"--{option.Name} '{v}'", problem, $"correct the value; usage: {spec.Usage()}");
                }

                Add(options, option.Name, v, allowRepeat: option.Kind is OptionKind.Repeatable or OptionKind.List);
            }

            if (option.Kind == OptionKind.List && options.GetValueOrDefault(option.Name) is not { Count: > 0 })
            {
                throw new UsageException($"--{option.Name} with an empty list", "at least one comma-separated value", $"usage: {spec.Usage()}");
            }
        }

        Dictionary<string, IReadOnlyList<string>> arguments = Bind(spec, positional);
        foreach (OptionSpec required in spec.AllOptions.Where(o => o.Required && !options.ContainsKey(o.Name)))
        {
            throw new UsageException($"'{spec.Name}' without --{required.Name}", $"--{required.Name} ({required.Help})", $"usage: {spec.Usage()}");
        }

        ParsedCommand parsed = new(spec, arguments, options.ToDictionary(kv => kv.Key, kv => (IReadOnlyList<string>)kv.Value, StringComparer.Ordinal));
        if (spec.Check?.Invoke(parsed) is string broken)
        {
            throw new UsageException($"'{spec.Name}' {broken}", "a consistent combination of options", $"usage: {spec.Usage()}");
        }

        return parsed;
    }

    /// <summary>The command <paramref name="args"/> names, even when the rest of the line does not parse; null when none does.</summary>
    public string? CommandName(IReadOnlyList<string> args)
    {
        ArgumentNullException.ThrowIfNull(args);
        return _commands.Where(c => c.Path.Count <= args.Count && c.Path.Select((w, i) => args[i] == w).All(m => m))
            .OrderByDescending(c => c.Path.Count).FirstOrDefault()?.Name;
    }

    // The longest command path that prefixes the arguments.
    private CommandSpec Resolve(IReadOnlyList<string> args, out int consumed)
    {
        CommandSpec? best = _commands
            .Where(c => c.Path.Count <= args.Count && c.Path.Select((w, i) => args[i] == w).All(m => m))
            .OrderByDescending(c => c.Path.Count)
            .FirstOrDefault();
        if (best is not null)
        {
            consumed = best.Path.Count;
            return best;
        }

        string given = args.Count == 0 ? "no command" : $"'{string.Join(' ', args.TakeWhile(a => !a.StartsWith('-')).Take(2))}'";
        string[] groups = [.. _commands.Where(c => args.Count > 0 && c.Path[0] == args[0]).Select(c => c.Name)];
        string known = groups.Length > 0 ? string.Join(", ", groups) : string.Join(", ", _commands.Select(c => c.Name));
        throw new UsageException(given, $"a command: {known}", "run 'uxc --help' for usage");
    }

    private static (OptionSpec Option, bool Negated) Find(CommandSpec spec, string name)
    {
        if (spec.AllOptions.FirstOrDefault(o => o.Name == name) is OptionSpec direct)
        {
            return (direct, false);
        }

        if (name.StartsWith("no-", StringComparison.Ordinal) && spec.AllOptions.FirstOrDefault(o => o.Name == name[3..] && o.Negatable) is OptionSpec negated)
        {
            return (negated, true);
        }

        // The nearest option by edit distance relative to length, offered when at most half of it differs.
        static double Relative(string a, string b) => (double)Distance(a, b) / Math.Max(a.Length, b.Length);
        string? near = spec.AllOptions.Select(o => o.Name).OrderBy(o => Relative(o, name)).ThenBy(o => o, StringComparer.Ordinal).FirstOrDefault();
        string hint = near is not null && Relative(near, name) <= 0.5 ? $"did you mean --{near}? " : string.Empty;
        throw new UsageException($"unknown option --{name} for '{spec.Name}'", $"one of {string.Join(", ", spec.AllOptions.Select(o => "--" + o.Name))}", $"{hint}usage: {spec.Usage()}");
    }

    private static Dictionary<string, IReadOnlyList<string>> Bind(CommandSpec spec, List<string> positional)
    {
        Dictionary<string, IReadOnlyList<string>> bound = new(StringComparer.Ordinal);
        int next = 0;
        foreach (ArgumentSpec a in spec.Arguments)
        {
            if (a.Variadic)
            {
                bound[a.Name] = positional.Skip(next).ToArray();
                next = positional.Count;
            }
            else if (next < positional.Count)
            {
                bound[a.Name] = [positional[next++]];
            }

            if (a.Required && (!bound.TryGetValue(a.Name, out IReadOnlyList<string>? v) || v.Count == 0))
            {
                throw new UsageException($"'{spec.Name}' without <{a.Name}>", $"<{a.Name}>", $"usage: {spec.Usage()}");
            }
        }

        if (next < positional.Count)
        {
            throw new UsageException($"unexpected argument '{positional[next]}' for '{spec.Name}'", "only the documented arguments", $"usage: {spec.Usage()}");
        }

        return bound;
    }

    private static void Add(Dictionary<string, List<string>> options, string name, string value, bool allowRepeat)
    {
        if (!options.TryGetValue(name, out List<string>? list))
        {
            options[name] = list = [];
        }
        else if (!allowRepeat)
        {
            throw new UsageException($"--{name} given twice", $"--{name} at most once", $"keep one --{name}");
        }

        list.Add(value);
    }

    // A negative number is a value, not an option.
    private static bool IsOptionLike(string arg) =>
        arg.StartsWith('-') && arg != "-" && !double.TryParse(arg, NumberStyles.Float, CultureInfo.InvariantCulture, out _);

    private static int Distance(string a, string b)
    {
        int[] prev = [.. Enumerable.Range(0, b.Length + 1)], cur = new int[b.Length + 1];
        for (int i = 1; i <= a.Length; i++)
        {
            cur[0] = i;
            for (int j = 1; j <= b.Length; j++)
            {
                cur[j] = Math.Min(Math.Min(cur[j - 1] + 1, prev[j] + 1), prev[j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
            }

            (prev, cur) = (cur, prev);
        }

        return prev[b.Length];
    }
}

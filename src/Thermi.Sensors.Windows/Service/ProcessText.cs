using System.Collections;
using System.Text;

namespace Thermi.Sensors.Windows.Service;

/// <summary>What <c>CreateProcess</c> takes as text: the command line and the environment block.</summary>
internal static class ProcessText
{
    // Windows' rules for one argument: quoted when it holds a space, a tab or a quote, or is empty, its quotes and the
    // backslashes before them escaped.
    public static string CommandLine(string exe, IReadOnlyList<string> args)
    {
        var line = new StringBuilder();
        foreach (var argument in args.Prepend(exe))
        {
            line.Append(line.Length > 0 ? " " : "");
            if (argument.Length > 0 && argument.IndexOfAny([' ', '\t', '"']) < 0)
            {
                line.Append(argument);
                continue;
            }

            line.Append('"');
            var slashes = 0;
            foreach (var character in argument)
            {
                if (character == '"')
                {
                    line.Append('\\', slashes + 1).Append('"');
                    slashes = 0;
                    continue;
                }

                slashes = character == '\\' ? slashes + 1 : 0;
                line.Append(character);
            }

            line.Append('\\', slashes).Append('"');
        }

        return line.ToString();
    }

    // This process's own variables with those given, sorted as Windows keeps them, each "name=value", the block ending with
    // an empty one.
    public static string EnvironmentBlock(IReadOnlyDictionary<string, string>? given)
    {
        var variables = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (DictionaryEntry entry in Environment.GetEnvironmentVariables())
        {
            variables[(string)entry.Key] = (string?)entry.Value ?? "";
        }

        foreach (var (name, value) in given ?? new Dictionary<string, string>())
        {
            variables[name] = value;
        }

        var block = new StringBuilder();
        foreach (var (name, value) in variables)
        {
            block.Append(name).Append('=').Append(value).Append('\0');
        }

        return block.Append('\0').ToString();
    }
}
